using System.Collections.Generic;
using System.IO;
using System.Linq;
using TpsDungeon.Map.Runtime;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace TpsDungeon.Party.Editor
{
    /// <summary>
    /// 地上の店の中のシーン（武器屋・倉庫・ガチャ屋）と、地上からの出入りの支度。
    /// - 「店の中を作る（無いときだけ）」: シーンのファイルが無い店だけ作る。あるシーンには触らない（手で直したものを戻さない）。
    ///   石の床・壁・天井の部屋に、松明・家具・カウンター（<see cref="ShopCounter"/>）・出口の扉（<see cref="SceneGate"/>）を置き、
    ///   NavMesh を焼いて Build Settings に足す。パーティーは地上から持ち越すので、操作台（[Party Rig]）は置かない（階のシーンと同じ）。
    /// - 「地上の店に出入口を付ける」: 開いている地上のシーンで、店の扉に行き先が空なら入れ、店の前のスポーン地点が無ければ置く。
    ///   ある物は変えない。前から未保存の変更があれば、変えるだけで保存はしない。
    /// ThirdParty の素材を使うので、本体のエディタで回す。
    /// </summary>
    public static class ShopInteriorScenes
    {
        private const string SceneFolder = "Assets/_Project/Scenes";
        private const string SurfaceScenePath = SceneFolder + "/Surface.unity";
        private const string VolumeProfilePath = "Assets/_Project/Settings/Map/Floor_VolumeProfile.asset";
        internal const string Dungeon = "Assets/ThirdParty/3D Model/Free Low Poly Dungeon Pack/Prefabs/";
        internal const string Rpg = "Assets/ThirdParty/3D Model/RPGPP_LT/Prefabs/Props/";
        internal const string Weapons = "Assets/ThirdParty/3D Model/Blink/Weapons/LowPoly/FreeRPGWeapons/_PREFABS/";

        private const float WallHeight = 4f;
        private const float DoorHeight = 3f;
        internal static readonly Color TorchColor = new Color(1f, 0.62f, 0.32f);

        private sealed class Shop
        {
            public string Scene;
            public string Title;
            public string FrontPoint;
            public string DoorTextId;
            public int Width;
            public int Depth;
            public System.Action<Transform, Shop> Furnish;
        }

        private static readonly Shop[] Shops =
        {
            new Shop
            {
                Scene = SceneTravel.WeaponShopScene, Title = "武器屋", FrontPoint = PlayerSpawnPoint.WeaponShopFront,
                DoorTextId = SoulUpgradeWorld.WeaponShopTextId, Width = 14, Depth = 12, Furnish = FurnishWeaponShop,
            },
            new Shop
            {
                Scene = SceneTravel.BankScene, Title = "倉庫", FrontPoint = PlayerSpawnPoint.BankFront,
                DoorTextId = SoulUpgradeWorld.BankTextId, Width = 10, Depth = 10, Furnish = FurnishBank,
            },
            new Shop
            {
                Scene = SceneTravel.GachaScene, Title = "ガチャ屋", FrontPoint = PlayerSpawnPoint.GachaFront,
                DoorTextId = SoulUpgradeWorld.GachaTextId, Width = 14, Depth = 10, Furnish = FurnishGacha,
            },
        };

        private static string ScenePath(Shop shop) => $"{SceneFolder}/{shop.Scene}.unity";

        // ---- 店の中のシーン --------------------------------------------------

        [MenuItem("Tools/TPS Dungeon/シーン/店の中を作る（無いときだけ）", false, 210)]
        public static void CreateMissingFromMenu()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Play 中は作れない。Play を終えてから回す");
                return;
            }

            var made = new List<string>();
            foreach (Shop shop in Shops)
            {
                if (File.Exists(ScenePath(shop))) continue;
                if (Create(shop)) made.Add(shop.Scene);
            }

            AddToBuildSettings();
            Debug.Log(made.Count > 0 ? $"店の中のシーンを作った: {string.Join(", ", made)}" : "店の中のシーンはどれもあるので、何もしなかった");
        }

        private static bool Create(Shop shop)
        {
            string path = ScenePath(shop);
            // 同じパスのシーンが開いていると、上書きの保存が黙って失敗する。
            if (SceneManager.GetSceneByPath(path).isLoaded)
            {
                Debug.LogWarning($"{path} が開いているので作らない");
                return false;
            }

            Scene previous = SceneManager.GetActiveScene();
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            try
            {
                SceneManager.SetActiveScene(scene);
                SetupLighting();

                var root = new GameObject($"[{shop.Scene}]").transform;
                BuildRoom(root, shop);
                shop.Furnish(root, shop);
                PlaceExit(root, shop);
                PlaceSpawn(root);
                PlaceVolume();
                BakeNavMesh(root.gameObject, shop);

                SceneManager.SetActiveScene(previous);
                if (!EditorSceneManager.SaveScene(scene, path))
                {
                    Debug.LogError($"{path} を保存できなかった");
                    return false;
                }
                return true;
            }
            finally
            {
                if (SceneManager.GetActiveScene() == scene && previous.IsValid()) SceneManager.SetActiveScene(previous);
                EditorSceneManager.CloseScene(scene, true);
            }
        }

        /// <summary>空は見せず、暗い暖色の環境光にする（松明が主な明かり）。</summary>
        private static void SetupLighting()
        {
            RenderSettings.skybox = null;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.16f, 0.13f, 0.10f);
            RenderSettings.fog = false;
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
            RenderSettings.reflectionIntensity = 0.3f;
        }

        /// <summary>床・壁・天井と、それぞれの当たり。入口（出口の扉）は手前の壁（z = 0）の真ん中。</summary>
        private static void BuildRoom(Transform root, Shop shop)
        {
            var room = new GameObject("Room").transform;
            room.SetParent(root, false);
            float half = shop.Width * 0.5f;
            float depth = shop.Depth;

            var floor = Group(room, "Floor");
            var ceiling = Group(room, "Ceiling");
            for (float x = -half + 1f; x < half; x += 2f)
            {
                for (float z = 1f; z < depth; z += 2f)
                {
                    Place(Dungeon + "SM_Floor_Slab_2x2", floor, new Vector3(x, 0f, z), 0f);
                    Place(Dungeon + "SM_Floor_Slab_2x2", ceiling, new Vector3(x, WallHeight, z), 0f).transform.localRotation = Quaternion.Euler(180f, 0f, 0f);
                }
            }

            var walls = Group(room, "Walls");
            for (float y = 0f; y < WallHeight; y += 2f)
            {
                // 手前と奥（x に沿う）。壁の部品は自分の z の 0〜2 m に伸びるので、90° 回して x に沿わせる。
                for (float x = -half; x < half; x += 2f)
                {
                    bool doorColumn = Mathf.Approximately(x, -1f);
                    if (doorColumn && y == 0f)
                    {
                        // 扉は部品のままだと 2 m で、キャラに対して低すぎるので縦に伸ばす。上の残りは壁を縮めて埋める。
                        Place(Dungeon + "SM_Wall_Stone_Doorway_Trim_WithDoor", walls, Vector3.zero, 90f).transform.localScale = new Vector3(1f, DoorHeight / 2f, 1f);
                        GameObject above = Place(Dungeon + "SM_Wall_Stone_2x2_TrimDouble_2S", walls, new Vector3(x, DoorHeight, 0f), 90f);
                        above.transform.localScale = new Vector3(1f, (WallHeight - DoorHeight) / 2f, 1f);
                    }
                    else if (!doorColumn)
                    {
                        Place(Dungeon + "SM_Wall_Stone_2x2_TrimDouble_2S", walls, new Vector3(x, y, 0f), 90f);
                    }
                    Place(Dungeon + "SM_Wall_Stone_2x2_TrimDouble_2S", walls, new Vector3(x, y, depth), 90f);
                }

                // 左右（z に沿う）。
                for (float z = 0f; z < depth; z += 2f)
                {
                    Place(Dungeon + "SM_Wall_Stone_2x2_TrimDouble_2S", walls, new Vector3(-half, y, z), 0f);
                    Place(Dungeon + "SM_Wall_Stone_2x2_TrimDouble_2S", walls, new Vector3(half, y, z), 0f);
                }
            }

            // 四隅の柱で壁の継ぎ目を隠す。
            var pillars = Group(room, "Pillars");
            foreach (Vector3 corner in new[] { new Vector3(-half, 0f, 0f), new Vector3(half, 0f, 0f), new Vector3(-half, 0f, depth), new Vector3(half, 0f, depth) })
            {
                for (float y = 0f; y < WallHeight; y += 2f) Place(Dungeon + "SM_Pillar_Stone_Full_TrimDouble", pillars, corner + Vector3.up * y, 0f);
            }

            // 当たりは箱で張る（見た目のメッシュには当たりが無い）。
            var colliders = Group(room, "Colliders");
            Box(colliders, "Floor", new Vector3(0f, -0.1f, depth * 0.5f), new Vector3(shop.Width + 1f, 0.2f, depth + 1f));
            Box(colliders, "Ceiling", new Vector3(0f, WallHeight + 0.1f, depth * 0.5f), new Vector3(shop.Width + 1f, 0.2f, depth + 1f));
            // 天井の上に NavMesh ができないように。
            colliders.Find("Ceiling").gameObject.AddComponent<NavMeshModifier>().ignoreFromBuild = true;
            Box(colliders, "Wall_S", new Vector3(0f, WallHeight * 0.5f, -0.15f), new Vector3(shop.Width + 1f, WallHeight, 0.3f));
            Box(colliders, "Wall_N", new Vector3(0f, WallHeight * 0.5f, depth + 0.15f), new Vector3(shop.Width + 1f, WallHeight, 0.3f));
            Box(colliders, "Wall_W", new Vector3(-half - 0.15f, WallHeight * 0.5f, depth * 0.5f), new Vector3(0.3f, WallHeight, depth + 1f));
            Box(colliders, "Wall_E", new Vector3(half + 0.15f, WallHeight * 0.5f, depth * 0.5f), new Vector3(0.3f, WallHeight, depth + 1f));
        }

        // ---- 店ごとの家具 ----------------------------------------------------

        private static void FurnishWeaponShop(Transform root, Shop shop)
        {
            var props = Group(root, "Props");
            float half = shop.Width * 0.5f;
            float depth = shop.Depth;

            // 品を並べる机を 4 つ（左右 2 列 × 前後 2 段）。間を広く空けて、どの机にも回り込めるようにする。
            // 品は机ごとに同じ数ずつ、ランクの低い順に手前の左の机から置く（WeaponShopDisplay が並べる）。
            var display = Group(root, "Display").gameObject.AddComponent<WeaponShopDisplay>();
            int tableNumber = 0;
            foreach (float z in new[] { 3.8f, 7.2f })
            {
                foreach (float x in new[] { -3f, 3f })
                {
                    GameObject table = Solid(Rpg + "Tables/rpgpp_lt_table_01", display.transform, new Vector3(x, 0f, z), 0f);
                    table.name = $"Table_{++tableNumber}";
                    // 天板の真ん中（模型の原点から少しずれている）。
                    var top = new GameObject("Top").transform;
                    top.SetParent(table.transform, false);
                    top.localPosition = new Vector3(-0.06f, 0.96f, -0.04f);
                    display.Tables.Add(top);
                }
            }

            // 奥に売り台と店主。店主を調べると、持っている武器を売る画面が開く。
            GameObject counter = Solid(Rpg + "Tables/rpgpp_lt_table_01", props, new Vector3(0f, 0f, depth - 2.0f), 0f);
            counter.name = "Counter";
            Place(Dungeon + "SM_Candle_Group_Small_Lit", counter.transform, new Vector3(1.1f, 0.95f, 0.4f), 0f);
            Place(Weapons + "Axe1H_Medium", counter.transform, new Vector3(-0.8f, 0.98f, 0.1f), 0f).transform.localRotation = Quaternion.Euler(0f, 70f, 90f);
            PlaceShopkeeper(props, new Vector3(0f, 0f, depth - 0.9f), 180f);

            // 奥の壁に盾と旗。
            Place(Rpg + "Shields/rpgpp_lt_shield_wall_01a", props, new Vector3(-3f, 2.4f, depth - 0.12f), 180f);
            Place(Rpg + "Shields/rpgpp_lt_shield_wall_01b", props, new Vector3(3f, 2.4f, depth - 0.12f), 180f);
            Place(Rpg + "Banners/rpgpp_lt_banner_01a", props, new Vector3(0f, 3.5f, depth - 0.1f), 180f);

            // 左奥の隅に武器掛けと立てかけた長物（売り物ではない飾り）。
            Solid(Rpg + "Hangers/rpgpp_lt_hanger_wood_01", props, new Vector3(-half + 0.45f, 0f, depth - 2.0f), 90f);
            string[] leaning = { "Spear2H_Medium", "Axe2H_Basic", "Staff_Medium" };
            for (int i = 0; i < leaning.Length; i++)
            {
                GameObject weapon = Place(Weapons + leaning[i], props, new Vector3(-half + 0.35f, 0.05f, depth - 2.7f + i * 0.7f), 0f);
                weapon.transform.localRotation = Quaternion.Euler(0f, 0f, -10f);
            }

            // 右の壁に盾、隅に樽と木箱。
            Place(Dungeon + "SM_Shield_Heater_Blue", props, new Vector3(half - 0.06f, 2.2f, 4.2f), 0f);
            Place(Dungeon + "SM_Shield_Heater_Blue", props, new Vector3(half - 0.06f, 2.2f, 7.8f), 0f);
            Solid(Rpg + "Containers/rpgpp_lt_barrel_01", props, new Vector3(half - 0.6f, 0f, 1.0f), 0f);
            Solid(Rpg + "Containers/rpgpp_lt_barrel_02", props, new Vector3(half - 0.6f, 0f, depth - 0.7f), 30f);
            Solid(Rpg + "Containers/rpgpp_lt_crate_01", props, new Vector3(half - 0.55f, 0f, depth - 2.0f), 0f);
            Solid(Rpg + "Containers/rpgpp_lt_crate_02", props, new Vector3(-half + 0.7f, 0f, 1.0f), 15f);

            Torches(root, shop, new[] { 2.5f, 6f, 9.5f });

            // 部屋が広く、真ん中の机が壁の松明だけでは暗いので、天井の近くに明かりを足す。
            AddLight(root, "Ceiling Light Front", new Vector3(0f, 3.6f, 3.8f), TorchColor, 1.8f, 8f, flicker: false);
            AddLight(root, "Ceiling Light Back", new Vector3(0f, 3.6f, 7.2f), TorchColor, 1.8f, 8f, flicker: false);
        }

        private static void FurnishBank(Transform root, Shop shop)
        {
            var props = Group(root, "Props");
            float half = shop.Width * 0.5f;
            float depth = shop.Depth;

            // 左右の壁ぎわに武器掛けを並べ、倉庫に預けた物を上下 2 段に吊るす（片側 60、両側で 120。倉庫の枠の最大）。
            var display = Group(root, "StorageDisplay").gameObject.AddComponent<BankStorageDisplay>();
            const int perRow = 30;
            const float spacing = 0.29f;
            float front = 1.0f;
            foreach (float side in new[] { -1f, 1f })
            {
                for (int h = 0; h < 3; h++)
                {
                    Solid(Rpg + "Hangers/rpgpp_lt_hanger_wood_01", props, new Vector3(side * (half - 0.25f), 0f, 1.9f + h * 2.75f), 90f);
                }

                foreach (float y in new[] { 0.95f, 2.15f })
                {
                    // 起点のローカル +Z を部屋の側へ向ける。両側とも手前（入口側）から奥へ埋める。
                    // 左の壁は部屋の側を向くとローカル +X が手前向きになるので、逆へ並べる。
                    var origin = new GameObject($"Rack_{(side < 0 ? "L" : "R")}_{(y < 1.5f ? "Low" : "High")}").transform;
                    origin.SetParent(display.transform, false);
                    origin.localPosition = new Vector3(side * (half - 0.65f), y, front);
                    origin.localRotation = Quaternion.LookRotation(new Vector3(-side, 0f, 0f), Vector3.up);
                    display.Racks.Add(new BankStorageDisplay.Rack { origin = origin, count = perRow, spacing = spacing, reverse = side < 0 });
                }
            }

            // 金庫。奥の右の机の上の鍵付きの小箱。机を調べるとゴールドを預ける画面が開く。
            GameObject vault = Solid(Dungeon + "SM_Table", props, new Vector3(1.9f, 0f, depth - 1.7f), 90f);
            vault.name = "Vault";
            MakeCounter(vault, ShopKind.Vault, "vault");
            // 机は 90° 回してあるので、小箱は 180° 回すと錠が入口を向く。
            GameObject strongbox = Place(Dungeon + "SM_Chest_Wooden_Locked", vault.transform, new Vector3(0f, 1f, 0.1f), 180f);
            strongbox.transform.localScale = Vector3.one * 0.75f;
            Place(Dungeon + "SM_Candle_Group_Small_Lit", vault.transform, new Vector3(0.25f, 1f, -0.85f), 0f);
            Place(Dungeon + "SM_Book_Pile_Small", vault.transform, new Vector3(-0.2f, 1f, 0.85f), 20f);
            Place(Rpg + "Banners/rpgpp_lt_banner_01b", props, new Vector3(0f, 3.5f, depth - 0.1f), 180f);

            // 倉庫の箱。奥の左の壁ぎわに宝箱を 2 つ並べ、まとめて 1 つの当たりで調べられるようにする（持ち物を預ける画面が開く）。
            var storage = Group(props, "Storage");
            storage.localPosition = new Vector3(-1.9f, 0f, depth - 0.65f);
            foreach (float x in new[] { -0.65f, 0.65f })
            {
                GameObject chest = Place(Dungeon + "SM_Chest_Wooden_Locked", storage, new Vector3(x, 0f, 0f), 270f);
                chest.transform.localScale = Vector3.one * 1.15f;
            }
            var storageBox = storage.gameObject.AddComponent<BoxCollider>();
            storageBox.center = new Vector3(0f, 0.45f, 0f);
            storageBox.size = new Vector3(2.5f, 0.9f, 0.75f);
            MakeCounter(storage.gameObject, ShopKind.Storage, "storage_box");

            // 掛けの上なら火が隠れないよう、松明は高めに。
            Torches(root, shop, new[] { 3f, 7f }, 3.1f);
        }

        private static void FurnishGacha(Transform root, Shop shop)
        {
            var props = Group(root, "Props");
            float half = shop.Width * 0.5f;
            float depth = shop.Depth;

            // 宝箱の台を 3 つ。台ごとに明かりの色を変える（銅・銀・金）。ふたは開くように箱と分けたメッシュを使う。
            (Mesh body, Mesh lid, Material material, Vector3 hinge) = ChestParts();
            Color[] glow = { new Color(0.95f, 0.55f, 0.3f), new Color(0.7f, 0.82f, 1f), new Color(1f, 0.82f, 0.35f) };
            for (int tier = 1; tier <= 3; tier++)
            {
                float x = (tier - 2) * 4f;
                var stand = Group(props, $"Machine_{tier}");
                stand.localPosition = new Vector3(x, 0f, depth - 2.4f);

                // 宝箱の模型は -X が正面（錠）なので、270° 回して入口（-Z）へ向ける。蝶番は奥側に来る。
                var chest = Group(stand, "Chest");
                chest.localRotation = Quaternion.Euler(0f, 270f, 0f);
                chest.localScale = Vector3.one * (1.3f + 0.15f * tier);
                MeshPart(chest, "Body", body, material, Vector3.zero);
                var lidPivot = Group(chest, "Lid");
                lidPivot.localPosition = hinge;
                MeshPart(lidPivot, "LidMesh", lid, material, Vector3.zero);
                var anchor = Group(chest, "PrizeAnchor");
                anchor.localPosition = new Vector3(0f, 0.8f, 0f);

                var box = chest.gameObject.AddComponent<BoxCollider>();
                box.center = new Vector3(0f, 0.33f, 0f);
                box.size = new Vector3(0.58f, 0.66f, 1f);
                var gacha = chest.gameObject.AddComponent<GachaChest>();
                gacha.Tier = tier;
                gacha.Lid = lidPivot;
                gacha.PrizeAnchor = anchor;

                Place(Dungeon + "SM_Candle_Group_Small_Lit", stand, new Vector3(-1.1f, 0f, 0.1f), 0f);
                Place(Dungeon + "SM_Candle_Group_Small_Lit", stand, new Vector3(1.1f, 0f, -0.1f), 40f);
                AddLight(stand, "Glow", new Vector3(0f, 2.4f, -0.6f), glow[tier - 1], 2.2f, 4.5f, flicker: false);
                Place(Rpg + (tier % 2 == 0 ? "Banners/rpgpp_lt_banner_01b" : "Banners/rpgpp_lt_banner_01a"), props, new Vector3(x, 3.4f, depth - 0.1f), 180f);
            }

            Solid(Rpg + "Containers/rpgpp_lt_sack_02_set", props, new Vector3(-half + 0.8f, 0f, 1.3f), 0f);
            Solid(Rpg + "Containers/rpgpp_lt_barrel_01", props, new Vector3(half - 0.7f, 0f, 1.2f), 0f);
            Solid(Rpg + "Containers/rpgpp_lt_vase_01", props, new Vector3(half - 0.6f, 0f, depth - 0.7f), 0f);
            Solid(Rpg + "Containers/rpgpp_lt_vase_02", props, new Vector3(-half + 0.6f, 0f, depth - 0.7f), 0f);

            Torches(root, shop, new[] { 2.5f, 7.5f });
        }

        /// <summary>左右の壁の zs の位置と、出口の扉の両わきに松明（と点光源）。</summary>
        private static void Torches(Transform root, Shop shop, float[] zs, float height = 2.2f)
        {
            var torches = Group(root, "Torches");
            float half = shop.Width * 0.5f;

            // 扉の両わき。手前の壁から部屋の中（+Z）へ突き出るよう 90° 回す。
            foreach (float x in new[] { -1.7f, 1.7f })
            {
                GameObject door = Place(Dungeon + "SM_Torch_Mount_Large_Lit", torches, new Vector3(x, 2.2f, 0.08f), 90f);
                AddLight(door.transform, "Light", new Vector3(-0.3f, 0.55f, 0f), TorchColor, 2.2f, 6f, flicker: true);
            }
            foreach (float z in zs)
            {
                // 松明の部品は自分の -x へ突き出るので、右の壁はそのまま、左の壁は 180° 回す。
                GameObject east = Place(Dungeon + "SM_Torch_Mount_Large_Lit", torches, new Vector3(half - 0.08f, height, z), 0f);
                AddLight(east.transform, "Light", new Vector3(-0.3f, 0.55f, 0f), TorchColor, 2.6f, 8f, flicker: true);
                GameObject west = Place(Dungeon + "SM_Torch_Mount_Large_Lit", torches, new Vector3(-half + 0.08f, height, z), 180f);
                AddLight(west.transform, "Light", new Vector3(-0.3f, 0.55f, 0f), TorchColor, 2.6f, 8f, flicker: true);
            }
        }

        internal static void MakeCounter(GameObject target, ShopKind kind, string textId)
        {
            var counter = target.AddComponent<ShopCounter>();
            counter.Kind = kind;
            counter.TextId = textId;
        }

        // ---- 店主 ------------------------------------------------------------

        private const string ShopkeeperPrefab = "Assets/ThirdParty/3D Model/Blink/Character/Characters/LowPoly/FREE_HumanLowPoly/Prefabs_Humans/HumanMale_Character_FREE";
        private const string IdleClipPath = "Assets/ThirdParty/3D Model/Blink/Character/Animations/Animations_Starter_Pack/Movement/Idle.fbx";
        private const string ShopkeeperControllerPath = "Assets/_Project/Animation/Shopkeeper.controller";

        /// <summary>武器屋の店主。仲間とは別の人の模型に、鎧を外して待機の動きを付ける。調べると売る画面が開く。</summary>
        internal static void PlaceShopkeeper(Transform parent, Vector3 position, float yaw)
        {
            GameObject keeper = Place(ShopkeeperPrefab, parent, position, yaw);
            keeper.name = "Shopkeeper";
            foreach (Renderer renderer in keeper.GetComponentsInChildren<Renderer>(true))
            {
                // 板金の鎧は外し、普段着（Starter。模型では隠してある）を着せる。
                if (renderer.name.StartsWith("PlateSet")) renderer.gameObject.SetActive(false);
                if (renderer.name.StartsWith("Starter")) renderer.gameObject.SetActive(true);
            }

            var animator = keeper.GetComponentInChildren<Animator>();
            if (animator != null)
            {
                animator.runtimeAnimatorController = ShopkeeperController();
                animator.applyRootMotion = false;
            }

            var capsule = keeper.AddComponent<CapsuleCollider>();
            capsule.center = new Vector3(0f, 0.9f, 0f);
            capsule.height = 1.8f;
            capsule.radius = 0.35f;
            MakeCounter(keeper, ShopKind.Sell, "shopkeeper");
        }

        /// <summary>店主の待機だけの動きの設定。無いときだけ作る。</summary>
        private static RuntimeAnimatorController ShopkeeperController()
        {
            var existing = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(ShopkeeperControllerPath);
            if (existing != null) return existing;

            AnimationClip idle = AssetDatabase.LoadAllAssetsAtPath(IdleClipPath).OfType<AnimationClip>().FirstOrDefault(c => !c.name.StartsWith("__"));
            if (idle == null)
            {
                Debug.LogWarning($"待機の動きが無い: {IdleClipPath}");
                return null;
            }

            string folder = Path.GetDirectoryName(ShopkeeperControllerPath);
            if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder(Path.GetDirectoryName(folder), Path.GetFileName(folder));
            return UnityEditor.Animations.AnimatorController.CreateAnimatorControllerAtPathWithClip(ShopkeeperControllerPath, idle);
        }

        // ---- 開く宝箱 ---------------------------------------------------------

        private const string ChestModel = Dungeon + "SM_Chest_Wooden_Locked";
        private const string ChestMeshFolder = "Assets/_Project/Models/Shop";
        private const string ChestBodyPath = ChestMeshFolder + "/GachaChest_Body.asset";
        private const string ChestLidPath = ChestMeshFolder + "/GachaChest_Lid.asset";
        /// <summary>箱とふたのメッシュの名前。裏にも面を張った版はこの名前にしてある（古い版を見分けて、中身だけ付け直すため）。</summary>
        private const string ChestBodyName = "GachaChest_Body_TwoSided";
        private const string ChestLidName = "GachaChest_Lid_TwoSided";

        /// <summary>ふたの付け根の高さ（模型の空間）。箱の上面とふたの下面がここで接している。</summary>
        private const float ChestSeam = 0.443f;

        /// <summary>蝶番（模型の空間）。奥（+X）の上の縁。ふたのメッシュはここを原点にしてある。</summary>
        private static readonly Vector3 ChestHinge = new Vector3(0.25f, ChestSeam, 0f);

        /// <summary>
        /// 宝箱を箱とふたに分けたメッシュ（無いときだけ作る）と、模型の素材・蝶番の位置。
        /// 模型は 1 つのメッシュで、ふたの付け根を縦に走る金具もあるので、付け根の高さの面で三角形を切って分ける。
        /// </summary>
        internal static (Mesh body, Mesh lid, Material material, Vector3 hinge) ChestParts()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ChestModel + ".prefab");
            Material material = prefab != null ? prefab.GetComponent<MeshRenderer>().sharedMaterial : null;
            var body = AssetDatabase.LoadAssetAtPath<Mesh>(ChestBodyPath);
            var lid = AssetDatabase.LoadAssetAtPath<Mesh>(ChestLidPath);
            bool bodyIsOld = body != null && body.name != ChestBodyName;
            bool lidIsOld = lid != null && lid.name != ChestLidName;
            if ((body == null || lid == null || bodyIsOld || lidIsOld) && prefab != null)
            {
                Mesh source = prefab.GetComponent<MeshFilter>().sharedMesh;
                MeshSlicer.Split(source, ChestSeam, out Mesh below, out Mesh above);
                MeshSlicer.Offset(above, -ChestHinge);
                // どちらも外側の殻だけなので、ふたを開けて内側が見えたときに透けないよう裏にも面を張る
                // （箱は上が切り口で開いているので、内側の壁と底は裏の面で描く）。
                MeshSlicer.MakeDoubleSided(below);
                MeshSlicer.MakeDoubleSided(above);
                below.name = ChestBodyName;
                above.name = ChestLidName;
                if (!AssetDatabase.IsValidFolder("Assets/_Project/Models")) AssetDatabase.CreateFolder("Assets/_Project", "Models");
                if (!AssetDatabase.IsValidFolder(ChestMeshFolder)) AssetDatabase.CreateFolder("Assets/_Project/Models", "Shop");
                Store(below, body, ChestBodyPath);
                Store(above, lid, ChestLidPath);
                AssetDatabase.SaveAssets();
                body = AssetDatabase.LoadAssetAtPath<Mesh>(ChestBodyPath);
                lid = AssetDatabase.LoadAssetAtPath<Mesh>(ChestLidPath);
            }
            return (body, lid, material, ChestHinge);
        }

        /// <summary>作ったメッシュを、無ければ新しいアセットに、あれば（シーンが参照しているので）アセットは差し替えず中身だけ写す。</summary>
        private static void Store(Mesh made, Mesh existing, string path)
        {
            if (existing == null)
            {
                AssetDatabase.CreateAsset(made, path);
                return;
            }
            if (existing.name == made.name) return;
            MeshSlicer.CopyInto(made, existing);
            existing.name = made.name;
            EditorUtility.SetDirty(existing);
        }

        /// <summary>ガチャの宝箱の箱とふたのメッシュが無ければ作り、裏の面の無い古い版なら中身だけ付け直す（シーンの参照はそのまま）。</summary>
        [MenuItem("Tools/TPS Dungeon/シーン/ガチャの宝箱を付け直す", false, 212)]
        public static void RefreshChestLid() => ChestParts();

        internal static void MeshPart(Transform parent, string name, Mesh mesh, Material material, Vector3 position)
        {
            var part = new GameObject(name);
            part.transform.SetParent(parent, false);
            part.transform.localPosition = position;
            part.AddComponent<MeshFilter>().sharedMesh = mesh;
            part.AddComponent<MeshRenderer>().sharedMaterial = material;
        }

        // ---- 出口・スポーン地点・見た目 ----------------------------------------

        private static void PlaceExit(Transform root, Shop shop)
        {
            var exit = new GameObject("Exit");
            exit.transform.SetParent(root, false);
            // 判定は壁に半分埋める。照準のレイはキャラの胸の辺りから飛ぶので、扉に密着すると出発点が判定の中に入り、
            // 中から飛んだレイは判定に当たらず奥の壁で止まって、扉にインタラクトできなかった。
            exit.transform.localPosition = new Vector3(0f, DoorHeight * 0.5f, -0.05f);
            var box = exit.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = new Vector3(2.2f, DoorHeight, 0.4f);

            var gate = exit.AddComponent<SceneGate>();
            var serialized = new SerializedObject(gate);
            serialized.FindProperty("textId").stringValue = "shop_exit";
            serialized.FindProperty("sceneName").stringValue = SceneTravel.SurfaceScene;
            serialized.FindProperty("arrivalPoint").stringValue = shop.FrontPoint;
            serialized.FindProperty("open").boolValue = true;
            serialized.FindProperty("openLabel").stringValue = "外へ出る";
            serialized.FindProperty("closedLabel").stringValue = string.Empty;
            serialized.FindProperty("title").stringValue = "出口";
            serialized.FindProperty("description").stringValue = "地上の通りへ戻る。";
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void PlaceSpawn(Transform root)
        {
            var spawn = new GameObject("PlayerSpawn");
            spawn.transform.SetParent(root, false);
            spawn.transform.localPosition = new Vector3(0f, 0.05f, 1.8f);
            spawn.AddComponent<PlayerSpawnPoint>();
        }

        private static void PlaceVolume()
        {
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(VolumeProfilePath);
            var holder = new GameObject("Global Volume");
            var volume = holder.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.sharedProfile = profile;
            holder.AddComponent<FloorPostProcessing>();
            if (profile == null) Debug.LogWarning($"ポストプロセスの設定が無い: {VolumeProfilePath}");
        }

        private static void BakeNavMesh(GameObject root, Shop shop)
        {
            var surface = root.AddComponent<NavMeshSurface>();
            surface.collectObjects = CollectObjects.Children;
            surface.useGeometry = UnityEngine.AI.NavMeshCollectGeometry.PhysicsColliders;
            Physics.SyncTransforms();
            surface.BuildNavMesh();

            string folder = $"{SceneFolder}/{shop.Scene}";
            if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder(SceneFolder, shop.Scene);
            string path = $"{folder}/NavMesh-{shop.Scene}.asset";
            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(surface.navMeshData, path);
        }

        private static void AddToBuildSettings()
        {
            List<EditorBuildSettingsScene> scenes = EditorBuildSettings.scenes.ToList();
            bool changed = false;
            foreach (Shop shop in Shops)
            {
                string path = ScenePath(shop);
                if (!File.Exists(path) || scenes.Any(s => s.path == path)) continue;
                scenes.Add(new EditorBuildSettingsScene(path, true));
                changed = true;
            }
            if (changed) EditorBuildSettings.scenes = scenes.ToArray();
        }

        // ---- 地上の出入口 ----------------------------------------------------

        [MenuItem("Tools/TPS Dungeon/シーン/地上の店に出入口を付ける", false, 211)]
        public static void ConnectSurfaceFromMenu()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Play 中は触らない。Play を終えてから回す");
                return;
            }

            Scene surface = SceneManager.GetSceneByPath(SurfaceScenePath);
            if (!surface.isLoaded)
            {
                Debug.LogWarning($"地上のシーン（{SurfaceScenePath}）を開いてから回す");
                return;
            }

            // 手で変えて未保存のものがあれば、一緒に保存してしまわないよう、変えるだけにして保存は任せる。
            bool wasDirty = surface.isDirty;
            var log = new List<string>();
            var spawns = new HashSet<string>();
            foreach (GameObject top in surface.GetRootGameObjects())
            {
                foreach (PlayerSpawnPoint point in top.GetComponentsInChildren<PlayerSpawnPoint>(true)) spawns.Add(point.PointId);
            }

            Transform holder = null;
            foreach (GameObject top in surface.GetRootGameObjects())
            {
                foreach (SceneGate gate in top.GetComponentsInChildren<SceneGate>(true))
                {
                    Shop shop = Shops.FirstOrDefault(s => s.DoorTextId == gate.TextId);
                    if (shop == null) continue;

                    if (string.IsNullOrEmpty(gate.SceneName))
                    {
                        Undo.RecordObject(gate, "店の行き先");
                        gate.SceneName = shop.Scene;
                        PrefabUtility.RecordPrefabInstancePropertyModifications(gate);
                        log.Add($"{shop.Title}の扉の行き先を {shop.Scene} にした");
                    }

                    if (spawns.Contains(shop.FrontPoint)) continue;
                    if (holder == null) holder = FindOrCreateHolder(surface);
                    PlaceFrontSpawn(holder, gate, shop);
                    spawns.Add(shop.FrontPoint);
                    log.Add($"{shop.Title}の前にスポーン地点 {shop.FrontPoint} を置いた");
                }
            }

            if (log.Count == 0)
            {
                Debug.Log("地上の店の出入口はもう付いている");
                return;
            }

            EditorSceneManager.MarkSceneDirty(surface);
            if (wasDirty)
            {
                Debug.LogWarning("地上の店の出入口: " + string.Join(" / ", log) + "。地上のシーンに前から未保存の変更があったので保存していない。確かめてから保存する");
                return;
            }
            EditorSceneManager.SaveScene(surface);
            Debug.Log("地上の店の出入口: " + string.Join(" / ", log));
        }

        private static Transform FindOrCreateHolder(Scene surface)
        {
            foreach (GameObject top in surface.GetRootGameObjects())
            {
                if (top.name == "[Surface]")
                {
                    Transform existing = top.transform.Find("ShopSpawns");
                    if (existing != null) return existing;
                    var holder = new GameObject("ShopSpawns").transform;
                    holder.SetParent(top.transform, false);
                    Undo.RegisterCreatedObjectUndo(holder.gameObject, "店の前のスポーン地点");
                    return holder;
                }
            }

            var loose = new GameObject("ShopSpawns");
            SceneManager.MoveGameObjectToScene(loose, surface);
            return loose.transform;
        }

        /// <summary>扉の外 1.5 m の地面に、扉に背を向けて立つ地点を置く。</summary>
        private static void PlaceFrontSpawn(Transform holder, SceneGate gate, Shop shop)
        {
            Vector3 outward = gate.transform.forward;
            outward.y = 0f;
            outward = outward.sqrMagnitude > 0.01f ? outward.normalized : Vector3.forward;
            Vector3 at = gate.transform.position + outward * 1.5f;
            if (Physics.Raycast(at + Vector3.up * 3f, Vector3.down, out RaycastHit hit, 10f, ~0, QueryTriggerInteraction.Ignore)) at.y = hit.point.y + 0.05f;

            var spawn = new GameObject($"ShopSpawn_{shop.FrontPoint}");
            spawn.transform.SetParent(holder, false);
            spawn.transform.SetPositionAndRotation(at, Quaternion.LookRotation(outward, Vector3.up));
            spawn.AddComponent<PlayerSpawnPoint>().PointId = shop.FrontPoint;
            Undo.RegisterCreatedObjectUndo(spawn, "店の前のスポーン地点");
        }

        // ---- 部品 ------------------------------------------------------------

        internal static Transform Group(Transform parent, string name)
        {
            var group = new GameObject(name).transform;
            group.SetParent(parent, false);
            return group;
        }

        /// <summary>プレハブを置く（無ければ警告して空の GameObject）。プレハブとのつながりは残す。</summary>
        internal static GameObject Place(string pathWithoutExtension, Transform parent, Vector3 position, float yaw)
        {
            string path = pathWithoutExtension + ".prefab";
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            GameObject instance;
            if (prefab != null)
            {
                instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            }
            else
            {
                Debug.LogWarning($"素材が無い: {path}");
                instance = new GameObject(Path.GetFileName(pathWithoutExtension));
                instance.transform.SetParent(parent, false);
            }

            instance.transform.localPosition = position;
            instance.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            return instance;
        }

        /// <summary>置いて、見た目を包む箱の当たりを付ける（床に置く家具）。</summary>
        internal static GameObject Solid(string pathWithoutExtension, Transform parent, Vector3 position, float yaw)
        {
            GameObject instance = Place(pathWithoutExtension, parent, position, yaw);
            Bounds? local = LocalBounds(instance.transform);
            if (local.HasValue)
            {
                var box = instance.AddComponent<BoxCollider>();
                box.center = local.Value.center;
                box.size = local.Value.size;
            }
            return instance;
        }

        private static Bounds? LocalBounds(Transform root)
        {
            Bounds? result = null;
            foreach (MeshFilter filter in root.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null) continue;
                Bounds b = filter.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var corner = new Vector3((i & 1) == 0 ? b.min.x : b.max.x, (i & 2) == 0 ? b.min.y : b.max.y, (i & 4) == 0 ? b.min.z : b.max.z);
                    Vector3 local = root.InverseTransformPoint(filter.transform.TransformPoint(corner));
                    if (!result.HasValue) result = new Bounds(local, Vector3.zero);
                    else
                    {
                        Bounds grown = result.Value;
                        grown.Encapsulate(local);
                        result = grown;
                    }
                }
            }
            return result;
        }

        private static void Box(Transform parent, string name, Vector3 center, Vector3 size)
        {
            var holder = new GameObject(name);
            holder.transform.SetParent(parent, false);
            holder.transform.localPosition = center;
            holder.AddComponent<BoxCollider>().size = size;
        }

        internal static void AddLight(Transform parent, string name, Vector3 at, Color color, float intensity, float range, bool flicker)
        {
            var holder = new GameObject(name);
            holder.transform.SetParent(parent, false);
            holder.transform.localPosition = at;
            var light = holder.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = color;
            light.intensity = intensity;
            light.range = range;
            light.shadows = LightShadows.None;
            if (flicker) holder.AddComponent<FlickerLight>();
        }
    }
}

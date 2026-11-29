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
        private const string Dungeon = "Assets/ThirdParty/3D Model/Free Low Poly Dungeon Pack/Prefabs/";
        private const string Rpg = "Assets/ThirdParty/3D Model/RPGPP_LT/Prefabs/Props/";
        private const string Weapons = "Assets/ThirdParty/3D Model/Blink/Weapons/LowPoly/FreeRPGWeapons/_PREFABS/";

        private const float WallHeight = 4f;
        private static readonly Color TorchColor = new Color(1f, 0.62f, 0.32f);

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
                DoorTextId = SoulUpgradeWorld.WeaponShopTextId, Width = 10, Depth = 10, Furnish = FurnishWeaponShop,
            },
            new Shop
            {
                Scene = SceneTravel.BankScene, Title = "倉庫", FrontPoint = PlayerSpawnPoint.BankFront,
                DoorTextId = SoulUpgradeWorld.BankTextId, Width = 10, Depth = 8, Furnish = FurnishBank,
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
                    bool doorway = y == 0f && Mathf.Approximately(x, -1f);
                    if (doorway) Place(Dungeon + "SM_Wall_Stone_Doorway_Trim_WithDoor", walls, new Vector3(0f, 0f, 0f), 90f);
                    else Place(Dungeon + "SM_Wall_Stone_2x2_TrimDouble_2S", walls, new Vector3(x, y, 0f), 90f);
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

            // 売り台。奥の壁の前に横長の机。
            GameObject counter = Solid(Rpg + "Tables/rpgpp_lt_table_01", props, new Vector3(0f, 0f, depth - 2.6f), 0f);
            MakeCounter(counter, ShopKind.WeaponShop, 1, "weapon_shop_counter");
            Place(Weapons + "Axe1H_Medium", counter.transform, new Vector3(-0.7f, 0.98f, 0.1f), 0f).transform.localRotation = Quaternion.Euler(0f, 70f, 90f);
            Place(Weapons + "Mace1H_Basic", counter.transform, new Vector3(0.6f, 0.98f, -0.1f), 0f).transform.localRotation = Quaternion.Euler(0f, 110f, 90f);
            Place(Dungeon + "SM_Candle_Group_Small_Lit", counter.transform, new Vector3(1.1f, 0.95f, 0.4f), 0f);

            // 奥の壁に盾と旗。
            Place(Rpg + "Shields/rpgpp_lt_shield_wall_01a", props, new Vector3(-2.6f, 2.4f, depth - 0.12f), 180f);
            Place(Rpg + "Shields/rpgpp_lt_shield_wall_01b", props, new Vector3(2.6f, 2.4f, depth - 0.12f), 180f);
            Place(Rpg + "Banners/rpgpp_lt_banner_01a", props, new Vector3(0f, 3.5f, depth - 0.1f), 180f);

            // 左の壁に武器掛けと、立てかけた長物。
            Solid(Rpg + "Hangers/rpgpp_lt_hanger_wood_01", props, new Vector3(-half + 0.45f, 0f, 4.2f), 90f);
            string[] leaning = { "Spear2H_Medium", "Axe2H_Basic", "Staff_Medium", "Mace2H_Basic" };
            for (int i = 0; i < leaning.Length; i++)
            {
                GameObject weapon = Place(Weapons + leaning[i], props, new Vector3(-half + 0.35f, 0.05f, 3.1f + i * 0.7f), 0f);
                weapon.transform.localRotation = Quaternion.Euler(0f, 0f, -10f);
            }

            // 右の壁に盾、隅に樽と木箱。
            Place(Dungeon + "SM_Shield_Heater_Blue", props, new Vector3(half - 0.06f, 2.2f, 3.2f), 0f);
            Place(Dungeon + "SM_Shield_Heater_Blue", props, new Vector3(half - 0.06f, 2.2f, 5.0f), 0f);
            Solid(Rpg + "Containers/rpgpp_lt_barrel_01", props, new Vector3(half - 0.7f, 0f, 1.2f), 0f);
            Solid(Rpg + "Containers/rpgpp_lt_barrel_02", props, new Vector3(half - 0.7f, 0f, depth - 0.8f), 30f);
            Solid(Rpg + "Containers/rpgpp_lt_crate_01", props, new Vector3(half - 0.6f, 0f, depth - 2.2f), 0f);
            Solid(Rpg + "Containers/rpgpp_lt_crate_02", props, new Vector3(-half + 0.8f, 0f, depth - 0.9f), 15f);

            Torches(root, shop, new[] { 2.5f, 7.5f });
        }

        private static void FurnishBank(Transform root, Shop shop)
        {
            var props = Group(root, "Props");
            float half = shop.Width * 0.5f;
            float depth = shop.Depth;

            // 窓口。長い机を横に向けて部屋を仕切る。
            GameObject counter = Solid(Dungeon + "SM_Table", props, new Vector3(0f, 0f, depth - 2.6f), 90f);
            MakeCounter(counter, ShopKind.Bank, 1, "bank_counter");
            Place(Dungeon + "SM_Candle_Group_Small_Lit", counter.transform, new Vector3(0.2f, 1f, -0.8f), 0f);
            Place(Dungeon + "SM_Book_Pile_Small", counter.transform, new Vector3(-0.1f, 1f, 0.6f), 20f);

            // 奥に鍵付きの宝箱を並べる。
            for (int i = 0; i < 4; i++)
            {
                Solid(Dungeon + "SM_Chest_Wooden_Locked", props, new Vector3(-3f + i * 2f, 0f, depth - 0.7f), 90f);
            }
            Place(Rpg + "Banners/rpgpp_lt_banner_01b", props, new Vector3(0f, 3.5f, depth - 0.1f), 180f);

            // 隅に袋と木箱。
            Solid(Rpg + "Containers/rpgpp_lt_sack_02_set", props, new Vector3(-half + 0.8f, 0f, 1.2f), 0f);
            Solid(Rpg + "Containers/rpgpp_lt_crate_01", props, new Vector3(half - 0.7f, 0f, 1.3f), 90f);
            Solid(Rpg + "Containers/rpgpp_lt_crate_03", props, new Vector3(half - 0.7f, 0f, 2.6f), 80f);
            Solid(Dungeon + "SM_Crate_01", props, new Vector3(-half + 0.7f, 0f, depth - 1.0f), 10f);
            Solid(Rpg + "Benches/rpgpp_lt_bench_wood_01", props, new Vector3(-half + 0.5f, 0f, 3.2f), 90f);

            Torches(root, shop, new[] { 2f, 6f });
        }

        private static void FurnishGacha(Transform root, Shop shop)
        {
            var props = Group(root, "Props");
            float half = shop.Width * 0.5f;
            float depth = shop.Depth;

            // 宝箱の台を 3 つ。台ごとに明かりの色を変える（銅・銀・金）。
            Color[] glow = { new Color(0.95f, 0.55f, 0.3f), new Color(0.7f, 0.82f, 1f), new Color(1f, 0.82f, 0.35f) };
            for (int tier = 1; tier <= 3; tier++)
            {
                float x = (tier - 2) * 4f;
                var stand = Group(props, $"Machine_{tier}");
                stand.localPosition = new Vector3(x, 0f, depth - 2.4f);
                GameObject chest = Solid(Dungeon + "SM_Chest_Wooden_Locked", stand, Vector3.zero, 90f);
                chest.transform.localScale = Vector3.one * (1.3f + 0.15f * tier);
                MakeCounter(chest, ShopKind.Gacha, tier, $"gacha_{tier}");
                Place(Dungeon + "SM_Candle_Group_Small_Lit", stand, new Vector3(-0.9f, 0f, 0.1f), 0f);
                Place(Dungeon + "SM_Candle_Group_Small_Lit", stand, new Vector3(0.9f, 0f, -0.1f), 40f);
                AddLight(stand, "Glow", new Vector3(0f, 2.2f, -0.4f), glow[tier - 1], 2.2f, 4.5f, flicker: false);
                Place(Rpg + (tier % 2 == 0 ? "Banners/rpgpp_lt_banner_01b" : "Banners/rpgpp_lt_banner_01a"), props, new Vector3(x, 3.4f, depth - 0.1f), 180f);
            }

            Solid(Rpg + "Containers/rpgpp_lt_sack_02_set", props, new Vector3(-half + 0.8f, 0f, 1.3f), 0f);
            Solid(Rpg + "Containers/rpgpp_lt_barrel_01", props, new Vector3(half - 0.7f, 0f, 1.2f), 0f);
            Solid(Rpg + "Containers/rpgpp_lt_vase_01", props, new Vector3(half - 0.6f, 0f, depth - 0.7f), 0f);
            Solid(Rpg + "Containers/rpgpp_lt_vase_02", props, new Vector3(-half + 0.6f, 0f, depth - 0.7f), 0f);

            Torches(root, shop, new[] { 2.5f, 7.5f });
        }

        /// <summary>左右の壁の zs の位置に松明（と点光源）。</summary>
        private static void Torches(Transform root, Shop shop, float[] zs)
        {
            var torches = Group(root, "Torches");
            float half = shop.Width * 0.5f;
            foreach (float z in zs)
            {
                // 松明の部品は自分の -x へ突き出るので、右の壁はそのまま、左の壁は 180° 回す。
                GameObject east = Place(Dungeon + "SM_Torch_Mount_Large_Lit", torches, new Vector3(half - 0.08f, 2.2f, z), 0f);
                AddLight(east.transform, "Light", new Vector3(-0.3f, 0.55f, 0f), TorchColor, 2.6f, 8f, flicker: true);
                GameObject west = Place(Dungeon + "SM_Torch_Mount_Large_Lit", torches, new Vector3(-half + 0.08f, 2.2f, z), 180f);
                AddLight(west.transform, "Light", new Vector3(-0.3f, 0.55f, 0f), TorchColor, 2.6f, 8f, flicker: true);
            }
        }

        private static void MakeCounter(GameObject target, ShopKind kind, int tier, string textId)
        {
            var counter = target.AddComponent<ShopCounter>();
            counter.Kind = kind;
            counter.Tier = tier;
            counter.TextId = textId;
        }

        // ---- 出口・スポーン地点・見た目 ----------------------------------------

        private static void PlaceExit(Transform root, Shop shop)
        {
            var exit = new GameObject("Exit");
            exit.transform.SetParent(root, false);
            exit.transform.localPosition = new Vector3(0f, 1.3f, 0.3f);
            var box = exit.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = new Vector3(2.2f, 2.6f, 0.4f);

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

        private static Transform Group(Transform parent, string name)
        {
            var group = new GameObject(name).transform;
            group.SetParent(parent, false);
            return group;
        }

        /// <summary>プレハブを置く（無ければ警告して空の GameObject）。プレハブとのつながりは残す。</summary>
        private static GameObject Place(string pathWithoutExtension, Transform parent, Vector3 position, float yaw)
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
        private static GameObject Solid(string pathWithoutExtension, Transform parent, Vector3 position, float yaw)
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

        private static void AddLight(Transform parent, string name, Vector3 at, Color color, float intensity, float range, bool flicker)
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

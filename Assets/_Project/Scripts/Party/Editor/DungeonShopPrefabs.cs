using TpsDungeon.Map.Authoring;
using UnityEditor;
using UnityEngine;
using static TpsDungeon.Party.Editor.ShopInteriorScenes;

namespace TpsDungeon.Party.Editor
{
    /// <summary>
    /// ダンジョンの店の部屋（Room_Shop、2x2 セル＝10 m 四方）に置く店のプレハブ（武器屋・倉庫兼銀行・ガチャ）。
    /// - 「ダンジョンの店を作る（無いときだけ）」: プレハブのファイルが無い店だけ作る。あるプレハブには触らない（手で直したものを戻さない）。
    ///   あわせて、ランダムな階の設定（FloorConfig）で店のプレハブが空の所にだけ入れる。
    /// 原点は部屋の真ん中の床（4 セルの角）。客の立つ正面はローカル -Z で、FloorBuilder が開いているドアの方へ向ける。
    /// どの壁のどのセルにもドアが付きうる（ドアは壁の ±2.5 m の所）。ドアの内側（幅 2.6 m・奥行き 2.4 m）は空け、
    /// 家具は真ん中の 5 m 四方ほど・四隅・壁の真ん中（ドアとドアの間）に置く。
    /// ThirdParty の素材を使うので、本体のエディタで回す。
    /// </summary>
    public static class DungeonShopPrefabs
    {
        private const string Folder = "Assets/_Project/Prefabs/Map/Shops";
        public const string WeaponShopPath = Folder + "/DungeonShop_Weapon.prefab";
        public const string BankPath = Folder + "/DungeonShop_Bank.prefab";
        public const string GachaPath = Folder + "/DungeonShop_Gacha.prefab";

        [MenuItem("Tools/TPS Dungeon/シーン/ダンジョンの店を作る（無いときだけ）", false, 213)]
        public static void CreateMissingFromMenu()
        {
            int made = 0;
            made += Make(WeaponShopPath, BuildWeaponShop) ? 1 : 0;
            made += Make(BankPath, BuildBank) ? 1 : 0;
            made += Make(GachaPath, BuildGacha) ? 1 : 0;
            int linked = LinkConfigs();
            AssetDatabase.SaveAssets();
            Debug.Log($"ダンジョンの店: プレハブを {made} 個作り、階の設定 {linked} 個に参照を入れた");
        }

        private static bool Make(string path, System.Action<Transform> build)
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(path) != null) return false;
            if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets/_Project/Prefabs/Map", "Shops");

            var root = new GameObject(System.IO.Path.GetFileNameWithoutExtension(path));
            try
            {
                build(root.transform);
                PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
            return true;
        }

        /// <summary>ランダムな階の設定で、店のプレハブが空の所にだけ入れる（入っている物は変えない）。入れた設定の数。</summary>
        private static int LinkConfigs()
        {
            var weapon = AssetDatabase.LoadAssetAtPath<GameObject>(WeaponShopPath);
            var bank = AssetDatabase.LoadAssetAtPath<GameObject>(BankPath);
            var gacha = AssetDatabase.LoadAssetAtPath<GameObject>(GachaPath);
            int linked = 0;
            foreach (string guid in AssetDatabase.FindAssets("t:FloorConfig"))
            {
                var config = AssetDatabase.LoadAssetAtPath<FloorConfig>(AssetDatabase.GUIDToAssetPath(guid));
                if (config == null || config.layoutShape == FloorLayoutShape.Boss) continue;
                bool changed = false;
                if (config.weaponShopPrefab == null && weapon != null) { config.weaponShopPrefab = weapon; changed = true; }
                if (config.bankPrefab == null && bank != null) { config.bankPrefab = bank; changed = true; }
                if (config.gachaPrefab == null && gacha != null) { config.gachaPrefab = gacha; changed = true; }
                if (!changed) continue;
                EditorUtility.SetDirty(config);
                linked++;
            }
            return linked;
        }

        // ---- 部屋の寸法 --------------------------------------------------------

        // 部屋の真ん中から四隅の置き物までの距離（壁の内側から 0.7 m ほど）。
        private const float Corner = 4.25f;
        // 部屋の真ん中から壁ぎわの置き物までの距離。
        private const float WallSide = 4.45f;
        private static readonly float[] Signs = { -1f, 1f };

        // ---- 武器屋 ----------------------------------------------------------

        /// <summary>机 1 つに品（基本 + 品揃えの強化の分、最大 12 本。7 本以上で 2 列）、奥に店主。奥の壁ぎわに長物を挿した樽、四隅に木箱と樽。</summary>
        private static void BuildWeaponShop(Transform root)
        {
            var display = Group(root, "Display").gameObject.AddComponent<WeaponShopDisplay>();
            display.Dungeon = true;
            GameObject table = Solid(Rpg + "Tables/rpgpp_lt_table_01", display.transform, new Vector3(0f, 0f, -0.3f), 0f);
            table.name = "Table";
            var top = new GameObject("Top").transform;
            top.SetParent(table.transform, false);
            top.localPosition = new Vector3(-0.06f, 0.96f, -0.04f);
            display.Tables.Add(top);

            var props = Group(root, "Props");
            PlaceShopkeeper(props, new Vector3(0f, 0f, 0.85f), 180f);
            // 店主の脇に木箱と立てかけた長物（飾り）。
            Floor(Rpg + "Containers/rpgpp_lt_crate_01", props, new Vector3(1.05f, 0f, 1.0f), 15f);
            GameObject spear = Place(Weapons + "Spear2H_Medium", props, new Vector3(-1.0f, 0.05f, 1.05f), 0f);
            spear.transform.localRotation = Quaternion.Euler(0f, 0f, -10f);

            // 奥の壁の真ん中に、長物を挿した樽を 2 つ。四隅に樽と木箱。
            WeaponBarrel(props, new Vector3(-0.55f, 0f, WallSide), new[] { "Spear2H_Basic", "Staff_Basic", "Spear1H_Medium" });
            WeaponBarrel(props, new Vector3(0.55f, 0f, WallSide), new[] { "Axe2H_Basic", "Spear2H_Medium", "Mace2H_Basic" });
            Floor(Rpg + "Containers/rpgpp_lt_barrel_01", props, new Vector3(-Corner, 0f, Corner), 0f);
            Floor(Rpg + "Containers/rpgpp_lt_crate_02", props, new Vector3(Corner, 0f, Corner), 20f);
            Floor(Rpg + "Containers/rpgpp_lt_barrel_02", props, new Vector3(Corner, 0f, -Corner), 40f);
            Floor(Rpg + "Containers/rpgpp_lt_crate_01", props, new Vector3(-Corner, 0f, -Corner), -10f);

            AddLight(root, "Light", new Vector3(0f, 2.8f, -0.3f), TorchColor, 1.8f, 8f, flicker: false);
        }

        /// <summary>樽に長物を何本か挿した飾り（少しずつ傾けて広げる）。</summary>
        private static void WeaponBarrel(Transform parent, Vector3 position, string[] weapons)
        {
            var group = Group(parent, "WeaponBarrel");
            group.localPosition = position;
            Floor(Rpg + "Containers/rpgpp_lt_barrel_01", group, Vector3.zero, 0f);
            for (int i = 0; i < weapons.Length; i++)
            {
                float angle = 360f * i / weapons.Length;
                var offset = Quaternion.Euler(0f, angle, 0f) * new Vector3(0.13f, 0f, 0f);
                GameObject weapon = Place(Weapons + weapons[i], group, offset + Vector3.up * 0.75f, 0f);
                weapon.transform.localRotation = Quaternion.Euler(0f, angle, 0f) * Quaternion.Euler(0f, 0f, -7f) * Quaternion.Euler(0f, 30f * i, 0f);
            }
        }

        // ---- 倉庫兼銀行 --------------------------------------------------------

        /// <summary>
        /// 倉庫らしく、手前に預け入れの台（左に倉庫の宝箱 2 つ＝持ち物を預ける画面、右に金庫の机＝ゴールドを預ける画面）、
        /// その奥に木箱を積んだ列と樽・麻袋、四隅と壁ぎわにも積んだ木箱・樽・麻袋・はしごを置く。
        /// </summary>
        private static void BuildBank(Transform root)
        {
            var props = Group(root, "Props");

            // 倉庫の箱。宝箱を 2 つ並べ、まとめて 1 つの当たりで調べられるようにする。
            // 宝箱の模型は -X が正面（錠）なので、270° 回して正面（-Z）へ向ける。
            var storage = Group(props, "Storage");
            storage.localPosition = new Vector3(-1.3f, 0f, -0.2f);
            foreach (float x in new[] { -0.62f, 0.62f })
            {
                GameObject chest = Place(Dungeon + "SM_Chest_Wooden_Locked", storage, new Vector3(x, 0f, 0f), 270f);
                chest.transform.localScale = Vector3.one * 1.15f;
            }
            var storageBox = storage.gameObject.AddComponent<BoxCollider>();
            storageBox.center = new Vector3(0f, 0.45f, 0f);
            storageBox.size = new Vector3(2.45f, 0.9f, 0.75f);
            MakeCounter(storage.gameObject, ShopKind.Storage, "storage_box");

            // 金庫。机は 90° 回してあるので、小箱は 180° 回すと錠が正面を向く。
            GameObject vault = Solid(Dungeon + "SM_Table", props, new Vector3(1.5f, 0f, -0.2f), 90f);
            vault.name = "Vault";
            MakeCounter(vault, ShopKind.Vault, "vault");
            GameObject strongbox = Place(Dungeon + "SM_Chest_Wooden_Locked", vault.transform, new Vector3(0f, 1f, 0.1f), 180f);
            strongbox.transform.localScale = Vector3.one * 0.75f;
            Place(Dungeon + "SM_Candle_Group_Small_Lit", vault.transform, new Vector3(0.25f, 1f, -0.6f), 0f);
            Place(Dungeon + "SM_Book_Pile_Small", vault.transform, new Vector3(-0.2f, 1f, 0.7f), 20f);

            // 奥の棚の列。木箱を 2〜3 段に積み、間に樽と麻袋。
            var stock = Group(props, "Stock");
            Stack(Rpg + "Containers/rpgpp_lt_crate_01", stock, new Vector3(-2.0f, 0f, 2.0f), 5f, 3);
            Stack(Rpg + "Containers/rpgpp_lt_crate_02", stock, new Vector3(-0.85f, 0f, 2.05f), -8f, 2);
            Floor(Rpg + "Containers/rpgpp_lt_barrel_01", stock, new Vector3(0.2f, 0f, 2.1f), 0f);
            Floor(Rpg + "Containers/rpgpp_lt_barrel_02", stock, new Vector3(0.95f, 0f, 2.15f), 60f);
            Stack(Rpg + "Containers/rpgpp_lt_crate_03", stock, new Vector3(2.0f, 0f, 2.0f), 12f, 2);
            Floor(Rpg + "Containers/rpgpp_lt_sack_02_set", stock, new Vector3(1.0f, 0f, 1.2f), 30f);
            Floor(Rpg + "Containers/rpgpp_lt_package_01", stock, new Vector3(-1.5f, 0f, 1.1f), -20f);

            // 奥の壁の真ん中（ドアとドアの間）に、はしごを立てかけた木箱の山。
            var back = Group(props, "BackWall");
            Stack(Rpg + "Containers/rpgpp_lt_box_wood_01", back, new Vector3(-0.55f, 0f, WallSide), 0f, 2);
            Stack(Rpg + "Containers/rpgpp_lt_crate_01", back, new Vector3(0.5f, 0f, WallSide), 0f, 2);
            GameObject ladder = Place(Rpg + "Items/rpgpp_lt_ladder_01", back, new Vector3(0f, 0f, WallSide + 0.3f), 0f);
            ladder.transform.localRotation = Quaternion.Euler(-12f, 0f, 0f);

            // 左右の壁の真ん中（ドアとドアの間）にも積んだ木箱と麻袋。
            foreach (float side in Signs)
            {
                var wall = Group(props, side < 0f ? "WestWall" : "EastWall");
                Stack(Rpg + "Containers/rpgpp_lt_crate_02", wall, new Vector3(side * WallSide, 0f, -0.5f * side), 90f, 3);
                Stack(Rpg + "Containers/rpgpp_lt_crate_01", wall, new Vector3(side * (WallSide - 0.1f), 0f, 0.5f * side), 90f, 2);
                Floor(Rpg + "Containers/rpgpp_lt_sack_02", wall, new Vector3(side * (WallSide - 0.9f), 0f, 0.1f), 20f * side);
            }

            // 四隅。奥は高く積んだ木箱、手前は樽と麻袋。
            var corners = Group(props, "Corners");
            Stack(Rpg + "Containers/rpgpp_lt_crate_01", corners, new Vector3(-Corner, 0f, Corner), 10f, 3);
            Stack(Rpg + "Containers/rpgpp_lt_crate_03", corners, new Vector3(Corner, 0f, Corner), -5f, 2);
            Floor(Rpg + "Containers/rpgpp_lt_barrel_01", corners, new Vector3(-Corner, 0f, -Corner), 0f);
            Floor(Rpg + "Containers/rpgpp_lt_sack_01", corners, new Vector3(-Corner + 0.75f, 0f, -Corner + 0.1f), 30f);
            Floor(Rpg + "Containers/rpgpp_lt_barrel_02", corners, new Vector3(Corner, 0f, -Corner), 20f);
            Floor(Rpg + "Containers/rpgpp_lt_sack_02", corners, new Vector3(Corner - 0.75f, 0f, -Corner + 0.1f), -15f);

            AddLight(root, "Light", new Vector3(0f, 2.8f, -0.4f), TorchColor, 1.8f, 7f, flicker: false);
            AddLight(root, "Light Back", new Vector3(0f, 3.0f, 2.6f), TorchColor, 1.4f, 7f, flicker: false);
        }

        /// <summary>床に置く（当たり付き）。模型の原点が真ん中にある物（木箱・麻袋など）も、下の端が床に付くよう持ち上げる。</summary>
        private static GameObject Floor(string path, Transform parent, Vector3 position, float yaw)
        {
            GameObject instance = Solid(path, parent, position, yaw);
            (float bottom, _) = VerticalExtent(instance);
            if (bottom < -0.01f) instance.transform.localPosition += Vector3.up * -bottom;
            return instance;
        }

        /// <summary>同じ箱を count 段に積む（いちばん下だけ当たりを付ける。上の段は少しずつ回してずらす）。</summary>
        private static void Stack(string path, Transform parent, Vector3 position, float yaw, int count)
        {
            GameObject bottom = Floor(path, parent, position, yaw);
            (float low, float high) = VerticalExtent(bottom);
            float height = high - low;
            if (height <= 0f) return;
            Vector3 first = bottom.transform.localPosition;
            for (int i = 1; i < count; i++)
            {
                Place(path, parent, first + Vector3.up * (height * i), yaw + (i % 2 == 0 ? -9f : 11f));
            }
        }

        /// <summary>置いた物の見た目の下の端と上の端（置いた物の原点から。回転・拡大込み）。</summary>
        private static (float bottom, float top) VerticalExtent(GameObject instance)
        {
            float bottom = float.PositiveInfinity, top = float.NegativeInfinity;
            foreach (MeshFilter filter in instance.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null) continue;
                Bounds b = filter.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var corner = new Vector3((i & 1) == 0 ? b.min.x : b.max.x, (i & 2) == 0 ? b.min.y : b.max.y, (i & 4) == 0 ? b.min.z : b.max.z);
                    float y = filter.transform.TransformPoint(corner).y - instance.transform.position.y;
                    bottom = Mathf.Min(bottom, y);
                    top = Mathf.Max(top, y);
                }
            }
            return float.IsInfinity(bottom) ? (0f, 0f) : (bottom, top);
        }

        // ---- ガチャ ----------------------------------------------------------

        /// <summary>
        /// 宝箱の台を 3 つ（銅・銀・金。地上のガチャ屋と同じ台で、魂の強化で開放した台だけ引ける）。台ごとに明かりの色を変える。
        /// 引いたまま拾わずに階を出ると失う（GachaChest の dungeon）。
        /// </summary>
        private static void BuildGacha(Transform root)
        {
            (Mesh body, Mesh lid, Material material, Vector3 hinge) = ChestParts();
            Color[] glow = { new Color(0.95f, 0.55f, 0.3f), new Color(0.7f, 0.82f, 1f), new Color(1f, 0.82f, 0.35f) };
            var machines = Group(root, "Machines");
            for (int tier = 1; tier <= 3; tier++)
            {
                var stand = Group(machines, $"Machine_{tier}");
                stand.localPosition = new Vector3((tier - 2) * 2.0f, 0f, 0.3f);

                // 宝箱の模型は -X が正面（錠）なので、270° 回して正面（-Z）へ向ける。蝶番は奥側に来る。
                var chest = Group(stand, "Chest");
                chest.localRotation = Quaternion.Euler(0f, 270f, 0f);
                chest.localScale = Vector3.one * (1.2f + 0.1f * tier);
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
                gacha.Dungeon = true;
                gacha.Lid = lidPivot;
                gacha.PrizeAnchor = anchor;

                AddLight(stand, "Glow", new Vector3(0f, 2.4f, -0.6f), glow[tier - 1], 2.0f, 4f, flicker: false);
            }

            var props = Group(root, "Props");
            Place(Dungeon + "SM_Candle_Group_Small_Lit", props, new Vector3(-3.2f, 0f, 0.4f), 0f);
            Place(Dungeon + "SM_Candle_Group_Small_Lit", props, new Vector3(3.2f, 0f, 0.2f), 40f);
            Place(Dungeon + "SM_Candle_Group_Small_Lit", props, new Vector3(-1.0f, 0f, 0.9f), 120f);
            Place(Dungeon + "SM_Candle_Group_Small_Lit", props, new Vector3(1.0f, 0f, 0.9f), 200f);
            Floor(Rpg + "Containers/rpgpp_lt_vase_01", props, new Vector3(-Corner, 0f, Corner), 0f);
            Floor(Rpg + "Containers/rpgpp_lt_vase_02", props, new Vector3(Corner, 0f, Corner), 0f);
            Floor(Rpg + "Containers/rpgpp_lt_sack_02_set", props, new Vector3(-Corner, 0f, -Corner), 0f);
            Floor(Rpg + "Containers/rpgpp_lt_barrel_01", props, new Vector3(Corner, 0f, -Corner), 0f);
        }
    }
}

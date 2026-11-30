using TpsDungeon.Map.Authoring;
using UnityEditor;
using UnityEngine;
using static TpsDungeon.Party.Editor.ShopInteriorScenes;

namespace TpsDungeon.Party.Editor
{
    /// <summary>
    /// ダンジョンの店の部屋（Room_Shop、5 m 四方）に置く店のプレハブ（武器屋・倉庫兼銀行・ガチャ）。
    /// - 「ダンジョンの店を作る（無いときだけ）」: プレハブのファイルが無い店だけ作る。あるプレハブには触らない（手で直したものを戻さない）。
    ///   あわせて、ランダムな階の設定（FloorConfig）で店のプレハブが空の所にだけ入れる。
    /// 原点はセルの真ん中の床。客の立つ正面はローカル -Z で、FloorBuilder が開いているドアの方へ向ける。
    /// どの壁にもドアが付きうるので、家具は真ん中の 2.6 m 四方ほどに収め、周りを歩けるよう空ける。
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

        // ---- 武器屋 ----------------------------------------------------------

        /// <summary>机 1 つに品（基本 + 品揃えの強化の分、最大 12 本。7 本以上で 2 列）、奥に店主。</summary>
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
            Solid(Rpg + "Containers/rpgpp_lt_crate_01", props, new Vector3(1.05f, 0f, 1.0f), 15f);
            GameObject spear = Place(Weapons + "Spear2H_Medium", props, new Vector3(-1.0f, 0.05f, 1.05f), 0f);
            spear.transform.localRotation = Quaternion.Euler(0f, 0f, -10f);

            AddLight(root, "Light", new Vector3(0f, 2.8f, -0.3f), TorchColor, 1.6f, 6f, flicker: false);
        }

        // ---- 倉庫兼銀行 --------------------------------------------------------

        /// <summary>左に倉庫の宝箱（持ち物を預ける画面）、右に金庫の机（ゴールドを預ける画面）。</summary>
        private static void BuildBank(Transform root)
        {
            var props = Group(root, "Props");

            // 宝箱の模型は -X が正面（錠）なので、270° 回して正面（-Z）へ向ける。
            var storage = Group(props, "Storage");
            storage.localPosition = new Vector3(-0.85f, 0f, 0.2f);
            GameObject chest = Place(Dungeon + "SM_Chest_Wooden_Locked", storage, Vector3.zero, 270f);
            chest.transform.localScale = Vector3.one * 1.15f;
            var storageBox = storage.gameObject.AddComponent<BoxCollider>();
            storageBox.center = new Vector3(0f, 0.45f, 0f);
            storageBox.size = new Vector3(1.2f, 0.9f, 0.75f);
            MakeCounter(storage.gameObject, ShopKind.Storage, "storage_box");

            // 金庫。机は 90° 回してあるので、小箱は 180° 回すと錠が正面を向く。
            GameObject vault = Solid(Dungeon + "SM_Table", props, new Vector3(0.85f, 0f, 0.2f), 90f);
            vault.name = "Vault";
            MakeCounter(vault, ShopKind.Vault, "vault");
            GameObject strongbox = Place(Dungeon + "SM_Chest_Wooden_Locked", vault.transform, new Vector3(0f, 1f, 0.1f), 180f);
            strongbox.transform.localScale = Vector3.one * 0.75f;
            Place(Dungeon + "SM_Candle_Group_Small_Lit", vault.transform, new Vector3(0.25f, 1f, -0.6f), 0f);

            AddLight(root, "Light", new Vector3(0f, 2.8f, -0.2f), TorchColor, 1.6f, 6f, flicker: false);
        }

        // ---- ガチャ ----------------------------------------------------------

        /// <summary>宝箱の台 1 つ。台は開放した中で一番上（GachaChest の dungeon）。</summary>
        private static void BuildGacha(Transform root)
        {
            (Mesh body, Mesh lid, Material material, Vector3 hinge) = ChestParts();
            var stand = Group(root, "Machine");
            stand.localPosition = new Vector3(0f, 0f, 0.2f);

            // 宝箱の模型は -X が正面（錠）なので、270° 回して正面（-Z）へ向ける。蝶番は奥側に来る。
            var chest = Group(stand, "Chest");
            chest.localRotation = Quaternion.Euler(0f, 270f, 0f);
            chest.localScale = Vector3.one * 1.45f;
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
            gacha.Dungeon = true;
            gacha.Lid = lidPivot;
            gacha.PrizeAnchor = anchor;

            Place(Dungeon + "SM_Candle_Group_Small_Lit", stand, new Vector3(-1.0f, 0f, 0.1f), 0f);
            Place(Dungeon + "SM_Candle_Group_Small_Lit", stand, new Vector3(1.0f, 0f, -0.1f), 40f);
            AddLight(stand, "Glow", new Vector3(0f, 2.4f, -0.6f), new Color(1f, 0.82f, 0.35f), 2.2f, 4.5f, flicker: false);
        }
    }
}

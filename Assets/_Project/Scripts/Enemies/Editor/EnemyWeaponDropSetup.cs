using TpsDungeon.Items;
using UnityEditor;
using UnityEngine;

namespace TpsDungeon.Enemies.Editor
{
    /// <summary>
    /// 敵のプレハブに武器のドロップ（EnemyWeaponDrop）と、ドロップ表で引く id（EnemyIdentity）を付ける。何度実行しても同じ結果になる。
    /// 敵のプレハブを足したときに使う。
    /// </summary>
    public static class EnemyWeaponDropSetup
    {
        private const string PrefabFolder = EnemyIdentitySetup.PrefabFolder;

        [MenuItem("Tools/TPS Dungeon/敵/敵に武器のドロップを付ける", false, 405)]
        public static void SetupFromMenu()
        {
            Debug.Log(Setup());
        }

        public static string Setup()
        {
            int count = 0;
            foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { PrefabFolder }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                GameObject root = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    if (root.GetComponent<EnemyHealth>() == null) continue;

                    var identity = root.GetComponent<EnemyIdentity>();
                    if (identity == null) identity = root.AddComponent<EnemyIdentity>();
                    // 書いてある id（ボスの boss_l1 など）は残し、空のときだけ名前から付ける。
                    if (string.IsNullOrEmpty(identity.Id))
                        EnemyIdentitySetup.Assign(identity, EnemyIdentitySetup.IdFromPrefabName(System.IO.Path.GetFileNameWithoutExtension(path)));
                    if (root.GetComponent<EnemyWeaponDrop>() == null) root.AddComponent<EnemyWeaponDrop>();
                    PrefabUtility.SaveAsPrefabAsset(root, path);
                    count++;
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(root);
                }
            }

            return $"敵 {count} 体に武器のドロップを付けた";
        }
    }
}

using System.Text;
using UnityEditor;
using UnityEngine;

namespace TpsDungeon.Enemies.Editor
{
    /// <summary>
    /// 敵の id（EnemyIdentity）まわりの部品。id はプレハブ名の snake_case（LavaSlime → lava_slime）。
    /// 全プレハブの id を名前から付け直すメニューは、ボスの id（boss_l1 など）を壊すので外した。新しい敵は id を直に書く。
    /// </summary>
    public static class EnemyIdentitySetup
    {
        public const string PrefabFolder = "Assets/_Project/Prefabs/Enemies";

        public static void Assign(EnemyIdentity identity, string id)
        {
            var serialized = new SerializedObject(identity);
            serialized.FindProperty("id").stringValue = id;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>プレハブ名から id を作る。LavaSlime → lava_slime。古い「グループ_モデル」の名前なら _ より後ろだけ使う（Big_Orc → orc）。</summary>
        public static string IdFromPrefabName(string prefabName)
        {
            int underscore = prefabName.IndexOf('_');
            return ToSnakeCase(underscore >= 0 ? prefabName.Substring(underscore + 1) : prefabName);
        }

        /// <summary>LavaSlime → lava_slime。</summary>
        public static string ToSnakeCase(string name)
        {
            var builder = new StringBuilder(name.Length + 4);
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                if (char.IsUpper(c) && i > 0 && name[i - 1] != '_') builder.Append('_');
                builder.Append(char.ToLowerInvariant(c));
            }

            return builder.ToString();
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using TpsDungeon.Enemies;
using UnityEditor;
using UnityEngine;

namespace TpsDungeon.Items.Editor
{
    /// <summary>
    /// 召喚の武器が呼ぶ物の表（Settings/Tables/Summons.csv）を、各武器（WeaponDefinition）の呼ぶ敵・数・倍率に書き込む。
    /// CSV を保存すると自動で取り込む。メニューからも呼べる。武器は id で、敵は敵のプレハブの EnemyIdentity の id で引く。
    /// CSV に無い武器はそのまま。読めない行は飛ばし、行番号付きでコンソールに出す。
    /// </summary>
    public sealed class SummonCsvImporter : AssetPostprocessor
    {
        public const string CsvPath = "Assets/_Project/Settings/Tables/Summons.csv";
        private const string EnemyPrefabFolder = "Assets/_Project/Prefabs/Enemies";

        [MenuItem("Tools/TPS Dungeon/CSV の取り込み/召喚", false, 113)]
        public static void Import()
        {
            if (!File.Exists(CsvPath))
            {
                Debug.LogWarning($"召喚の表が無い: {CsvPath}");
                return;
            }

            var errors = new List<string>();
            List<SummonCsv.Row> rows = SummonCsv.Parse(File.ReadAllText(CsvPath), errors);

            var weapons = new Dictionary<string, WeaponDefinition>(StringComparer.Ordinal);
            foreach (WeaponDefinition w in EnchantmentRankCsvImporter.LoadAll<WeaponDefinition>())
            {
                if (!string.IsNullOrEmpty(w.Id) && !weapons.ContainsKey(w.Id)) weapons[w.Id] = w;
            }
            Dictionary<string, GameObject> enemies = EnemyPrefabs();

            int changed = 0;
            foreach (SummonCsv.Row row in rows)
            {
                if (!weapons.TryGetValue(row.Weapon, out WeaponDefinition weapon))
                {
                    errors.Add($"{row.Line} 行目: 武器 {row.Weapon} が無い");
                    continue;
                }
                if (weapon.WeaponType == null || !weapon.WeaponType.IsSummon)
                {
                    errors.Add($"{row.Line} 行目: 武器 {row.Weapon} は召喚の武器種ではない");
                    continue;
                }

                GameObject enemy = null;
                if (row.Enemy.Length > 0 && !enemies.TryGetValue(row.Enemy, out enemy))
                {
                    errors.Add($"{row.Line} 行目: 敵 {row.Enemy} のプレハブが無い（{EnemyPrefabFolder} の敵の EnemyIdentity の id で書く）");
                    continue;
                }

                if (Write(weapon, row, enemy)) changed++;
            }

            if (changed > 0) AssetDatabase.SaveAssets();
            foreach (string error in errors) Debug.LogError($"召喚の表（{CsvPath}）の {error}");
            Debug.Log($"召喚の表を取り込んだ: {rows.Count} 行、書き換えた武器 {changed}");
        }

        private static void OnPostprocessAllAssets(string[] importedAssets, string[] deletedAssets, string[] movedAssets,
            string[] movedFromAssetPaths)
        {
            if (Array.IndexOf(importedAssets, CsvPath) < 0) return;

            // 取り込み中はほかのアセット（武器・敵のプレハブ）がまだ読めないことがあるので、落ち着いてから。
            EditorApplication.delayCall -= Import;
            EditorApplication.delayCall += Import;
        }

        /// <summary>敵の id から敵のプレハブ。</summary>
        private static Dictionary<string, GameObject> EnemyPrefabs()
        {
            var prefabs = new Dictionary<string, GameObject>(StringComparer.Ordinal);
            foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { EnemyPrefabFolder }))
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
                var identity = prefab != null ? prefab.GetComponent<EnemyIdentity>() : null;
                if (identity != null && !string.IsNullOrEmpty(identity.Id) && !prefabs.ContainsKey(identity.Id)) prefabs[identity.Id] = prefab;
            }
            return prefabs;
        }

        /// <summary>今と違えば書き換える。書き換えたら真。</summary>
        private static bool Write(WeaponDefinition weapon, SummonCsv.Row row, GameObject enemy)
        {
            var serialized = new SerializedObject(weapon);
            SerializedProperty summonEnemy = serialized.FindProperty("summonEnemy");
            SerializedProperty count = serialized.FindProperty("summonCount");
            SerializedProperty hpScale = serialized.FindProperty("summonHpScale");
            SerializedProperty damageScale = serialized.FindProperty("summonDamageScale");

            if (summonEnemy.objectReferenceValue == enemy && count.intValue == row.Count
                && Mathf.Approximately(hpScale.floatValue, row.HpScale) && Mathf.Approximately(damageScale.floatValue, row.DamageScale)) return false;

            summonEnemy.objectReferenceValue = enemy;
            count.intValue = row.Count;
            hpScale.floatValue = row.HpScale;
            damageScale.floatValue = row.DamageScale;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            return true;
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace TpsDungeon.Party.Editor
{
    /// <summary>
    /// 移動の暗転で出すヒント（Settings/Tables/Tips.csv）を、Resources の表（<see cref="TipTable"/>）に書き込む。
    /// 表のアセットが無ければ作る。CSV を保存すると自動で取り込む。メニューからも呼べる。
    /// </summary>
    public sealed class TipCsvImporter : AssetPostprocessor
    {
        public const string CsvPath = "Assets/_Project/Settings/Tables/Tips.csv";
        public const string TablePath = "Assets/_Project/Resources/Tips/Tips.asset";

        [MenuItem("Tools/TPS Dungeon/CSV の取り込み/移動のヒント", false, 101)]
        public static void Import()
        {
            if (!File.Exists(CsvPath))
            {
                Debug.LogError($"{CsvPath} が無いので、移動のヒントの CSV を取り込めない。");
                return;
            }

            var errors = new List<string>();
            List<TipCsv.Row> rows = TipCsv.Parse(File.ReadAllText(CsvPath), errors);
            foreach (string error in errors) Debug.LogError($"移動のヒントの CSV（{CsvPath}）の {error}");

            var table = AssetDatabase.LoadAssetAtPath<TipTable>(TablePath);
            if (table == null)
            {
                EnsureFolder(Path.GetDirectoryName(TablePath)?.Replace('\\', '/'));
                table = ScriptableObject.CreateInstance<TipTable>();
                AssetDatabase.CreateAsset(table, TablePath);
            }

            var entries = new List<TipTable.Entry>();
            foreach (TipCsv.Row row in rows)
            {
                entries.Add(new TipTable.Entry { id = row.Id, triggers = row.Triggers, title = row.Title, text = row.Text });
            }
            table.SetEntries(entries);
            EditorUtility.SetDirty(table);
            AssetDatabase.SaveAssets();
            Debug.Log($"移動のヒントの CSV を取り込んだ: {entries.Count} 行");
        }

        private static void EnsureFolder(string folder)
        {
            if (string.IsNullOrEmpty(folder) || AssetDatabase.IsValidFolder(folder)) return;
            EnsureFolder(Path.GetDirectoryName(folder)?.Replace('\\', '/'));
            AssetDatabase.CreateFolder(Path.GetDirectoryName(folder)?.Replace('\\', '/'), Path.GetFileName(folder));
        }

        private static void OnPostprocessAllAssets(string[] importedAssets, string[] deletedAssets, string[] movedAssets,
            string[] movedFromAssetPaths)
        {
            if (Array.IndexOf(importedAssets, CsvPath) < 0) return;

            // 取り込み中はアセットを作れないことがあるので、落ち着いてから。
            EditorApplication.delayCall -= Import;
            EditorApplication.delayCall += Import;
        }
    }
}

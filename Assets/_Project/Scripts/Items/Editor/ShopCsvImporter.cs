using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace TpsDungeon.Items.Editor
{
    /// <summary>
    /// 店の表（Settings/Tables/ShopStock.csv・GachaMachines.csv）を、店の表のアセット（Resources/Shops/ShopTable）に書き込む。
    /// どちらかの CSV を保存すると自動で取り込む。メニューからも呼べる。アセットが無ければ作る。
    /// 読めない行は飛ばし、行番号付きでコンソールに出す。
    /// </summary>
    public sealed class ShopCsvImporter : AssetPostprocessor
    {
        public const string StockCsvPath = "Assets/_Project/Settings/Tables/ShopStock.csv";
        public const string GachaCsvPath = "Assets/_Project/Settings/Tables/GachaMachines.csv";
        public const string TablePath = "Assets/_Project/Resources/" + ShopTable.ResourcePath + ".asset";

        [MenuItem("Tools/TPS Dungeon/CSV の取り込み/店の表", false, 115)]
        public static void Import()
        {
            var errors = new List<string>();
            ShopCsv.StockRow stock = File.Exists(StockCsvPath) ? ShopCsv.ParseStock(File.ReadAllText(StockCsvPath), errors) : null;
            List<ShopCsv.GachaRow> gacha = File.Exists(GachaCsvPath)
                ? ShopCsv.ParseGacha(File.ReadAllText(GachaCsvPath), errors)
                : new List<ShopCsv.GachaRow>();
            if (stock == null) Debug.LogWarning($"武器屋の品揃えの行が無い: {StockCsvPath}");

            string directory = Path.GetDirectoryName(TablePath);
            if (!string.IsNullOrEmpty(directory) && !AssetDatabase.IsValidFolder(directory))
            {
                Directory.CreateDirectory(directory);
                AssetDatabase.Refresh();
            }

            var table = AssetDatabase.LoadAssetAtPath<ShopTable>(TablePath);
            if (table == null)
            {
                table = ScriptableObject.CreateInstance<ShopTable>();
                AssetDatabase.CreateAsset(table, TablePath);
            }

            var machines = new List<ShopTable.Machine>();
            foreach (ShopCsv.GachaRow row in gacha)
            {
                machines.Add(new ShopTable.Machine { tier = row.Tier, name = row.Name, price = row.Price, weights = (float[])row.Weights.Clone() });
            }

            string before = EditorJsonUtility.ToJson(table);
            table.Assign(stock?.Stock ?? table.BaseStock, stock?.BuyMultiplier ?? table.BuyMultiplier,
                stock != null ? (float[])stock.Weights.Clone() : CopyWeights(table), machines,
                stock?.SurfaceMultiplier ?? table.SurfaceMultiplier);
            bool changed = EditorJsonUtility.ToJson(table) != before;
            if (changed)
            {
                EditorUtility.SetDirty(table);
                AssetDatabase.SaveAssets();
            }

            foreach (string error in errors) Debug.LogError($"店の表の {error}");
            Debug.Log($"店の表を取り込んだ: ガチャの台 {machines.Count}{(changed ? "" : "（変わらず）")}");
        }

        private static float[] CopyWeights(ShopTable table)
        {
            var weights = new float[ShopCsv.RankCount];
            for (int i = 0; i < weights.Length && i < table.StockWeights.Count; i++) weights[i] = table.StockWeights[i];
            return weights;
        }

        private static void OnPostprocessAllAssets(string[] importedAssets, string[] deletedAssets, string[] movedAssets,
            string[] movedFromAssetPaths)
        {
            if (Array.IndexOf(importedAssets, StockCsvPath) < 0 && Array.IndexOf(importedAssets, GachaCsvPath) < 0) return;

            // 取り込み中はアセットを作れないことがあるので、落ち着いてから。
            EditorApplication.delayCall -= Import;
            EditorApplication.delayCall += Import;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;

namespace TpsDungeon.Items
{
    /// <summary>
    /// 店の表（ShopStock.csv・GachaMachines.csv）を読む。UnityEngine に依存しない。
    /// どちらも先頭の見出し行・空行・# で始まる行は飛ばす。読めない行は飛ばして、行番号付きでエラーに積む。
    /// ランクの重みの列は E・D・C・B・A・S の順で、空なら 0。
    /// </summary>
    public static class ShopCsv
    {
        public const string StockHeader = "stock,buy_multiplier,surface_multiplier,E,D,C,B,A,S";
        public const string GachaHeader = "tier,name,price,E,D,C,B,A,S";

        /// <summary>重みの列の数（E〜S）。</summary>
        public const int RankCount = 6;

        public sealed class StockRow
        {
            public int Line;
            public int Stock;
            public float BuyMultiplier;
            public float SurfaceMultiplier = 1f;
            public float[] Weights = new float[RankCount];
        }

        public sealed class GachaRow
        {
            public int Line;
            public int Tier;
            public string Name;
            public int Price;
            public float[] Weights = new float[RankCount];
        }

        /// <summary>品揃えの表の最初の行。読める行が無ければ null。</summary>
        public static StockRow ParseStock(string text, List<string> errors)
        {
            foreach ((int line, string raw, string[] cells) in Rows(text, "stock"))
            {
                if (cells.Length < 3 + RankCount)
                {
                    errors?.Add($"{line} 行目: 列が足りない（{StockHeader}）: {raw}");
                    continue;
                }

                var row = new StockRow { Line = line };
                if (!TryParseInt(cells[0], out row.Stock) || !TryParseFloat(cells[1], out row.BuyMultiplier)
                    || !TryParseFloat(cells[2], out row.SurfaceMultiplier) || !TryParseWeights(cells, 3, row.Weights))
                {
                    errors?.Add($"{line} 行目: 数は 0 以上で: {raw}");
                    continue;
                }

                return row;
            }

            return null;
        }

        public static List<GachaRow> ParseGacha(string text, List<string> errors)
        {
            var rows = new List<GachaRow>();
            var seen = new HashSet<int>();
            foreach ((int line, string raw, string[] cells) in Rows(text, "tier"))
            {
                if (cells.Length < 3 + RankCount)
                {
                    errors?.Add($"{line} 行目: 列が足りない（{GachaHeader}）: {raw}");
                    continue;
                }

                var row = new GachaRow { Line = line, Name = cells[1] };
                if (!TryParseInt(cells[0], out row.Tier) || row.Tier < 1 || !TryParseInt(cells[2], out row.Price)
                    || !TryParseWeights(cells, 3, row.Weights))
                {
                    errors?.Add($"{line} 行目: 台は 1 以上、値段と重みは 0 以上で: {raw}");
                    continue;
                }

                if (!seen.Add(row.Tier))
                {
                    errors?.Add($"{line} 行目: 台 {row.Tier} の行が重複している");
                    continue;
                }

                rows.Add(row);
            }

            return rows;
        }

        private static IEnumerable<(int, string, string[])> Rows(string text, string headerFirstCell)
        {
            if (string.IsNullOrEmpty(text)) yield break;
            string[] lines = text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string raw = lines[i].Trim().TrimStart('﻿');
                if (raw.Length == 0 || raw.StartsWith("#", StringComparison.Ordinal)) continue;

                string[] cells = raw.Split(',');
                for (int c = 0; c < cells.Length; c++) cells[c] = cells[c].Trim();
                if (cells[0].Equals(headerFirstCell, StringComparison.OrdinalIgnoreCase)) continue;
                yield return (i + 1, raw, cells);
            }
        }

        private static bool TryParseWeights(string[] cells, int start, float[] weights)
        {
            for (int r = 0; r < RankCount; r++)
            {
                if (!TryParseFloat(cells[start + r], out weights[r])) return false;
            }

            return true;
        }

        private static bool TryParseInt(string cell, out int value)
        {
            if (cell.Length == 0)
            {
                value = 0;
                return true;
            }

            return int.TryParse(cell, NumberStyles.Integer, CultureInfo.InvariantCulture, out value) && value >= 0;
        }

        private static bool TryParseFloat(string cell, out float value)
        {
            if (cell.Length == 0)
            {
                value = 0f;
                return true;
            }

            return float.TryParse(cell, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && value >= 0f;
        }
    }
}

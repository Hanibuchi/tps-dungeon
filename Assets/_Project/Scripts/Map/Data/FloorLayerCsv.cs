using System;
using System.Collections.Generic;
using System.Globalization;

namespace TpsDungeon.Map.Data
{
    /// <summary>
    /// 層ごとの階の広さと高さ（Floors.csv）を読み、部屋数の範囲に直す。UnityEngine に依存しない。
    /// 1 行 = 層 1 つ。列は先頭の見出し行の名前で引くので、並びは自由で、知らない列は飛ばす。
    ///   layer     … 層（1 始まり）
    ///   area      … 階の平均面積（セル数、0 より大きい）。部屋の面積の合計の平均がこの値になるよう部屋数を決める
    ///   elevation … 階の床の地面からの高さ（メートル、0 以上。FloorConfig.elevation）。列が無いか空なら設定を変えない
    ///   crates_per_cell … 普通の部屋のセル 1 つあたりの木箱の数の平均（0 以上。FloorConfig.cratesPerCell）。列が無いか空なら設定を変えない
    ///   chest_chance    … 普通の部屋 1 つに宝箱を置く確率（0〜1。FloorConfig.chestChance）。列が無いか空なら設定を変えない
    ///   wall_height     … 部屋の壁の高さ（メートル、2 以上。FloorConfig.wallHeight。天井はこの高さ）。列が無いか空なら設定を変えない
    ///   weapon_shop_chance … ランダムな階に武器屋の部屋を置く確率（0〜1。FloorConfig.weaponShopChance）。列が無いか空なら設定を変えない
    ///   bank_chance     … 倉庫を開放してあるとき、ランダムな階に倉庫兼銀行の部屋を置く確率（0〜1。FloorConfig.bankChance）。同上
    ///   gacha_chance    … ランダムな階にガチャの部屋を置く確率（0〜1。FloorConfig.gachaChance）。同上
    ///   （店は種類ごとに独立に引くので、1 つの階に複数出ることもある）
    ///   shortcut_chance … その層のショートカットを解放してあるとき、ランダムな階にショートカットの部屋を置く確率（0〜1。FloorConfig.shortcutChance）。同上
    ///   bgm             … その層の階（ランダムな階とボス階）で流す曲。Assets/ThirdParty/Sound/ からのパス（FloorConfig.bgm）。列が無いか空なら設定を変えない
    ///   bgm_volume      … その曲の音量（0〜1。FloorConfig.bgmVolume）。同上
    /// 例: <c>1,27,20,0.5,0.2,5</c>
    /// 空行・# で始まる行は飛ばす。読めない行は飛ばして、行番号付きでエラーに積む。
    /// </summary>
    public static class FloorLayerCsv
    {
        public const string LayerColumn = "layer";
        public const string AreaColumn = "area";
        public const string ElevationColumn = "elevation";
        public const string CratesPerCellColumn = "crates_per_cell";
        public const string ChestChanceColumn = "chest_chance";
        public const string WallHeightColumn = "wall_height";
        public const string WeaponShopChanceColumn = "weapon_shop_chance";
        public const string BankChanceColumn = "bank_chance";
        public const string GachaChanceColumn = "gacha_chance";
        public const string ShortcutChanceColumn = "shortcut_chance";
        public const string BgmColumn = "bgm";
        public const string BgmVolumeColumn = "bgm_volume";

        /// <summary>壁の高さの下限（FloorConfig.wallHeight の Min と同じ）。</summary>
        public const float MinWallHeight = 2f;

        private static readonly string[] RequiredColumns = { LayerColumn, AreaColumn };

        public readonly struct Row
        {
            public readonly int Line;
            public readonly int Layer;
            public readonly float Area;
            /// <summary>階の高さ（メートル）。書いていなければ NaN。</summary>
            public readonly float Elevation;
            /// <summary>セル 1 つあたりの木箱の数。書いていなければ NaN。</summary>
            public readonly float CratesPerCell;
            /// <summary>部屋 1 つに宝箱を置く確率。書いていなければ NaN。</summary>
            public readonly float ChestChance;
            /// <summary>部屋の壁の高さ（メートル）。書いていなければ NaN。</summary>
            public readonly float WallHeight;
            /// <summary>店（武器屋・倉庫兼銀行・ガチャ）・ショートカットの部屋を置く確率。書いていなければ NaN。</summary>
            public readonly float WeaponShopChance;
            public readonly float BankChance;
            public readonly float GachaChance;
            public readonly float ShortcutChance;

            public Row(int line, int layer, float area, float elevation = float.NaN, float cratesPerCell = float.NaN, float chestChance = float.NaN,
                float wallHeight = float.NaN, float shortcutChance = float.NaN,
                float weaponShopChance = float.NaN, float bankChance = float.NaN, float gachaChance = float.NaN,
                string bgm = null, float bgmVolume = float.NaN)
            {
                Bgm = string.IsNullOrEmpty(bgm) ? null : bgm;
                BgmVolume = bgmVolume;
                WeaponShopChance = weaponShopChance;
                BankChance = bankChance;
                GachaChance = gachaChance;
                ShortcutChance = shortcutChance;
                Line = line;
                Layer = layer;
                Area = area;
                Elevation = elevation;
                CratesPerCell = cratesPerCell;
                ChestChance = chestChance;
                WallHeight = wallHeight;
            }

            /// <summary>曲のパス（Assets/ThirdParty/Sound/ から）。書いていなければ null。</summary>
            public readonly string Bgm;
            /// <summary>曲の音量。書いていなければ NaN。</summary>
            public readonly float BgmVolume;

            public bool HasBgm => Bgm != null;
            public bool HasBgmVolume => !float.IsNaN(BgmVolume);
            public bool HasElevation => !float.IsNaN(Elevation);
            public bool HasCratesPerCell => !float.IsNaN(CratesPerCell);
            public bool HasChestChance => !float.IsNaN(ChestChance);
            public bool HasWallHeight => !float.IsNaN(WallHeight);
            public bool HasWeaponShopChance => !float.IsNaN(WeaponShopChance);
            public bool HasBankChance => !float.IsNaN(BankChance);
            public bool HasGachaChance => !float.IsNaN(GachaChance);
            public bool HasShortcutChance => !float.IsNaN(ShortcutChance);
        }

        public static List<Row> Parse(string text, List<string> errors)
        {
            var rows = new List<Row>();
            if (string.IsNullOrEmpty(text)) return rows;

            Dictionary<string, int> columns = null;
            var seen = new HashSet<int>();
            string[] lines = text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                int line = i + 1;
                string raw = lines[i].Trim().TrimStart('﻿');
                if (raw.Length == 0 || raw.StartsWith("#", StringComparison.Ordinal)) continue;

                string[] cells = raw.Split(',');
                for (int c = 0; c < cells.Length; c++) cells[c] = cells[c].Trim();

                if (columns == null)
                {
                    columns = ReadHeader(cells, line, errors);
                    if (columns == null) return rows;
                    continue;
                }

                string Cell(string column) => columns.TryGetValue(column, out int at) && at < cells.Length ? cells[at] : "";

                if (!int.TryParse(Cell(LayerColumn), NumberStyles.None, CultureInfo.InvariantCulture, out int layer) || layer < 1)
                {
                    errors?.Add($"{line} 行目: layer は 1 以上の整数「{Cell(LayerColumn)}」");
                    continue;
                }

                string areaCell = Cell(AreaColumn);
                if (!float.TryParse(areaCell, NumberStyles.Float, CultureInfo.InvariantCulture, out float area)
                    || float.IsNaN(area) || float.IsInfinity(area) || area <= 0f)
                {
                    errors?.Add($"{line} 行目: 層 {layer} の {AreaColumn} は 0 より大きい数「{areaCell}」");
                    continue;
                }

                float elevation = float.NaN;
                string elevationCell = Cell(ElevationColumn);
                if (elevationCell.Length > 0
                    && (!float.TryParse(elevationCell, NumberStyles.Float, CultureInfo.InvariantCulture, out elevation)
                        || float.IsNaN(elevation) || float.IsInfinity(elevation) || elevation < 0f))
                {
                    errors?.Add($"{line} 行目: 層 {layer} の {ElevationColumn} は 0 以上の数「{elevationCell}」");
                    continue;
                }

                if (!TryOptional(CratesPerCellColumn, 0f, float.PositiveInfinity, out float cratesPerCell)) continue;
                if (!TryOptional(ChestChanceColumn, 0f, 1f, out float chestChance)) continue;
                if (!TryOptional(WallHeightColumn, MinWallHeight, float.PositiveInfinity, out float wallHeight)) continue;
                if (!TryOptional(WeaponShopChanceColumn, 0f, 1f, out float weaponShopChance)) continue;
                if (!TryOptional(BankChanceColumn, 0f, 1f, out float bankChance)) continue;
                if (!TryOptional(GachaChanceColumn, 0f, 1f, out float gachaChance)) continue;
                if (!TryOptional(ShortcutChanceColumn, 0f, 1f, out float shortcutChance)) continue;
                if (!TryOptional(BgmVolumeColumn, 0f, 1f, out float bgmVolume)) continue;

                if (!seen.Add(layer))
                {
                    errors?.Add($"{line} 行目: 層 {layer} の行が重複している");
                    continue;
                }

                rows.Add(new Row(line, layer, area, elevation, cratesPerCell, chestChance, wallHeight, shortcutChance, weaponShopChance, bankChance, gachaChance,
                    Cell(BgmColumn), bgmVolume));

                // 空なら NaN（設定を変えない）。書いてあれば min〜max の数。
                bool TryOptional(string column, float min, float max, out float value)
                {
                    value = float.NaN;
                    string cell = Cell(column);
                    if (cell.Length == 0) return true;
                    if (float.TryParse(cell, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                        && !float.IsNaN(value) && !float.IsInfinity(value) && value >= min && value <= max) return true;

                    errors?.Add(float.IsPositiveInfinity(max)
                        ? $"{line} 行目: 層 {layer} の {column} は {min} 以上の数「{cell}」"
                        : $"{line} 行目: 層 {layer} の {column} は {min}〜{max} の数「{cell}」");
                    value = float.NaN;
                    return false;
                }
            }

            return rows;
        }

        /// <summary>
        /// 普通の部屋 1 つあたりの平均面積（セル数）。部屋の面積を抽選の重みで平均する。重み 0 の部屋は出ないので数えない。
        /// 重みのある部屋が 1 つも無ければ 0。
        /// </summary>
        public static double MeanRoomArea(IEnumerable<RoomLayerCsv.Row> rooms)
        {
            double weighted = 0d, total = 0d;
            foreach (RoomLayerCsv.Row room in rooms)
            {
                if (room.Weight <= 0f) continue;
                weighted += room.Weight * room.Width * room.Height;
                total += room.Weight;
            }
            return total > 0d ? weighted / total : 0d;
        }

        /// <summary>
        /// 平均面積 area の階にする部屋数の範囲。上限は下限の 2 倍。
        /// 部屋数は下限〜上限から一様に引くので平均は下限の 1.5 倍で、それが「特別な部屋 specialCount 個（面積の合計 specialArea）
        /// ＋残りの面積を普通の部屋 1 つあたり meanRoomArea で割った数」になるようにする。下限は minimum を割らない。
        /// </summary>
        public static (int min, int max) RoomCountRange(float area, double meanRoomArea, double specialCount, float specialArea, int minimum)
        {
            double rooms = specialCount + Math.Max(0d, area - specialArea) / meanRoomArea;
            int min = Math.Max(minimum, (int)Math.Round(rooms / 1.5d, MidpointRounding.AwayFromZero));
            return (min, min * 2);
        }

        private static Dictionary<string, int> ReadHeader(string[] cells, int line, List<string> errors)
        {
            var columns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int c = 0; c < cells.Length; c++)
            {
                if (cells[c].Length > 0 && !columns.ContainsKey(cells[c])) columns[cells[c]] = c;
            }

            var missing = new List<string>();
            foreach (string required in RequiredColumns)
            {
                if (!columns.ContainsKey(required)) missing.Add(required);
            }
            if (missing.Count == 0) return columns;

            errors?.Add($"{line} 行目: 先頭の見出し行に {string.Join("・", missing)} の列が無い（見出しは {string.Join(",", RequiredColumns)}）");
            return null;
        }
    }
}

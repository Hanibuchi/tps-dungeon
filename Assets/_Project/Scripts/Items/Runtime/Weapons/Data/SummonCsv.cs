using System;
using System.Collections.Generic;
using System.Globalization;

namespace TpsDungeon.Items
{
    /// <summary>
    /// 召喚の武器が呼ぶ物の表（Summons.csv）を読む。UnityEngine に依存しない。
    /// 1 行 = 召喚の武器 1 本。列は先頭の見出し行の名前で引くので、並びは自由で、知らない列は飛ばす。
    ///   weapon       … 武器の id（"Weapon_StoneStatueTalisman" など）
    ///   enemy        … 呼ぶ敵の id（Enemies.csv・敵のプレハブの EnemyIdentity の id。"gunpowder_goblin" など）。空なら置物（木偶など、武器の summonModel）
    ///   count        … 1 回に呼ぶ数（1 以上の整数）。数のエンチャントの分はこれに足す。空なら 1
    ///   hp_scale     … 呼んだモブの最大 HP の倍率（0 より大きい数。元は敵のプレハブの値）。空なら 1
    ///   damage_scale … 呼んだモブの攻撃のダメージの倍率（0 以上の数）。空なら 1
    /// 例: <c>Weapon_AncientSoldierHorn,artillery_golem,2,1,1</c>
    /// 空行・# で始まる行は飛ばす。読めない行は飛ばして、行番号付きでエラーに積む。
    /// </summary>
    public static class SummonCsv
    {
        public const string WeaponColumn = "weapon";
        public const string EnemyColumn = "enemy";
        public const string CountColumn = "count";
        public const string HpScaleColumn = "hp_scale";
        public const string DamageScaleColumn = "damage_scale";

        public readonly struct Row
        {
            public readonly int Line;
            public readonly string Weapon;

            /// <summary>呼ぶ敵の id。置物なら ""。</summary>
            public readonly string Enemy;

            public readonly int Count;
            public readonly float HpScale;
            public readonly float DamageScale;

            public Row(int line, string weapon, string enemy, int count, float hpScale, float damageScale)
            {
                Line = line;
                Weapon = weapon;
                Enemy = enemy ?? "";
                Count = count;
                HpScale = hpScale;
                DamageScale = damageScale;
            }
        }

        public static List<Row> Parse(string text, List<string> errors)
        {
            var rows = new List<Row>();
            if (string.IsNullOrEmpty(text)) return rows;

            Dictionary<string, int> columns = null;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            string[] lines = text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                int line = i + 1;
                string raw = lines[i].Trim().TrimStart('﻿');
                if (raw.Length == 0 || raw.StartsWith("#", StringComparison.Ordinal)) continue;

                string[] cells = raw.Split(',');
                if (columns == null)
                {
                    columns = new Dictionary<string, int>(StringComparer.Ordinal);
                    for (int c = 0; c < cells.Length; c++) columns[cells[c].Trim().ToLowerInvariant()] = c;
                    if (!columns.ContainsKey(WeaponColumn))
                    {
                        errors?.Add($"{line} 行目: 見出しに {WeaponColumn} の列が無い");
                        return rows;
                    }
                    continue;
                }

                string Cell(string column) => columns.TryGetValue(column, out int at) && at < cells.Length ? cells[at].Trim() : "";

                string weapon = Cell(WeaponColumn);
                if (weapon.Length == 0)
                {
                    errors?.Add($"{line} 行目: weapon が空");
                    continue;
                }

                int count = 1;
                string countCell = Cell(CountColumn);
                if (countCell.Length > 0 && (!int.TryParse(countCell, NumberStyles.Integer, CultureInfo.InvariantCulture, out count) || count < 1))
                {
                    errors?.Add($"{line} 行目: {weapon} の count は 1 以上の整数「{countCell}」");
                    continue;
                }

                if (!TryScale(Cell(HpScaleColumn), false, out float hpScale))
                {
                    errors?.Add($"{line} 行目: {weapon} の hp_scale は 0 より大きい数「{Cell(HpScaleColumn)}」");
                    continue;
                }

                if (!TryScale(Cell(DamageScaleColumn), true, out float damageScale))
                {
                    errors?.Add($"{line} 行目: {weapon} の damage_scale は 0 以上の数「{Cell(DamageScaleColumn)}」");
                    continue;
                }

                if (!seen.Add(weapon))
                {
                    errors?.Add($"{line} 行目: 武器「{weapon}」の行が重複している");
                    continue;
                }

                rows.Add(new Row(line, weapon, Cell(EnemyColumn), count, hpScale, damageScale));
            }

            return rows;
        }

        /// <summary>倍率を読む。空なら 1。allowZero でなければ 0 も読めない扱い。</summary>
        private static bool TryScale(string cell, bool allowZero, out float scale)
        {
            scale = 1f;
            if (cell.Length == 0) return true;
            if (!float.TryParse(cell, NumberStyles.Float, CultureInfo.InvariantCulture, out scale)) return false;
            if (float.IsNaN(scale) || float.IsInfinity(scale)) return false;
            return allowZero ? scale >= 0f : scale > 0f;
        }
    }
}

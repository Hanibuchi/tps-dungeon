using System;
using System.Collections.Generic;
using System.Text;

namespace TpsDungeon.Party
{
    /// <summary>
    /// 移動の暗転で出すヒントの表（Tips.csv）を読む。UnityEngine に依存しない。
    /// 1 行 = ヒント 1 つ。列は先頭の見出し行の名前で引くので、並びは自由で、知らない列は飛ばす。
    ///   id      … ヒントの ID（重ならない名前）
    ///   trigger … 初めて触れたらこのヒントを出す要素（FirstTouches の key。weapon:Bow・enemy:goblin・place:gacha など）。
    ///             ; で区切って何個でも書ける。空なら一般のヒント（触れた要素のヒントが無いときに、ランダムに選ぶ）
    ///   title   … 見出し
    ///   text    … 本文。{アクション名} は今の操作の割り当てになる。\n は改行
    /// 欄を "…" で囲めば中に , を書ける（"" で " 1 つ）。空行・# で始まる行は飛ばす。読めない行は飛ばして、行番号付きでエラーに積む。
    /// </summary>
    public static class TipCsv
    {
        public const string IdColumn = "id";
        public const string TriggerColumn = "trigger";
        public const string TitleColumn = "title";
        public const string TextColumn = "text";

        private static readonly string[] RequiredColumns = { IdColumn, TriggerColumn, TitleColumn, TextColumn };

        public readonly struct Row
        {
            public readonly int Line;
            public readonly string Id;
            public readonly string[] Triggers;
            public readonly string Title;
            public readonly string Text;

            public Row(int line, string id, string[] triggers, string title, string text)
            {
                Line = line;
                Id = id;
                Triggers = triggers;
                Title = title;
                Text = text;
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

                List<string> cells = SplitCells(raw);
                if (cells == null)
                {
                    errors?.Add($"{line} 行目: \" で囲んだ欄が閉じていない");
                    continue;
                }

                if (columns == null)
                {
                    columns = ReadHeader(cells, line, errors);
                    if (columns == null) return rows;
                    continue;
                }

                string Cell(string column) => columns.TryGetValue(column, out int at) && at < cells.Count ? cells[at].Replace("\\n", "\n") : "";

                string id = Cell(IdColumn);
                if (id.Length == 0)
                {
                    errors?.Add($"{line} 行目: id が空");
                    continue;
                }
                if (!seen.Add(id))
                {
                    errors?.Add($"{line} 行目: id「{id}」の行が重複している");
                    continue;
                }

                string body = Cell(TextColumn);
                if (body.Length == 0)
                {
                    errors?.Add($"{line} 行目: {id} の text が空");
                    continue;
                }

                var triggers = new List<string>();
                foreach (string part in Cell(TriggerColumn).Split(';'))
                {
                    string trigger = part.Trim();
                    if (trigger.Length > 0 && !triggers.Contains(trigger)) triggers.Add(trigger);
                }

                rows.Add(new Row(line, id, triggers.ToArray(), Cell(TitleColumn), body));
            }

            return rows;
        }

        /// <summary>1 行を , で区切る。"…" で囲んだ欄は中の , を区切りにしない（"" は " 1 つ）。囲みが閉じていなければ null。</summary>
        private static List<string> SplitCells(string line)
        {
            var cells = new List<string>();
            var cell = new StringBuilder();
            bool quoted = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (quoted)
                {
                    if (c != '"') cell.Append(c);
                    else if (i + 1 < line.Length && line[i + 1] == '"')
                    {
                        cell.Append('"');
                        i++;
                    }
                    else quoted = false;
                }
                else if (c == '"' && cell.ToString().Trim().Length == 0)
                {
                    cell.Clear();
                    quoted = true;
                }
                else if (c == ',')
                {
                    cells.Add(cell.ToString().Trim());
                    cell.Clear();
                }
                else cell.Append(c);
            }
            if (quoted) return null;
            cells.Add(cell.ToString().Trim());
            return cells;
        }

        private static Dictionary<string, int> ReadHeader(List<string> cells, int line, List<string> errors)
        {
            var columns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int c = 0; c < cells.Count; c++)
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

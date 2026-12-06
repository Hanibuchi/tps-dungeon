using System;
using System.Collections.Generic;

namespace TpsDungeon.Party
{
    /// <summary>
    /// 移動の暗転で出すヒントの順番を決める。状態を持たない（試験しやすいように表と乱数は渡す）。
    /// 直前に初めて触れた要素（新しい順）にヒントがあれば、それを先に並べる。そのあとに一般のヒントをランダムな順で並べる。
    /// 一般のヒントは、前に出したもの（recent）をなるべく後ろへ回す。
    /// </summary>
    public static class TipPicker
    {
        /// <summary>出す順に並べたヒントの番号（entries の添え字）。</summary>
        public static List<int> Order(IReadOnlyList<TipTable.Entry> entries, IReadOnlyList<string> latest, IEnumerable<string> recent,
            Random random)
        {
            var order = new List<int>();
            if (entries == null) return order;

            if (latest != null)
            {
                foreach (string key in latest)
                {
                    var matches = new List<int>();
                    for (int i = 0; i < entries.Count; i++)
                    {
                        string[] triggers = entries[i].triggers;
                        if (triggers != null && Array.IndexOf(triggers, key) >= 0 && !order.Contains(i)) matches.Add(i);
                    }
                    Shuffle(matches, random);
                    order.AddRange(matches);
                }
            }

            var recentSet = recent != null ? new HashSet<string>(recent) : new HashSet<string>();
            var fresh = new List<int>();
            var stale = new List<int>();
            for (int i = 0; i < entries.Count; i++)
            {
                if (!entries[i].IsGeneral) continue;
                if (recentSet.Contains(entries[i].id)) stale.Add(i);
                else fresh.Add(i);
            }
            Shuffle(fresh, random);
            Shuffle(stale, random);
            order.AddRange(fresh);
            order.AddRange(stale);
            return order;
        }

        private static void Shuffle(List<int> list, Random random)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = random.Next(i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }
        }
    }
}

using System.Collections.Generic;

namespace TpsDungeon.Items
{
    /// <summary>
    /// 店の値段と抽選の決まり。状態を持たない（試験しやすいように表と乱数は渡す）。
    /// </summary>
    public static class ShopRules
    {
        /// <summary>買値。売値（魂の強化の上乗せを掛けない）× 表の倍率。武器でなければ 0。最低 1。</summary>
        public static int BuyPrice(ItemInstance item, ShopTable table, WeaponPriceTable prices = null)
        {
            if (item == null || item.Weapon == null) return 0;
            float multiplier = table != null ? table.BuyMultiplier : 3f;
            int sell = item.SellPrice(1f, prices);
            return System.Math.Max(1, (int)System.Math.Round(sell * multiplier));
        }

        /// <summary>重み（E〜S）からランクを 1 つ選ぶ。重みが全部 0 なら null。</summary>
        public static WeaponRank? PickRank(IReadOnlyList<float> weights, System.Random random)
        {
            if (weights == null) return null;
            float total = 0f;
            for (int i = 0; i < weights.Count && i < ShopCsv.RankCount; i++) total += System.Math.Max(0f, weights[i]);
            if (total <= 0f) return null;

            double roll = random.NextDouble() * total;
            for (int i = 0; i < weights.Count && i < ShopCsv.RankCount; i++)
            {
                float w = System.Math.Max(0f, weights[i]);
                if (w <= 0f) continue;
                if (roll < w) return (WeaponRank)i;
                roll -= w;
            }

            // 端数で抜けたら、重みのある最後のランク。
            for (int i = System.Math.Min(weights.Count, ShopCsv.RankCount) - 1; i >= 0; i--)
            {
                if (weights[i] > 0f) return (WeaponRank)i;
            }
            return null;
        }

        /// <summary>
        /// 重みでランクを選び、そのランクの武器を 1 本作る。そのランクに武器が無ければ、ほかの重みのあるランクから選び直す。
        /// 作れなければ null。
        /// </summary>
        public static ItemInstance RollWeapon(IReadOnlyList<float> weights, EnemyDropTable drops, System.Random random)
        {
            if (drops == null || weights == null) return null;
            var remaining = new float[ShopCsv.RankCount];
            for (int i = 0; i < remaining.Length && i < weights.Count; i++) remaining[i] = weights[i];

            for (int attempt = 0; attempt < ShopCsv.RankCount; attempt++)
            {
                WeaponRank? rank = PickRank(remaining, random);
                if (!rank.HasValue) return null;
                WeaponDefinition weapon = drops.PickWeapon(rank.Value, random);
                if (weapon != null) return ItemInstance.Create(weapon, random);
                remaining[(int)rank.Value] = 0f;
            }

            return null;
        }

        /// <summary>
        /// ガチャの台の説明。1 回の値段と、ランクごとの出やすさ（%）。ランクは表があればその色で塗る（リッチテキスト）。
        /// </summary>
        public static string MachineDetail(ShopTable.Machine machine)
        {
            if (machine == null) return string.Empty;
            float total = 0f;
            foreach (float w in machine.weights) total += System.Math.Max(0f, w);
            var text = new System.Text.StringBuilder();
            text.Append($"<color=#F8DC96>1 回 {machine.price:N0} G</color>");
            WeaponRankTable ranks = WeaponRankTable.Default;
            for (int i = 0; i < machine.weights.Length && i < ShopCsv.RankCount; i++)
            {
                if (machine.weights[i] <= 0f || total <= 0f) continue;
                var rank = (WeaponRank)i;
                string label = WeaponRanks.Label(rank);
                if (ranks != null) label = $"<color=#{UnityEngine.ColorUtility.ToHtmlStringRGB(ranks.ColorOf(rank))}>{label}</color>";
                text.Append($"\nランク {label}　{machine.weights[i] / total * 100f:0.#}%");
            }
            return text.ToString();
        }

        /// <summary>出るランクの幅の文字（「E〜B」など）。重みが全部 0 なら空。</summary>
        public static string RankRange(IReadOnlyList<float> weights)
        {
            int low = -1, high = -1;
            for (int i = 0; weights != null && i < weights.Count && i < ShopCsv.RankCount; i++)
            {
                if (weights[i] <= 0f) continue;
                if (low < 0) low = i;
                high = i;
            }

            if (low < 0) return string.Empty;
            return low == high ? WeaponRanks.Label((WeaponRank)low) : $"{WeaponRanks.Label((WeaponRank)low)}〜{WeaponRanks.Label((WeaponRank)high)}";
        }
    }
}

using System;
using System.Collections.Generic;
using UnityEngine;

namespace TpsDungeon.Items
{
    /// <summary>
    /// 武器屋に並んでいる武器。ラン中の状態で、run.json（パーティーの GameSave）に一緒に書く。
    /// 階へ入ったときと転生したときに <see cref="Invalidate"/> で古くし、次に武器屋に入ったとき（<see cref="EnsureStocked"/>）に並べ直す。
    /// 店のシーンと地上を行き来しただけでは変わらない。品はランクの低い順に並べ、机の置き場所はこの並びの番号で決まる。
    /// 買った品はその番号が空き（null）になる（同じ並びのうちは補充しない。ほかの品の置き場所はずれない）。
    /// </summary>
    public static class WeaponShopStock
    {
        private static readonly List<ItemInstance> items = new List<ItemInstance>();

        /// <summary>並べ終えているか。偽なら次に開いたとき並べ直す。</summary>
        public static bool Stocked { get; private set; }

        /// <summary>並んでいる品。買った品の番号は null。</summary>
        public static IReadOnlyList<ItemInstance> Items => items;

        /// <summary>品が変わった。</summary>
        public static event Action Changed;

        /// <summary>次に開いたとき並べ直す。</summary>
        public static void Invalidate() => Stocked = false;

        /// <summary>古ければ count 本並べ直す。並べ直したら真。</summary>
        public static bool EnsureStocked(int count, ShopTable table, EnemyDropTable drops, System.Random random)
        {
            if (Stocked) return false;
            items.Clear();
            if (table != null && drops != null)
            {
                for (int i = 0; i < count; i++)
                {
                    ItemInstance item = ShopRules.RollWeapon(table.StockWeights, drops, random);
                    if (item != null) items.Add(item);
                }

                // ランクの低い順。同じランクは名前の順（並べ直すたびに机の上がばらつかないように）。
                items.Sort((a, b) =>
                {
                    int rank = ((int)a.Weapon.Rank).CompareTo((int)b.Weapon.Rank);
                    return rank != 0 ? rank : string.CompareOrdinal(a.DisplayName, b.DisplayName);
                });
            }
            else
            {
                Debug.LogWarning("店の表（Resources/" + ShopTable.ResourcePath + "）か武器の表が無いので、武器屋に品を並べられない");
            }

            Stocked = true;
            Changed?.Invoke();
            return true;
        }

        /// <summary>index 番目の品を取って返す（買ったとき）。その番号は空きになる。無ければ null。</summary>
        public static ItemInstance Take(int index)
        {
            if (index < 0 || index >= items.Count || items[index] == null) return null;
            ItemInstance item = items[index];
            items[index] = null;
            Changed?.Invoke();
            return item;
        }

        /// <summary>保存の形にする。</summary>
        public static List<ItemSaveData> Capture()
        {
            var result = new List<ItemSaveData>();
            foreach (ItemInstance item in items) result.Add(ItemSaveData.From(item));
            return result;
        }

        /// <summary>保存から戻す。stocked が偽なら、次に開いたとき並べ直す。</summary>
        public static void Restore(bool stocked, IReadOnlyList<ItemSaveData> saved, ItemCatalog catalog)
        {
            items.Clear();
            if (stocked && saved != null)
            {
                // 空きの番号も並びのまま戻す（机の置き場所がずれないように）。
                foreach (ItemSaveData entry in saved) items.Add(entry != null && !entry.IsEmpty ? entry.ToInstance(catalog) : null);
            }

            Stocked = stocked;
            Changed?.Invoke();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            items.Clear();
            Stocked = false;
            Changed = null;
        }
    }
}

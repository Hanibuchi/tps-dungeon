using System;
using System.Collections.Generic;
using UnityEngine;

namespace TpsDungeon.Items
{
    /// <summary>
    /// 武器屋に並んでいる武器。ラン中の状態で、run.json（パーティーの GameSave）に一緒に書く。
    /// 階へ入ったときと転生したときに <see cref="Invalidate"/> で古くし、次に武器屋の画面を開いたとき（<see cref="EnsureStocked"/>）に並べ直す。
    /// 店のシーンと地上を行き来しただけでは変わらない。買った品は枠ごと消える（同じ並びのうちは補充しない）。
    /// </summary>
    public static class WeaponShopStock
    {
        private static readonly List<ItemInstance> items = new List<ItemInstance>();

        /// <summary>並べ終えているか。偽なら次に開いたとき並べ直す。</summary>
        public static bool Stocked { get; private set; }

        /// <summary>並んでいる品（買った品は抜けている）。</summary>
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
            }
            else
            {
                Debug.LogWarning("店の表（Resources/" + ShopTable.ResourcePath + "）か武器の表が無いので、武器屋に品を並べられない");
            }

            Stocked = true;
            Changed?.Invoke();
            return true;
        }

        /// <summary>index 番目の品を抜いて返す（買ったとき）。無ければ null。</summary>
        public static ItemInstance Take(int index)
        {
            if (index < 0 || index >= items.Count) return null;
            ItemInstance item = items[index];
            items.RemoveAt(index);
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
                foreach (ItemSaveData entry in saved)
                {
                    ItemInstance item = entry != null && !entry.IsEmpty ? entry.ToInstance(catalog) : null;
                    if (item != null) items.Add(item);
                }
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

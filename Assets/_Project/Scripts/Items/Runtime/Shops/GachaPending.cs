using System;
using System.Collections.Generic;
using UnityEngine;

namespace TpsDungeon.Items
{
    /// <summary>ガチャの台で引いたまま、まだ拾っていない武器 1 つ分の保存の形。</summary>
    [Serializable]
    public sealed class GachaPendingSaveData
    {
        public int tier;
        public ItemSaveData item = new ItemSaveData();
    }

    /// <summary>
    /// ガチャの台ごとの、引いたまままだ拾っていない武器。ラン中の状態で、run.json（パーティーの GameSave）に一緒に書く。
    /// 宝箱が開いて中に武器が入っている間だけ持ち、拾われたら外す。店を出て戻っても、宝箱は開いたまま同じ武器が入っている。
    /// 転生すると捨てる（持ち物と同じく失う）。
    /// </summary>
    public static class GachaPending
    {
        private static readonly Dictionary<int, ItemInstance> items = new Dictionary<int, ItemInstance>();

        public static bool TryGet(int tier, out ItemInstance item) => items.TryGetValue(tier, out item) && item != null;

        public static void Set(int tier, ItemInstance item)
        {
            if (item == null) items.Remove(tier);
            else items[tier] = item;
        }

        public static void Clear(int tier) => items.Remove(tier);

        public static void ClearAll() => items.Clear();

        public static List<GachaPendingSaveData> Capture()
        {
            var result = new List<GachaPendingSaveData>();
            foreach (KeyValuePair<int, ItemInstance> pair in items)
            {
                if (pair.Value != null) result.Add(new GachaPendingSaveData { tier = pair.Key, item = ItemSaveData.From(pair.Value) });
            }
            return result;
        }

        public static void Restore(IReadOnlyList<GachaPendingSaveData> saved, ItemCatalog catalog)
        {
            items.Clear();
            if (saved == null) return;
            foreach (GachaPendingSaveData entry in saved)
            {
                if (entry?.item == null || entry.item.IsEmpty) continue;
                ItemInstance item = entry.item.ToInstance(catalog);
                if (item != null) items[entry.tier] = item;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => items.Clear();
    }
}

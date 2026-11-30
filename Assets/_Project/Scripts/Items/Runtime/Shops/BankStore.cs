using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace TpsDungeon.Items
{
    /// <summary>
    /// 地上の倉庫（銀行）に預けた持ち物とゴールド。転生しても残る（ラン中の状態の run.json とは別に持つ）。
    /// persistentDataPath の JSON（<see cref="FileName"/>）に書く。初めて使うときに読み、変えたら <see cref="Save"/> で書く。
    /// 枠の数は魂の強化で決まり、<see cref="EnsureCapacity"/> で増やす（減っても中身は消さない）。
    /// </summary>
    public static class BankStore
    {
        public const string FileName = "bank.json";

        [Serializable]
        private sealed class SaveData
        {
            public long gold;
            public List<ItemSaveData> slots = new List<ItemSaveData>();
        }

        private static Inventory items;
        private static long gold;

        /// <summary>試験でカタログを差し替える。null なら <see cref="ItemCatalog.Default"/>。</summary>
        public static ItemCatalog CatalogOverride { get; set; }

        /// <summary>保存先。試験で差し替える。</summary>
        public static string PathOverride { get; set; }

        public static string DefaultPath => Path.Combine(Application.persistentDataPath, FileName);

        private static string CurrentPath => string.IsNullOrEmpty(PathOverride) ? DefaultPath : PathOverride;

        /// <summary>預けた持ち物の枠。</summary>
        public static Inventory Items
        {
            get
            {
                EnsureLoaded();
                return items;
            }
        }

        /// <summary>預けたゴールド。</summary>
        public static long Gold
        {
            get
            {
                EnsureLoaded();
                return gold;
            }
        }

        /// <summary>預けたゴールドが変わった。</summary>
        public static event Action GoldChanged;

        /// <summary>枠を少なくとも capacity にする。</summary>
        public static void EnsureCapacity(int capacity)
        {
            EnsureLoaded();
            if (capacity > items.Count) items.ExpandBag(capacity - items.Count);
        }

        public static void SetGold(long value)
        {
            EnsureLoaded();
            value = Math.Max(0, value);
            if (gold == value) return;
            gold = value;
            GoldChanged?.Invoke();
        }

        /// <summary>書き出す。途中で落ちても前の保存が壊れないよう、一時ファイルに書いてから置き換える。</summary>
        public static void Save()
        {
            EnsureLoaded();
            var data = new SaveData { gold = gold, slots = ItemSaveData.FromSlots(items) };
            string path = CurrentPath;
            try
            {
                string directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

                string temp = path + ".tmp";
                File.WriteAllText(temp, JsonUtility.ToJson(data, true));
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            catch (IOException e)
            {
                Debug.LogWarning($"倉庫を保存できなかった: {path}\n{e.Message}");
            }
        }

        /// <summary>読み込んである中身を捨てる。次に使うとき読み直す。</summary>
        public static void Reload()
        {
            items = null;
            gold = 0;
        }

        /// <summary>中身を空にして保存も消す。</summary>
        public static void Clear()
        {
            string path = CurrentPath;
            if (File.Exists(path)) File.Delete(path);
            items = new Inventory(0, 0);
            gold = 0;
            GoldChanged?.Invoke();
        }

        private static void EnsureLoaded()
        {
            if (items != null) return;

            items = new Inventory(0, 0);
            gold = 0;
            string path = CurrentPath;
            if (!File.Exists(path)) return;

            SaveData data = null;
            try
            {
                data = JsonUtility.FromJson<SaveData>(File.ReadAllText(path));
            }
            catch (Exception e) when (e is IOException || e is ArgumentException)
            {
                Debug.LogWarning($"倉庫を読めなかった: {path}\n{e.Message}");
            }

            if (data == null) return;
            gold = Math.Max(0, data.gold);
            if (data.slots != null && data.slots.Count > 0)
            {
                items.ExpandBag(data.slots.Count);
                ItemSaveData.RestoreSlots(items, data.slots, CatalogOverride ?? ItemCatalog.Default);
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            items = null;
            gold = 0;
            GoldChanged = null;
        }
    }
}

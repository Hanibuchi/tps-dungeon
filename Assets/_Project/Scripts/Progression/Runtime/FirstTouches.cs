using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace TpsDungeon.Progression
{
    /// <summary>
    /// 初めて触れた要素（武器の種類・敵・店・死など）の記録。移動の暗転で出すヒント（LoadingTips）が、
    /// 直前に初めて触れた要素のヒントを選ぶのに使う。
    /// 触れた要素の key は死んでも残し、persistentDataPath の touched.json に書く（セーブの消去で消える）。
    /// 「直前に初めて触れた」（<see cref="Latest"/>）は覚えておかず、ヒントを出したら <see cref="ConsumeLatest"/> で消す。
    /// key は「種類:名前」の形（weapon:Bow、enemy:goblin、place:Gacha。place はシーンの名前）。ヒントの表（Tips.csv）の trigger 列と同じ書き方。
    /// </summary>
    public static class FirstTouches
    {
        public const string FileName = "touched.json";

        public const string Gold = "item:gold";
        public const string Death = "event:death";
        public const string Unique = "item:unique";
        public const string Enchanted = "item:enchanted";

        public static string Weapon(string weaponType) => "weapon:" + weaponType;
        public static string Enemy(string enemyId) => "enemy:" + enemyId;
        public static string Place(string place) => "place:" + place;

        [Serializable]
        private sealed class SaveData
        {
            public List<string> keys = new List<string>();
        }

        private static HashSet<string> touched;
        private static List<string> order;
        private static string overridePath;

        /// <summary>直前に初めて触れた要素の key（新しい順）。ヒントを出したら消す。</summary>
        private static readonly List<string> latest = new List<string>();

        public static string DefaultPath => Path.Combine(Application.persistentDataPath, FileName);

        /// <summary>保存先を差し替える（テスト用）。null か空なら既定の場所に戻す。読み込んだ状態も捨てる。</summary>
        public static string PathOverride
        {
            get => overridePath;
            set
            {
                overridePath = value;
                touched = null;
                order = null;
                latest.Clear();
            }
        }

        private static string FilePath => string.IsNullOrEmpty(overridePath) ? DefaultPath : overridePath;

        /// <summary>初めて触れた要素があった（key を渡す）。</summary>
        public static event Action<string> FirstTouched;

        /// <summary>まだヒントを出していない、直前に初めて触れた要素（新しい順）。</summary>
        public static IReadOnlyList<string> Latest => latest;

        public static bool Has(string key)
        {
            Load();
            return !string.IsNullOrEmpty(key) && touched.Contains(key);
        }

        /// <summary>key に触れた。初めてなら覚えて書き、真を返す。</summary>
        public static bool Touch(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            Load();
            if (!touched.Add(key)) return false;

            order.Add(key);
            latest.Remove(key);
            latest.Insert(0, key);
            Save();
            FirstTouched?.Invoke(key);
            return true;
        }

        /// <summary>直前に初めて触れた要素の記録を消す（ヒントを出し終えた）。</summary>
        public static void ConsumeLatest() => latest.Clear();

        /// <summary>覚えた要素を全部忘れ、ファイルも消す（セーブの消去）。</summary>
        public static void ClearAll()
        {
            touched = new HashSet<string>(StringComparer.Ordinal);
            order = new List<string>();
            latest.Clear();
            if (File.Exists(FilePath)) File.Delete(FilePath);
        }

        public static string ToJson(IEnumerable<string> keys) => JsonUtility.ToJson(new SaveData { keys = new List<string>(keys) });

        public static List<string> FromJson(string json)
        {
            if (string.IsNullOrEmpty(json)) return new List<string>();
            SaveData data = JsonUtility.FromJson<SaveData>(json);
            return data?.keys ?? new List<string>();
        }

        private static void Load()
        {
            if (touched != null) return;
            touched = new HashSet<string>(StringComparer.Ordinal);
            order = new List<string>();
            try
            {
                if (!File.Exists(FilePath)) return;
                foreach (string key in FromJson(File.ReadAllText(FilePath)))
                {
                    if (!string.IsNullOrEmpty(key) && touched.Add(key)) order.Add(key);
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"初めて触れた要素の記録（{FilePath}）が読めないので、空から始める: {e.Message}");
            }
        }

        private static void Save()
        {
            try
            {
                string directory = Path.GetDirectoryName(FilePath);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                File.WriteAllText(FilePath, ToJson(order));
            }
            catch (Exception e)
            {
                Debug.LogWarning($"初めて触れた要素の記録（{FilePath}）を書けない: {e.Message}");
            }
        }
    }
}

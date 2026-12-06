using System;
using System.Collections.Generic;
using UnityEngine;

namespace TpsDungeon.Party
{
    /// <summary>
    /// 移動の暗転で出すヒントの表。Settings/Tables/Tips.csv をエディタが取り込んで中身を入れる（TipCsvImporter）。
    /// Resources に置き、実行中は <see cref="Default"/> で引く。
    /// </summary>
    [CreateAssetMenu(menuName = "TPS Dungeon/Tip Table", fileName = "Tips")]
    public sealed class TipTable : ScriptableObject
    {
        public const string ResourcePath = "Tips/Tips";

        [Serializable]
        public struct Entry
        {
            public string id;
            [Tooltip("初めて触れたらこのヒントを出す要素（FirstTouches の key）。空なら一般のヒント。")]
            public string[] triggers;
            public string title;
            [TextArea] public string text;

            public bool IsGeneral => triggers == null || triggers.Length == 0;
        }

        [SerializeField] private List<Entry> entries = new List<Entry>();

        private static TipTable cached;
        private static bool loaded;

        public IReadOnlyList<Entry> Entries => entries;

        /// <summary>Resources の表。無ければ null。</summary>
        public static TipTable Default
        {
            get
            {
                if (!loaded)
                {
                    cached = Resources.Load<TipTable>(ResourcePath);
                    loaded = true;
                }
                return cached;
            }
        }

        /// <summary>中身を差し替える（取り込みとテストから）。</summary>
        public void SetEntries(List<Entry> value) => entries = value ?? new List<Entry>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            cached = null;
            loaded = false;
        }
    }
}

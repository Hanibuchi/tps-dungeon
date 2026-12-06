using System.Collections.Generic;
using UnityEngine;

namespace TpsDungeon.Party
{
    /// <summary>
    /// この生で拾った置き場所（<see cref="TutorialItemSpot"/>）の id。拾った置き場所には、地上へ戻ってももう出さない。
    /// ラン中の状態で、run.json（パーティーの GameSave）に一緒に書く。転生（死んだあと）とセーブの消去で忘れるので、次の生ではまた出る。
    /// </summary>
    public static class PickedItemSpots
    {
        private static readonly HashSet<string> ids = new HashSet<string>(System.StringComparer.Ordinal);

        public static bool Contains(string id) => !string.IsNullOrEmpty(id) && ids.Contains(id);

        public static void Add(string id)
        {
            if (!string.IsNullOrEmpty(id)) ids.Add(id);
        }

        public static void ClearAll() => ids.Clear();

        public static List<string> Capture() => new List<string>(ids);

        public static void Restore(IReadOnlyList<string> saved)
        {
            ids.Clear();
            if (saved == null) return;
            foreach (string id in saved) Add(id);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => ids.Clear();
    }
}

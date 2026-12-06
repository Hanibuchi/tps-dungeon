using System;
using System.Collections.Generic;

namespace TpsDungeon.Party
{
    /// <summary>
    /// チュートリアルの道の進み具合（実行中だけ。セーブには書かない）。
    /// - <see cref="Active"/>: 新しく始めて道の南端に立った回か。敵（<see cref="TutorialEnemySpot"/>）はこの回だけ出す
    ///   （拾う武器 <see cref="TutorialItemSpot"/> は、この生で拾うまで地上に来るたびに出す）。
    /// - 済んだ案内（対応する入力を全部押した区間）の id。もう出さない。
    /// </summary>
    public static class TutorialRun
    {
        private static readonly HashSet<string> Done = new HashSet<string>(StringComparer.Ordinal);

        public static bool Active { get; private set; }

        /// <summary>新しく始めた（GameFlow が道の南端に並べた）。済んだ案内も忘れる。</summary>
        public static void Begin()
        {
            Active = true;
            Done.Clear();
        }

        /// <summary>セーブから戻った・地上へ帰ってきたなど、新しく始めたのではない。</summary>
        public static void End() => Active = false;

        public static bool IsDone(string textId) => !string.IsNullOrEmpty(textId) && Done.Contains(textId);

        public static void MarkDone(string textId)
        {
            if (!string.IsNullOrEmpty(textId)) Done.Add(textId);
        }

        [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Active = false;
            Done.Clear();
        }
    }
}

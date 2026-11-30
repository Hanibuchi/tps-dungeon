using UnityEngine;

namespace TpsDungeon.Party
{
    /// <summary>
    /// 起動したときのセーブの読み込みを待たせる関所。タイトル画面が出ている間は閉じておき、
    /// 「続きから」「はじめる」で開ける。GameFlow は Start の頭でこれが開くのを待ってからセーブを戻す。
    /// 閉じるのはタイトル画面の Awake（GameFlow の Start より先に走る）。
    /// </summary>
    public static class BootGate
    {
        /// <summary>閉じているか（タイトル画面が出ている間）。</summary>
        public static bool Held { get; set; }

        /// <summary>この起動でタイトル画面を出し終えたか。地上へ戻ってきたとき・読み直したときにもう出さないように。</summary>
        public static bool TitleShown { get; set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Held = false;
            TitleShown = false;
        }
    }
}

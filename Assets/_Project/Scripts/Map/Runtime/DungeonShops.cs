using System;

namespace TpsDungeon.Map.Runtime
{
    /// <summary>
    /// ダンジョンの店の部屋を出すかどうかを、Map の外（パーティー・魂の強化）から教えてもらう窓口。
    /// Map は魂の強化を知らないので、倉庫を開放してあるかはパーティー側（GameFlow）が <see cref="BankUnlocked"/> に入れる。
    /// </summary>
    public static class DungeonShops
    {
        /// <summary>倉庫を開放してあるか。未設定なら開放していないとみなす（倉庫兼銀行の部屋は出ない）。</summary>
        public static Func<bool> BankUnlocked { get; set; }

        public static bool IsBankUnlocked => BankUnlocked != null && BankUnlocked();
    }
}

using System;
using TpsDungeon.Map.Data;
using TpsDungeon.Map.Generation;
using UnityEngine;

namespace TpsDungeon.Map.Runtime
{
    /// <summary>
    /// ダンジョンの店の部屋を出すかどうかを、Map の外（パーティー・魂の強化）から教えてもらう窓口と、店を確かめるためのデバッグの頼み。
    /// Map は魂の強化もパーティーも知らないので、倉庫を開放してあるか（<see cref="BankUnlocked"/>）と、先頭を店の前へ跳ばす処理
    /// （<see cref="MoveLeader"/>）はパーティー側（GameFlow）が入れる。
    /// </summary>
    public static class DungeonShops
    {
        /// <summary>倉庫を開放してあるか。未設定なら開放していないとみなす（倉庫兼銀行の部屋は出ない）。</summary>
        public static Func<bool> BankUnlocked { get; set; }

        public static bool IsBankUnlocked => BankUnlocked != null && BankUnlocked();

        /// <summary>先頭をその位置と向きへ跳ばす（デバッグで店の前へ行く）。パーティー側が入れる。</summary>
        public static Action<Transform> MoveLeader { get; set; }

        // ---- デバッグ：必ず出す店 ------------------------------------------------

        private static readonly bool[] forced = new bool[FloorGenerationParams.ShopKinds.Length];

        /// <summary>
        /// デバッグ用。その種類の店を、次に作る階から必ず（確率 1 で）出す。倉庫の開放も無視する。
        /// 保存しない（Play を抜けても残るが、エディタを開き直すかスクリプトを読み直すと消える）。
        /// </summary>
        public static bool IsForced(DungeonShopKind kind) => forced[(int)kind];

        public static void SetForced(DungeonShopKind kind, bool value) => forced[(int)kind] = value;

        public static bool AnyForced => Array.IndexOf(forced, true) >= 0;

        /// <summary>必ず出す店があれば、その確率を 1 にする（ほかの店はそのまま）。部屋数の下限も足りるよう上げる。</summary>
        public static FloorGenerationParams ApplyDebug(FloorGenerationParams parameters)
        {
            if (!AnyForced) return parameters;
            if (forced[(int)DungeonShopKind.WeaponShop]) parameters.WeaponShopChance = 1f;
            if (forced[(int)DungeonShopKind.Bank]) parameters.BankChance = 1f;
            if (forced[(int)DungeonShopKind.Gacha]) parameters.GachaChance = 1f;
            int minimum = FloorGenerationParams.MinimumRoomCount(parameters.ShortcutChance,
                parameters.WeaponShopChance, parameters.BankChance, parameters.GachaChance);
            if (parameters.MinRoomCount < minimum) parameters.MinRoomCount = minimum;
            if (parameters.MaxRoomCount < parameters.MinRoomCount) parameters.MaxRoomCount = parameters.MinRoomCount;
            return parameters;
        }
    }
}

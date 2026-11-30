using System;
using System.Collections.Generic;
using UnityEngine;

namespace TpsDungeon.Items
{
    /// <summary>
    /// 地上の店の数（武器屋の品揃えとガチャの台）。正は CSV（Settings/Tables/ShopStock.csv・GachaMachines.csv）で、保存すると取り込まれてここが書き換わる。
    /// ゲーム全体で 1 つだけ使い、Resources/<see cref="ResourcePath"/> に置く（<see cref="Default"/> で引く）。
    /// </summary>
    [CreateAssetMenu(fileName = "ShopTable", menuName = "TPS Dungeon/Shops/Shop Table")]
    public sealed class ShopTable : ScriptableObject
    {
        [Serializable]
        public sealed class Machine
        {
            [Tooltip("魂の強化「ガチャ」の値（1=E〜B、2=D〜A、3=B〜S）。")]
            public int tier = 1;

            public string name;

            [Min(0), Tooltip("1 回のゴールド。")]
            public int price;

            [Tooltip("出るランクの重み（E〜S）。")]
            public float[] weights = new float[ShopCsv.RankCount];
        }

        /// <summary>Resources から読むときのパス（拡張子なし）。</summary>
        public const string ResourcePath = "Shops/ShopTable";

        private static ShopTable cached;

        [SerializeField, Min(0), Tooltip("武器屋に並ぶ武器の基本の数。")]
        private int baseStock = 4;

        [SerializeField, Min(0f), Tooltip("買値 = 売値（強化の上乗せなし）× これ。")]
        private float buyMultiplier = 3f;

        [SerializeField, Min(0f), Tooltip("地上の武器屋に並べる数の倍率（基本＋品揃えの強化の分に掛ける）。")]
        private float surfaceMultiplier = 2f;

        [SerializeField, Tooltip("武器屋に並ぶ武器のランクの重み（E〜S）。")]
        private float[] stockWeights = new float[ShopCsv.RankCount];

        [SerializeField] private List<Machine> machines = new List<Machine>();

        /// <summary>ゲーム全体で使う表。Resources に無ければ null。</summary>
        public static ShopTable Default
        {
            get
            {
                if (cached == null) cached = Resources.Load<ShopTable>(ResourcePath);
                return cached;
            }
        }

        public int BaseStock => baseStock;
        public float BuyMultiplier => buyMultiplier;
        public float SurfaceMultiplier => surfaceMultiplier;

        /// <summary>地上の武器屋に並べる数。(基本 + 品揃えの強化の分) × 地上の倍率。</summary>
        public int SurfaceStockCount(int stockBonus) => Mathf.Max(0, Mathf.RoundToInt((baseStock + Mathf.Max(0, stockBonus)) * surfaceMultiplier));
        public IReadOnlyList<float> StockWeights => stockWeights;
        public IReadOnlyList<Machine> Machines => machines;

        /// <summary>台 tier。無ければ null。</summary>
        public Machine MachineOf(int tier) => machines.Find(m => m != null && m.tier == tier);

        /// <summary>中身を差し替える（CSV の取り込みと試験用）。</summary>
        public void Assign(int stock, float multiplier, float[] weights, List<Machine> list, float surface = 1f)
        {
            baseStock = Mathf.Max(0, stock);
            buyMultiplier = Mathf.Max(0f, multiplier);
            surfaceMultiplier = Mathf.Max(0f, surface);
            stockWeights = weights ?? new float[ShopCsv.RankCount];
            machines = list ?? new List<Machine>();
        }
    }
}

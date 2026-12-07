using TpsDungeon.Enemies;
using UnityEngine;

namespace TpsDungeon.Party
{
    /// <summary>
    /// 倒れた敵がゴールドを落とす。敵のプレハブのルートに付ける（Enemies.csv の gold 列を保存すると付いて値が入る）。
    /// 合計 gold を数枚のコイン（<see cref="GoldCoin"/>）に分けて、敵の居た所のまわりへ散らす。拾うとパーティの手持ちに入る。
    /// 呼ばれた手下は落とさない（呼び続けて稼げないように）。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(EnemyHealth))]
    [AddComponentMenu("TPS Dungeon/Enemy Gold Drop")]
    public sealed class EnemyGoldDrop : MonoBehaviour
    {
        [SerializeField, Min(0), Tooltip("落とすゴールドの合計。Enemies.csv の gold 列から入る。")]
        private int gold;

        [SerializeField, Min(0f), Tooltip("落とす物を出す高さ（敵のルートから上へ、m）。")]
        private float spawnLift = 0.6f;

        private EnemyHealth health;

        public int Gold => gold;

        private void Awake()
        {
            health = GetComponent<EnemyHealth>();
        }

        private void OnEnable()
        {
            if (health == null) health = GetComponent<EnemyHealth>();
            health.Died += OnDied;
        }

        private void OnDisable()
        {
            if (health != null) health.Died -= OnDied;
        }

        private void OnDied(EnemyHealth dead)
        {
            if (gold <= 0) return;
            if (dead != null && dead.IsSummoned) return;
            GoldCoin.Scatter(gold, transform.position + Vector3.up * spawnLift);
        }

        /// <summary>何枚に分けるか。少ない額は 1 枚、多いほど増やすが 8 枚まで。</summary>
        public static int CoinCount(int amount)
        {
            if (amount <= 0) return 0;
            return Mathf.Clamp(Mathf.CeilToInt(Mathf.Log(amount + 1, 2f)), 1, 8);
        }

        /// <summary>amount を count 枚へなるべく均等に分ける（合計は amount のまま。1 枚は 1 以上）。</summary>
        public static int[] Split(int amount, int count)
        {
            count = Mathf.Clamp(count, 1, Mathf.Max(1, amount));
            var parts = new int[count];
            int each = amount / count;
            int rest = amount - each * count;
            for (int i = 0; i < count; i++) parts[i] = each + (i < rest ? 1 : 0);
            return parts;
        }
    }
}

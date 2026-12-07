using System;
using System.Collections.Generic;
using TpsDungeon.Player;
using TpsDungeon.Progression;
using UnityEngine;

namespace TpsDungeon.Enemies
{
    /// <summary>
    /// 敵の体力。ダメージを受けて減らし、受けたことと倒れたことを知らせるだけ。
    /// ひるみ・気絶は EnemyDamageReaction、倒れたあとの始末は EnemyDeath が受け持つ。
    /// 有効な間だけ <see cref="All"/> に載る（狙う相手を探すときに、当たり判定を集めずに引けるように）。
    /// 敵のプレハブのルートに付ける。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("TPS Dungeon/Enemy Health")]
    public sealed class EnemyHealth : MonoBehaviour
    {
        private static readonly List<EnemyHealth> all = new List<EnemyHealth>();

        [SerializeField, Min(1), Tooltip("最大 HP。敵は Enemies.csv の hp 列から入る。")]
        private int maxHp = 30;

        [SerializeField, Tooltip("デバッグ用。倒れず、HP が尽きる一撃を受けたら満タンに戻る。スタン・気絶・ノックバックを好きな最大 HP で試すときに使う。")]
        private bool immortal;

        [SerializeField, Tooltip("敵ではなく、攻撃で壊せる置物（草花など）。攻撃は当たるが、狙い（雷の的・連鎖・追尾・仲間の標的）には選ばれず、ダメージの数字やコンボにも数えない。")]
        private bool prop;

        private int currentHp = -1;

        /// <summary>今居る敵（壊せる置物も含む。倒れていても有効な間は載っている）。</summary>
        public static IReadOnlyList<EnemyHealth> All => all;

        public int MaxHp => Mathf.Max(1, maxHp);

        public int CurrentHp
        {
            get
            {
                // EditMode のテストでは Awake が走らないので、初めて読まれたときに満タンにする。
                if (currentHp < 0) currentHp = MaxHp;
                return currentHp;
            }
        }

        public bool IsDead => CurrentHp <= 0;

        public bool Immortal => immortal;

        /// <summary>敵ではなく壊せる置物か（<see cref="prop"/>）。狙う相手を探すときはこれを除く。</summary>
        public bool IsProp => prop;

        /// <summary>
        /// ダメージを受けた。dealt は実際に減った量（残り HP より大きな一撃でも残り HP まで）。
        /// 倒れた一撃でも Died より先に飛ぶ。
        /// </summary>
        public event Action<EnemyHealth, DamageInfo, int> Damaged;

        /// <summary>HP が 0 になった。1 体につき 1 回だけ。</summary>
        public event Action<EnemyHealth> Died;

        private void Awake()
        {
            currentHp = MaxHp;

            // 生きている敵の体を敵のレイヤーへ移す。カメラの壁よけが敵で寄らないように（EnemyLayer）。
            // プレハブは Default のまま。壊せる置物と、ほかのレイヤーに置いたものは触らない。
            int enemyLayer = EnemyLayer.Index;
            if (!prop && enemyLayer >= 0 && gameObject.layer == 0) gameObject.layer = enemyLayer;
        }

        private void OnEnable() => all.Add(this);

        private void OnDisable() => all.Remove(this);

        /// <summary>ダメージを与える。実際に減った量を返す。倒れたあとや 0 以下の量では何もしない。</summary>
        public int TakeDamage(DamageInfo damage)
        {
            if (damage.Amount <= 0 || IsDead) return 0;

            // 死なないときは残り HP に関係なく満タンのときと同じだけ受けたことにする（スタン・気絶の起きやすさを揃えるため）。
            int dealt = Mathf.Min(damage.Amount, immortal ? MaxHp : currentHp);
            currentHp -= dealt;
            if (immortal && currentHp <= 0) currentHp = MaxHp;

            // 初めて戦った敵を覚える（移動の暗転のヒントを選ぶのに使う）。壊せる置物は数えない。
            if (!prop && dealt > 0 && TryGetComponent(out EnemyIdentity identity) && !string.IsNullOrEmpty(identity.Id))
            {
                FirstTouches.Touch(FirstTouches.Enemy(identity.Id));
            }

            Damaged?.Invoke(this, damage, dealt);
            if (currentHp <= 0) Died?.Invoke(this);
            return dealt;
        }

        /// <summary>最大 HP を value（最低 1）にして満タンにする。試験用の的を硬くするときなどに使う。</summary>
        public void SetMaxHp(int value)
        {
            maxHp = Mathf.Max(1, value);
            currentHp = maxHp;
        }

        /// <summary>壊せる置物にする（<see cref="IsProp"/>）。</summary>
        public void SetProp(bool value)
        {
            prop = value;
        }

        /// <summary>ほかの敵（スポナー）に呼ばれた手下か。呼ばれた手下は経験値も武器も落とさない。</summary>
        public bool IsSummoned { get; private set; }

        /// <summary>呼ばれた手下にする（SpawnerEnemyBrain が出した直後に呼ぶ）。</summary>
        public void MarkSummoned() => IsSummoned = true;

        /// <summary>
        /// プレイヤーが召喚した味方か。味方は敵を狙って攻撃し、プレイヤー・仲間の攻撃や狙いには選ばれない。
        /// 経験値も武器も落とさない（<see cref="IsSummoned"/> も立つ）。
        /// </summary>
        public bool IsAlly { get; private set; }

        /// <summary>
        /// 当たり判定から、プレイヤー側の攻撃が当ててよい EnemyHealth を引く（召喚した味方なら null）。
        /// 倒れているか・壊せる置物かは見ない（呼ぶ側がそれぞれ扱う）。
        /// </summary>
        public static EnemyHealth NonAllyFrom(Component collider)
        {
            if (collider == null) return null;
            var health = collider.GetComponentInParent<EnemyHealth>();
            return health != null && !health.IsAlly ? health : null;
        }

        /// <summary>敵として狙ってよいか（生きていて、壊せる置物でも味方でもない）。</summary>
        public bool IsHostileTarget => !IsDead && !prop && !IsAlly;

        /// <summary>
        /// 召喚した味方にする（出した直後に呼ぶ）。体（ルートと、今有効な当たり判定）を味方のレイヤーへ移すので、
        /// プレイヤーの攻撃・照準は素通りする。ラグドールの骨（まだ切ってある当たり判定）は触らない。
        /// </summary>
        public void MarkAlly()
        {
            IsAlly = true;
            IsSummoned = true;

            int allyLayer = AllyLayer.Index;
            if (allyLayer < 0) return;
            gameObject.layer = allyLayer;
            foreach (Collider c in GetComponentsInChildren<Collider>())
            {
                if (c.enabled) c.gameObject.layer = allyLayer;
            }
        }

        /// <summary>死なないようにする（デバッグ用）。外すとき HP が残っていればそのまま。</summary>
        public void SetImmortal(bool value)
        {
            immortal = value;
        }

        /// <summary>使い回す（プール）ときに満タンへ戻す。</summary>
        public void ResetHealth()
        {
            currentHp = MaxHp;
        }

        // 攻撃の仕組みができるまでの動作確認用（Play 中に Inspector の右上メニューから）。
        [ContextMenu("最大 HP の 10% を与える")]
        private void DebugDamageSmall() => DebugDamage(0.1f);

        [ContextMenu("最大 HP の 50% を与える")]
        private void DebugDamageLarge() => DebugDamage(0.5f);

        private void DebugDamage(float fraction)
        {
            int amount = Mathf.Max(1, Mathf.RoundToInt(MaxHp * fraction));
            TakeDamage(new DamageInfo(amount, null, -transform.forward));
        }
    }
}

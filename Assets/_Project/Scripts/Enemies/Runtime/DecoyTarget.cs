using System;
using System.Collections.Generic;
using UnityEngine;

namespace TpsDungeon.Enemies
{
    /// <summary>
    /// 敵が主人公より先に狙う的（召喚した置物や、召喚した味方のモブ）。有効な間だけ <see cref="All"/> に載り、体力を持つ。
    /// 敵の頭（EnemyBrain）は <see cref="All"/> から見えている近い物を選んでメンバーより先に狙い、攻撃が当たったら <see cref="TakeDamage"/> を呼ぶ。
    /// 体力が尽きたら <see cref="Broken"/> を知らせる（消すのは持ち主）。
    /// 召喚した置物（Combat の SummonedDecoy）は自分の体力を持つ。召喚した味方のモブ（Combat の SummonedAlly）は
    /// <see cref="LinkBody"/> で自分の体（EnemyHealth）に結び、体力もダメージもそちらに任せる。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("")]
    public sealed class DecoyTarget : MonoBehaviour
    {
        private static readonly List<DecoyTarget> all = new List<DecoyTarget>();

        private int maxHp = 1;
        private int currentHp = 1;
        private EnemyHealth body;
        private Collider bodyCollider;

        /// <summary>今居る的。</summary>
        public static IReadOnlyList<DecoyTarget> All => all;

        /// <summary>結んだ体（召喚した味方のモブ）。置物なら null。</summary>
        public EnemyHealth Body => body;

        public int MaxHp => body != null ? body.MaxHp : maxHp;
        public int CurrentHp => body != null ? body.CurrentHp : currentHp;
        public bool IsBroken => body != null ? body.IsDead : currentHp <= 0;

        /// <summary>体の当たり判定の中心。体に結んでいない・当たり判定が無ければ null。</summary>
        public Vector3? BodyCenter => bodyCollider != null && bodyCollider.enabled ? bodyCollider.bounds.center : (Vector3?)null;

        /// <summary>体力が尽きた。1 回だけ。</summary>
        public event Action<DecoyTarget> Broken;

        /// <summary>体力を value（最低 1）にして満タンにする。体に結んでいれば何もしない。</summary>
        public void SetMaxHp(int value)
        {
            maxHp = Mathf.Max(1, value);
            currentHp = maxHp;
        }

        /// <summary>体（EnemyHealth）に結ぶ。以後の体力・ダメージは体のもので、体が倒れたら <see cref="Broken"/> を知らせる。</summary>
        public void LinkBody(EnemyHealth health)
        {
            if (body != null) body.Died -= OnBodyDied;
            body = health;
            bodyCollider = health != null ? health.GetComponent<Collider>() : null;
            if (body != null) body.Died += OnBodyDied;
        }

        /// <summary>amount だけ体力を減らす。実際に減った量を返す。尽きたあとや 0 以下の量では何もしない。</summary>
        public int TakeDamage(int amount, Vector3? point = null, Vector3 direction = default)
        {
            if (amount <= 0 || IsBroken) return 0;
            if (body != null) return body.TakeDamage(new DamageInfo(amount, point, direction));

            int dealt = Mathf.Min(amount, currentHp);
            currentHp -= dealt;
            if (currentHp <= 0) Broken?.Invoke(this);
            return dealt;
        }

        private void OnBodyDied(EnemyHealth _) => Broken?.Invoke(this);

        private void OnEnable() => all.Add(this);

        private void OnDisable() => all.Remove(this);

        private void OnDestroy()
        {
            if (body != null) body.Died -= OnBodyDied;
        }
    }
}

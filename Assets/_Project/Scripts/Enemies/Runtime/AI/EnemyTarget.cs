using System;
using System.Collections.Generic;
using TpsDungeon.Player;
using UnityEngine;

namespace TpsDungeon.Enemies
{
    /// <summary>
    /// 敵が狙う相手 1 人。パーティーのメンバー（<see cref="PlayerHealth"/>）か、召喚した置物・味方のモブ（<see cref="DecoyTarget"/>）。
    /// 召喚した味方のモブ（<see cref="EnemyHealth.IsAlly"/>）の頭が狙うときは、敵（<see cref="Foe"/>）のこともある。
    /// 攻撃が当たったら <see cref="Damage"/> を呼べば、相手の種類に合わせて体力を減らす。
    /// </summary>
    public readonly struct EnemyTarget
    {
        /// <summary>置物の狙う所の高さ（m）。置物は当たり判定を持たないことがあるので、足元から決め打ちで上げる。</summary>
        private const float DecoyAimHeight = 0.8f;

        /// <summary>置物に当たったとみなす、置物の芯からの距離（m）。攻撃の範囲に足す。</summary>
        public const float DecoyRadius = 0.5f;

        public readonly PlayerHealth Character;
        public readonly DecoyTarget Decoy;

        /// <summary>召喚した味方のモブが狙う敵。</summary>
        public readonly EnemyHealth Foe;

        public EnemyTarget(PlayerHealth character)
        {
            Character = character;
            Decoy = null;
            Foe = null;
        }

        public EnemyTarget(DecoyTarget decoy)
        {
            Character = null;
            Decoy = decoy;
            Foe = null;
        }

        public EnemyTarget(EnemyHealth foe)
        {
            Character = null;
            Decoy = null;
            Foe = foe;
        }

        /// <summary>まだ狙える（居なくなっておらず、倒れても壊れてもいない）。</summary>
        public bool IsValid => Character != null
            ? Character.isActiveAndEnabled && !Character.IsDead
            : Decoy != null
                ? Decoy.isActiveAndEnabled && !Decoy.IsBroken
                : Foe != null && Foe.isActiveAndEnabled && Foe.IsHostileTarget;

        public Transform Transform => Character != null ? Character.transform
            : Decoy != null ? Decoy.transform
            : Foe != null ? Foe.transform : null;

        /// <summary>足元。</summary>
        public Vector3 Position => Transform != null ? Transform.position : Vector3.zero;

        /// <summary>撃つ・見るときに狙う所。当たり判定の中心（無ければ足元から少し上）。</summary>
        public Vector3 AimPoint
        {
            get
            {
                if (Character != null)
                {
                    var collider = Character.GetComponent<Collider>();
                    return collider != null && collider.enabled ? collider.bounds.center : Character.transform.position + Vector3.up;
                }
                if (Decoy != null) return Decoy.BodyCenter ?? Decoy.transform.position + Vector3.up * DecoyAimHeight;
                if (Foe != null)
                {
                    var collider = Foe.GetComponent<Collider>();
                    return collider != null && collider.enabled ? collider.bounds.center : Foe.transform.position + Vector3.up;
                }
                return Vector3.zero;
            }
        }

        public bool SameAs(EnemyTarget other) => Character == other.Character && Decoy == other.Decoy && Foe == other.Foe;

        /// <summary>名前（記録や確認用）。</summary>
        public string Name => Transform != null ? Transform.name : "（なし）";

        /// <summary>
        /// 敵の攻撃で誰かの体力が減った（攻撃した敵、相手、実際に減った量）。確認用の窓などが聞く。
        /// 盾や加護で減らなかった分は含まない。
        /// </summary>
        public static event Action<GameObject, EnemyTarget, int> Damaged;

        // ドメインの読み直しを切っているので、Play のたびに聞き手を外す。
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Damaged = null;

        /// <summary>amount だけ体力を減らす。メンバーなら盾と加護の軽減が掛かる。source は攻撃した敵（記録用、null でもよい）。</summary>
        public void Damage(int amount, GameObject source)
        {
            if (amount <= 0 || !IsValid) return;

            // 体を持つ相手には、当たった所と向き（攻撃した側から）を渡す（ひるみ・吹き飛びの向き）。
            Vector3 point = AimPoint;
            Vector3 direction = source != null ? Flat(point - source.transform.position).normalized : Vector3.zero;

            int dealt;
            if (Character != null)
            {
                int before = Character.CurrentHp;
                Character.Damage(amount);
                dealt = before - Character.CurrentHp;
            }
            else if (Decoy != null)
            {
                dealt = Decoy.TakeDamage(amount, point, direction);
            }
            else
            {
                dealt = Foe.TakeDamage(new DamageInfo(amount, point, direction));
            }
            if (dealt > 0) Damaged?.Invoke(source, this, dealt);
        }

        private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        /// <summary>
        /// 当たり判定から相手を引く。allySide（召喚した味方の攻撃）なら敵（味方でない EnemyHealth）だけ、
        /// そうでなければメンバーか置物（味方のモブも置物として）だけ。どれでもなければ false。
        /// </summary>
        public static bool TryFrom(Collider collider, bool allySide, out EnemyTarget target)
        {
            target = default;
            if (collider == null) return false;

            if (allySide)
            {
                var foe = collider.GetComponentInParent<EnemyHealth>();
                if (foe == null) return false;
                target = new EnemyTarget(foe);
                return target.IsValid;
            }

            return TryFrom(collider, out target);
        }

        /// <summary>当たり判定から相手を引く（敵の攻撃）。メンバーでも置物でもなければ false。</summary>
        public static bool TryFrom(Collider collider, out EnemyTarget target)
        {
            target = default;
            if (collider == null) return false;

            var character = collider.GetComponentInParent<PlayerHealth>();
            if (character != null)
            {
                target = new EnemyTarget(character);
                return target.IsValid;
            }

            var decoy = collider.GetComponentInParent<DecoyTarget>();
            if (decoy != null)
            {
                target = new EnemyTarget(decoy);
                return target.IsValid;
            }
            return false;
        }
    }

    /// <summary>
    /// 敵の攻撃の当たりを集める。球の中に居るメンバーと置物を、1 人 1 回ずつ results に入れる。
    /// 置物は当たり判定を持たないことがあるので、当たり判定に加えて <see cref="DecoyTarget.All"/> からも距離で拾う。
    /// 召喚した味方の攻撃（allySide）なら、逆に敵（味方でない・壊せる置物でない EnemyHealth）だけを拾う。
    /// </summary>
    public static class EnemyHits
    {
        private static readonly Collider[] overlap = new Collider[32];
        private static readonly RaycastHit[] rayHits = new RaycastHit[16];

        public static void Collect(Vector3 center, float radius, List<EnemyTarget> results) => Collect(center, radius, results, false);

        public static void Collect(Vector3 center, float radius, List<EnemyTarget> results, bool allySide)
        {
            results.Clear();
            if (allySide)
            {
                CollectFoes(center, radius, results);
                return;
            }

            // メンバーの体（Ally レイヤー）だけを集める。全部のレイヤーで集めると、壁・床・家具・敵で入れ物（32 個）が埋まって
            // メンバーが漏れることがある。置物は下で DecoyTarget.All から拾う。Ally レイヤーが無ければ全部から。
            int mask = AllyLayer.Mask;
            if (mask == 0) mask = ~0;
            int count = Physics.OverlapSphereNonAlloc(center, radius, overlap, mask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                if (EnemyTarget.TryFrom(overlap[i], out EnemyTarget target)) AddOnce(results, target);
            }

            float reach = radius + EnemyTarget.DecoyRadius;
            foreach (DecoyTarget decoy in DecoyTarget.All)
            {
                var target = new EnemyTarget(decoy);
                if (target.IsValid && (target.AimPoint - center).sqrMagnitude <= reach * reach) AddOnce(results, target);
            }
        }

        /// <summary>
        /// 球の中に体（当たり判定）が掛かっている敵を拾う。広い範囲で当たり判定を集めると入れ物が床や壁で溢れて敵が漏れるので、
        /// <see cref="EnemyHealth.All"/> から当たり判定への一番近い点の距離で見る。
        /// </summary>
        private static void CollectFoes(Vector3 center, float radius, List<EnemyTarget> results)
        {
            float sqr = radius * radius;
            foreach (EnemyHealth health in EnemyHealth.All)
            {
                if (health == null || !health.IsHostileTarget) continue;
                var collider = health.GetComponent<Collider>();
                Vector3 closest = collider != null && collider.enabled ? collider.ClosestPoint(center) : health.transform.position + Vector3.up;
                if ((closest - center).sqrMagnitude > sqr) continue;
                AddOnce(results, new EnemyTarget(health));
            }
        }

        /// <summary>まだ入っていなければ入れる。入れたら true。</summary>
        public static bool AddOnce(List<EnemyTarget> list, EnemyTarget target)
        {
            foreach (EnemyTarget t in list)
            {
                if (t.SameAs(target)) return false;
            }
            list.Add(target);
            return true;
        }

        /// <summary>from から to まで壁に遮られていないか（メンバー・置物・敵・ignore の中は素通し）。</summary>
        public static bool Clear(Vector3 from, Vector3 to, Transform ignore)
        {
            Vector3 delta = to - from;
            float distance = delta.magnitude;
            if (distance < 1e-3f) return true;

            int count = Physics.RaycastNonAlloc(from, delta / distance, rayHits, distance, DebrisLayer.Exclude(AllyLayer.Exclude(~0)), QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                if (IsSeeThrough(rayHits[i].collider, ignore)) continue;
                return false;
            }
            return true;
        }

        /// <summary>見通しや弾を遮らない物（自分・ほかの敵・メンバー・置物）か。</summary>
        public static bool IsSeeThrough(Collider collider, Transform ignore)
        {
            if (ignore != null && collider.transform.IsChildOf(ignore)) return true;
            return collider.GetComponentInParent<EnemyHealth>() != null
                || collider.GetComponentInParent<PlayerHealth>() != null
                || collider.GetComponentInParent<DecoyTarget>() != null;
        }
    }
}

using System.Collections.Generic;
using TpsDungeon.Enemies;
using UnityEngine;

namespace TpsDungeon.Combat
{
    /// <summary>
    /// 召喚で呼び出した味方のモブ 1 体。敵のプレハブをそのまま出し、味方にして（<see cref="EnemyHealth.MarkAlly"/>）自分で動いて敵を攻撃させる。
    /// 敵からは置物（<see cref="DecoyTarget"/>、体力は体のもの）に見えるので、メンバーと同じに、近ければ狙われる（敵を引きつける）。
    /// 普通の敵と見分けられるよう、体に青い霊気（Resources/Summons/SummonAura）を重ね、足元に青い輪を出す。
    /// 体力は敵のプレハブの値に倍率を掛ける。攻撃は 1 体の DPS（武器の DPS を呼ぶ数で割ったもの）が出るように 1 撃を決める（<see cref="EnemyBrain.SetDamageForDps"/>）。
    /// 経験値も武器も落とさない。
    /// Duration 秒経つか <see cref="Dismiss"/> されたら（呼び直し）煙を出して縮んで消える。倒れたら普段の敵と同じに倒れる。
    /// 呼んだボスが手下を呼んだら（<see cref="SpawnerEnemyBrain.MinionSpawned"/>）、手下も残りの時間で味方にし、親が消えたら一緒に消す。
    /// 手下の強さは元の敵の値のまま（ボス本体の DPS には含めない、おまけ）。
    /// RangedAttacker が出す。シーンに置く物ではない。
    /// </summary>
    [AddComponentMenu("")]
    public sealed class SummonedAlly : Summon
    {
        /// <summary>霊気の素材（Resources の中のパス）。無ければシェーダから作る。</summary>
        private const string AuraMaterialPath = "Summons/SummonAura";
        private const string AuraShaderName = "TpsDungeon/SummonAura";

        /// <summary>消える見た目を出してから、縮んで消えるまでの秒数。</summary>
        private const float VanishTime = 0.25f;

        /// <summary>出るときの魔法陣を見せる秒数と、そのあと薄くして消す秒数。</summary>
        private const float SpawnEffectHold = 1.2f;
        private const float SpawnEffectFade = 0.6f;

        /// <summary>魔法陣の素材の大きさに合う体の半径（m）。これより大きい体には魔法陣も大きくする。</summary>
        private const float SpawnEffectBodyRadius = 0.6f;

        /// <summary>足元の輪を体の半径より広げる分（m）。</summary>
        private const float RingPadding = 0.25f;

        private static readonly Color RingColor = new Color(0.4f, 0.75f, 1f, 0.85f);

        private static Material auraMaterial;

        public struct Settings
        {
            /// <summary>呼ぶ敵のプレハブ。</summary>
            public GameObject Prefab;
            public float Duration;
            public float HpScale;
            /// <summary>1 体の DPS。0 以下なら攻撃は敵のプレハブの値のまま。</summary>
            public float Dps;
            public GameObject SpawnEffect;
            public float SpawnEffectScale;
            public GameObject DismissEffect;
            public float DismissEffectScale;
            /// <summary>足元の輪の素材（照準の輪と同じ）。無ければ輪を出さない。</summary>
            public Material RingMaterial;
        }

        private readonly List<SummonedAlly> minions = new List<SummonedAlly>();
        private readonly List<(Renderer renderer, Material[] materials)> auraRenderers = new List<(Renderer, Material[])>();

        private Settings settings;
        private EnemyHealth health;
        private DecoyTarget decoy;
        private SpawnerEnemyBrain spawner;
        private RangeRing ring;
        private float bodyRadius = 0.5f;
        private float elapsed;
        private float vanishElapsed = -1f;
        private Vector3 baseScale;
        private bool died;

        public override bool IsVanishing => vanishElapsed >= 0f || died;

        /// <summary>体（敵のプレハブの EnemyHealth）。</summary>
        public EnemyHealth Health => health;

        /// <summary>地面の点 position に、facing を前に向けて呼ぶ。プレハブに EnemyHealth が無ければ呼ばずに null。</summary>
        public static SummonedAlly Spawn(Vector3 position, Quaternion facing, Settings settings)
        {
            if (settings.Prefab == null || settings.Prefab.GetComponent<EnemyHealth>() == null) return null;

            GameObject go = Instantiate(settings.Prefab, position, facing);
            go.name = $"{settings.Prefab.name}_Ally";
            var ally = go.AddComponent<SummonedAlly>();
            ally.Setup(settings);

            float scale = settings.SpawnEffectScale * Mathf.Max(1f, ally.bodyRadius / SpawnEffectBodyRadius);
            OneShotEffect.SpawnFading(settings.SpawnEffect, position, facing, scale, SpawnEffectHold, SpawnEffectFade);
            return ally;
        }

        private void Setup(Settings value)
        {
            settings = value;
            baseScale = transform.localScale;
            health = GetComponent<EnemyHealth>();

            health.MarkAlly();
            if (!Mathf.Approximately(settings.HpScale, 1f))
                health.SetMaxHp(Mathf.Max(1, Mathf.RoundToInt(health.MaxHp * Mathf.Max(0f, settings.HpScale))));
            if (settings.Dps > 0f)
            {
                foreach (EnemyBrain brain in GetComponents<EnemyBrain>()) brain.SetDamageForDps(settings.Dps, settings.Duration);
            }

            decoy = gameObject.AddComponent<DecoyTarget>();
            decoy.LinkBody(health);

            // 倒れた一撃の Damaged は Died より先に飛ぶ。倒れたあとの薄れる素材の差し替えより先に霊気を外す。
            health.Damaged += OnDamaged;
            health.Died += OnDied;

            var body = GetComponent<Collider>();
            if (body != null) bodyRadius = Mathf.Max(body.bounds.extents.x, body.bounds.extents.z);

            ApplyAura();
            ring = RangeRing.Create("SummonRing", settings.RingMaterial, RingColor);
            UpdateRing();

            spawner = GetComponent<SpawnerEnemyBrain>();
            if (spawner != null) spawner.MinionSpawned += OnMinionSpawned;
        }

        public override void Dismiss()
        {
            if (IsVanishing) return;

            vanishElapsed = 0f;
            OneShotEffect.Spawn(settings.DismissEffect, transform.position, transform.rotation,
                settings.DismissEffectScale * Mathf.Max(1f, bodyRadius / SpawnEffectBodyRadius));
            // 消え始めたら的から外し、動きも止める（消えかけのモブを敵が狙ったり、モブが攻撃したりしないように）。
            if (decoy != null) decoy.enabled = false;
            foreach (EnemyBrain brain in GetComponents<EnemyBrain>()) brain.enabled = false;
            RemoveRing();
            DismissMinions();
            RaiseVanished();
        }

        private void Update()
        {
            if (died) return;

            float dt = Time.deltaTime;
            if (vanishElapsed >= 0f)
            {
                vanishElapsed += dt;
                transform.localScale = baseScale * Mathf.Clamp01(1f - vanishElapsed / VanishTime);
                if (vanishElapsed >= VanishTime) Destroy(gameObject);
                return;
            }

            elapsed += dt;
            if (elapsed >= settings.Duration) Dismiss();
        }

        private void LateUpdate()
        {
            if (ring != null) UpdateRing();
        }

        private void OnDestroy()
        {
            // 自爆（Bomber が自分を消す）や階の移動で消えたとき。
            if (health != null)
            {
                health.Damaged -= OnDamaged;
                health.Died -= OnDied;
            }
            if (spawner != null) spawner.MinionSpawned -= OnMinionSpawned;
            RemoveRing();
            DismissMinions();
            RaiseVanished();
        }

        private void OnDamaged(EnemyHealth _, DamageInfo __, int ___)
        {
            if (health.IsDead) RemoveAura();
        }

        /// <summary>倒れた。あとは普段の敵と同じに倒れて消える（EnemyDeath）。呼んだ手下はボスの頭が倒す。</summary>
        private void OnDied(EnemyHealth _)
        {
            died = true;
            RemoveAura();
            RemoveRing();
            RaiseVanished();
        }

        /// <summary>呼んだボスが手下を呼んだ。手下も残りの時間で味方にする（強さは元の敵のまま。出る見た目はボスの頭が出している）。</summary>
        private void OnMinionSpawned(EnemyHealth minion)
        {
            if (minion == null || IsVanishing) return;

            var child = minion.gameObject.AddComponent<SummonedAlly>();
            Settings childSettings = settings;
            childSettings.Duration = Mathf.Max(0f, settings.Duration - elapsed);
            childSettings.HpScale = 1f;
            childSettings.Dps = 0f;
            child.Setup(childSettings);
            minions.Add(child);
        }

        private void DismissMinions()
        {
            foreach (SummonedAlly minion in minions)
            {
                if (minion != null) minion.Dismiss();
            }
            minions.Clear();
        }

        private void UpdateRing() => ring.Set(transform.position, bodyRadius + RingPadding);

        private void RemoveRing()
        {
            if (ring != null) Destroy(ring.gameObject);
            ring = null;
        }

        /// <summary>体の Renderer（粒・線は除く）の素材の最後に霊気を 1 枚足す。</summary>
        private void ApplyAura()
        {
            Material aura = AuraMaterial();
            if (aura == null) return;

            foreach (Renderer r in GetComponentsInChildren<Renderer>())
            {
                if (r is ParticleSystemRenderer || r is LineRenderer || r is TrailRenderer) continue;
                Material[] original = r.sharedMaterials;
                var withAura = new Material[original.Length + 1];
                original.CopyTo(withAura, 0);
                withAura[original.Length] = aura;
                r.sharedMaterials = withAura;
                auraRenderers.Add((r, original));
            }
        }

        private void RemoveAura()
        {
            foreach ((Renderer r, Material[] materials) in auraRenderers)
            {
                if (r != null) r.sharedMaterials = materials;
            }
            auraRenderers.Clear();
        }

        private static Material AuraMaterial()
        {
            if (auraMaterial != null) return auraMaterial;
            auraMaterial = Resources.Load<Material>(AuraMaterialPath);
            if (auraMaterial == null)
            {
                Shader shader = Shader.Find(AuraShaderName);
                if (shader != null) auraMaterial = new Material(shader) { name = "SummonAura (runtime)" };
            }
            return auraMaterial;
        }
    }
}

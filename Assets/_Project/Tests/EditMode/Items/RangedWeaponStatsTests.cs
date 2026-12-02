using NUnit.Framework;
using TpsDungeon.Player;

namespace TpsDungeon.Items.Tests
{
    /// <summary>遠距離武器（弓・持続弓・炎の杖・治癒持続・召喚・ダメージ軽減・治癒）の数値（DPS からの 1 発の逆算、雨と炎と治癒の刻み、置物の居る時間、加護、エンチャント）を確かめる。</summary>
    public sealed class RangedWeaponStatsTests
    {
        private static RangedWeaponStats Bow(float strength, EnchantmentTotals enchantments = null, float characterAttack = 0f)
        {
            return RangedWeaponStats.Compute(new RangedWeaponInputs
            {
                Strength = strength,
                CharacterAttack = characterAttack,
                CharacterAttackWeight = 1f,
                FireInterval = 0.8f,
                Enchantments = enchantments,
                BaseCritChance = 0.05f,
                BaseCritMultiplier = 1.5f,
            });
        }

        // 持続弓の仮の値: 撃つ間隔 1.2 秒、雨は 3 秒を 0.5 秒ごと（6 刻み）。
        private static RangedWeaponStats Rain(float strength, EnchantmentTotals enchantments = null)
        {
            return RangedWeaponStats.Compute(new RangedWeaponInputs
            {
                Strength = strength,
                CharacterAttackWeight = 1f,
                FireInterval = 1.2f,
                RainDuration = 3f,
                RainTickInterval = 0.5f,
                Enchantments = enchantments,
                BaseCritChance = 0.05f,
                BaseCritMultiplier = 1.5f,
            });
        }

        // 火炎放射器の仮の値: 吐ける時間 2.4 秒を 0.2 秒ごと（12 刻み）、止まってから 1.0 秒待つ。
        private static RangedWeaponStats Flame(float strength, EnchantmentTotals enchantments = null)
        {
            return RangedWeaponStats.Compute(new RangedWeaponInputs
            {
                Strength = strength,
                CharacterAttackWeight = 1f,
                FireInterval = 1.0f,
                FlameDuration = 2.4f,
                FlameTickInterval = 0.2f,
                Enchantments = enchantments,
                BaseCritChance = 0f,
                BaseCritMultiplier = 1.5f,
            });
        }

        // 治癒持続の仮の値: 撃つ間隔 4 秒、場は 5 秒を 0.5 秒ごと（10 刻み）。既定は基礎攻撃力を足さない（係数 0）。
        private static RangedWeaponStats Heal(float strength, EnchantmentTotals enchantments = null, float characterAttackWeight = 0f)
        {
            return RangedWeaponStats.Compute(new RangedWeaponInputs
            {
                Strength = strength,
                CharacterAttack = 50f,
                CharacterAttackWeight = characterAttackWeight,
                FireInterval = 4f,
                HealDuration = 5f,
                HealTickInterval = 0.5f,
                Enchantments = enchantments,
            });
        }

        // 召喚の仮の値: 呼び直しの待ち 8 秒、置物は 12 秒居る。
        private static RangedWeaponStats Summon(EnchantmentTotals enchantments = null)
        {
            return RangedWeaponStats.Compute(new RangedWeaponInputs
            {
                Strength = 40f,
                FireInterval = 8f,
                SummonDuration = 12f,
                Enchantments = enchantments,
            });
        }

        // ダメージ軽減の仮の値: 撃つ間隔 6 秒、加護は 12 秒、3 人に掛ける。既定は被ダメージ軽減（強さ 1 で −1%、8 割まで）。
        private static RangedWeaponStats Blessing(float strength, EnchantmentTotals enchantments = null,
            BlessingKind kind = BlessingKind.DamageReduction, float perStrength = 0.01f, float cap = 0.8f)
        {
            return RangedWeaponStats.Compute(new RangedWeaponInputs
            {
                Strength = strength,
                CharacterAttack = 50f,
                FireInterval = 6f,
                BlessingDuration = 12f,
                BlessingKind = kind,
                BlessingPerStrength = perStrength,
                BlessingCap = cap,
                SupportTargetCount = 3,
                Enchantments = enchantments,
            });
        }

        // 治癒の仮の値: 撃つ間隔 3 秒。強さは毎秒の回復量。既定は基礎攻撃力を足さない（係数 0）。
        private static RangedWeaponStats InstantHeal(float strength, EnchantmentTotals enchantments = null, float characterAttackWeight = 0f)
        {
            return RangedWeaponStats.Compute(new RangedWeaponInputs
            {
                Strength = strength,
                CharacterAttack = 50f,
                CharacterAttackWeight = characterAttackWeight,
                FireInterval = 3f,
                InstantHeal = true,
                SupportTargetCount = 3,
                Enchantments = enchantments,
            });
        }

        // 電撃の値: 撃つ間隔 2 秒、最初の 1 体 ＋ 飛び移り 3 回で 4 体、数 1 つで 2 体増える。
        private static RangedWeaponStats Chain(float strength, EnchantmentTotals enchantments = null)
        {
            return RangedWeaponStats.Compute(new RangedWeaponInputs
            {
                Strength = strength,
                CharacterAttackWeight = 1f,
                FireInterval = 2f,
                ChainHits = 4,
                ChainHitsPerCount = 2,
                Enchantments = enchantments,
                BaseCritChance = 0f,
                BaseCritMultiplier = 1.5f,
            });
        }

        private static EnchantmentTotals With(EnchantmentKind kind, float amount, int count = 1, float secondary = 0f)
        {
            var totals = new EnchantmentTotals();
            totals.Add(kind, amount, secondary, count);
            return totals;
        }

        [Test]
        public void 強さはDPSで_1発は強さに撃つ間隔を掛けたものになる()
        {
            RangedWeaponStats stats = Bow(100f);

            Assert.AreEqual(0.8f, stats.FireInterval, 1e-5f);
            Assert.AreEqual(80, stats.ShotDamage);
        }

        [Test]
        public void 基礎攻撃力は係数を掛けて強さに足す()
        {
            Assert.AreEqual(Bow(110f).ShotDamage, Bow(100f, characterAttack: 10f).ShotDamage);
        }

        [Test]
        public void 弱い弓でも1発は最低1()
        {
            Assert.AreEqual(1, Bow(0.1f).ShotDamage);
        }

        [Test]
        public void ダメージ増加は1発に掛かる()
        {
            Assert.AreEqual(92, Bow(100f, With(EnchantmentKind.DamageUp, 0.15f)).ShotDamage);
        }

        [Test]
        public void 速射は間隔だけ縮めて1発は変えない()
        {
            RangedWeaponStats stats = Bow(100f, With(EnchantmentKind.RapidFire, 0.1f, 2));

            Assert.AreEqual(1.2f, stats.AttackSpeed, 1e-5f);
            Assert.AreEqual(0.8f / 1.2f, stats.FireInterval, 1e-5f);
            Assert.AreEqual(80, stats.ShotDamage);
        }

        [Test]
        public void 数と多重と貫通は個数の合計を切り捨てて数える()
        {
            var totals = new EnchantmentTotals();
            totals.Add(EnchantmentKind.ProjectileCount, 1f, 0f, 2);
            totals.Add(EnchantmentKind.Multishot, 1f, 0f, 3);
            totals.Add(EnchantmentKind.Pierce, 1f);
            RangedWeaponStats stats = Bow(100f, totals);

            Assert.AreEqual(2, stats.ExtraProjectiles);
            Assert.AreEqual(3, stats.MultishotCount);
            Assert.AreEqual(1, stats.PierceCount);
            Assert.IsFalse(stats.Homing);
        }

        [Test]
        public void ホーミングは1つでも付けば効く()
        {
            Assert.IsTrue(Bow(100f, With(EnchantmentKind.Homing, 1f)).Homing);
        }

        [Test]
        public void 弾速とサイズと持続時間は倍率になる()
        {
            var totals = new EnchantmentTotals();
            totals.Add(EnchantmentKind.ProjectileSpeed, 0.2f);
            totals.Add(EnchantmentKind.Size, 0.15f, 0f, 2);
            totals.Add(EnchantmentKind.Duration, 0.2f);
            RangedWeaponStats stats = Rain(100f, totals);

            Assert.AreEqual(1.2f, stats.ProjectileSpeedScale, 1e-5f);
            Assert.AreEqual(1.3f, stats.SizeScale, 1e-5f);
            Assert.AreEqual(1.2f, stats.DurationScale, 1e-5f);
        }

        [Test]
        public void 爆発は1発に対する割合でサイズで半径が伸びる()
        {
            var totals = new EnchantmentTotals();
            totals.Add(EnchantmentKind.Explosion, 0.4f, 2.5f);
            totals.Add(EnchantmentKind.Size, 0.2f);
            RangedWeaponStats stats = Bow(100f, totals);

            Assert.AreEqual(32, stats.ExplosionDamage(stats.ShotDamage));
            Assert.AreEqual(3f, stats.ExplosionRadius, 1e-5f);
        }

        [Test]
        public void 弓は雨を降らせない()
        {
            RangedWeaponStats stats = Bow(100f);

            Assert.AreEqual(0, stats.RainTickCount);
            Assert.AreEqual(0, stats.RainTickDamage);
        }

        [Test]
        public void 雨にずっと居た1体が受ける合計が1発になる()
        {
            RangedWeaponStats stats = Rain(100f);

            // 1 発 = 100 × 1.2 = 120 を 6 刻みに割る。
            Assert.AreEqual(120, stats.ShotDamage);
            Assert.AreEqual(6, stats.RainTickCount);
            Assert.AreEqual(20, stats.RainTickDamage);
            Assert.AreEqual(100f, stats.AverageDps / (1f + stats.CritChance * (stats.CritMultiplier - 1f)), 1e-3f);
        }

        [Test]
        public void 持続時間は1刻みの量を変えずに刻みを増やす()
        {
            RangedWeaponStats stats = Rain(100f, With(EnchantmentKind.Duration, 0.2f, 2));

            // 3 秒 × 1.4 = 4.2 秒 → 0.5 秒ごとに 8 刻み（四捨五入）。
            Assert.AreEqual(8, stats.RainTickCount);
            Assert.AreEqual(20, stats.RainTickDamage);
        }

        [Test]
        public void 雨の刻みも最低1()
        {
            Assert.AreEqual(1, Rain(0.5f).RainTickDamage);
        }

        [Test]
        public void 炎は吐ける時間と待ちの1周を補正前の刻みで割って毎刻み与える()
        {
            RangedWeaponStats stats = Flame(100f);

            // 100 × (2.4 + 1.0) / 12 = 28.3 → 28
            Assert.AreEqual(12, stats.FlameTickCount);
            Assert.AreEqual(28, stats.FlameTickDamage);
            Assert.AreEqual(2.4f, stats.FlameDuration, 1e-5f);
            Assert.AreEqual(0.2f, stats.FlameTickInterval, 1e-5f);
            Assert.AreEqual(1.0f, stats.FireInterval, 1e-5f);
        }

        [Test]
        public void 炎の平均DPSは1周の平均でおよそ強さになる()
        {
            Assert.AreEqual(100f, Flame(100f).AverageDps, 5f);
        }

        [Test]
        public void 持続時間は炎の1刻みを変えずに刻みを増やす()
        {
            RangedWeaponStats stats = Flame(100f, With(EnchantmentKind.Duration, 0.2f));

            Assert.AreEqual(2.88f, stats.FlameDuration, 1e-5f);
            Assert.AreEqual(14, stats.FlameTickCount);
            Assert.AreEqual(Flame(100f).FlameTickDamage, stats.FlameTickDamage);
        }

        [Test]
        public void 速射は炎の刻みと待ちを縮めて1刻みは変えない()
        {
            RangedWeaponStats stats = Flame(100f, With(EnchantmentKind.RapidFire, 0.25f));

            Assert.AreEqual(0.16f, stats.FlameTickInterval, 1e-5f);
            Assert.AreEqual(0.8f, stats.FireInterval, 1e-5f);
            Assert.AreEqual(15, stats.FlameTickCount);
            Assert.AreEqual(Flame(100f).FlameTickDamage, stats.FlameTickDamage);
        }

        [Test]
        public void 炎を吐かない武器種では炎の刻みは0()
        {
            RangedWeaponStats stats = Bow(100f);

            Assert.AreEqual(0, stats.FlameTickCount);
            Assert.AreEqual(0, stats.FlameTickDamage);
            Assert.AreEqual(0f, stats.FlameDuration);
        }

        [Test]
        public void 治癒の場はずっと居れば強さに撃つ間隔を掛けた分を刻みで回復する()
        {
            RangedWeaponStats stats = Heal(30f);

            Assert.AreEqual(10, stats.HealTickCount);
            Assert.AreEqual(12, stats.HealTickAmount);
            Assert.AreEqual(120, stats.HealPerField);
            Assert.AreEqual(0f, stats.AverageDps, "敵を傷つけないので DPS は 0");
        }

        [Test]
        public void 回復量増加は1刻みを増やし_ダメージ増加は効かない()
        {
            Assert.AreEqual(15, Heal(30f, With(EnchantmentKind.HealUp, 0.25f)).HealTickAmount);
            Assert.AreEqual(12, Heal(30f, With(EnchantmentKind.DamageUp, 0.5f)).HealTickAmount);
        }

        [Test]
        public void 治癒持続は係数があれば基礎攻撃力を強さに足す()
        {
            // (30 ＋ 50 × 1) × 4 秒 ÷ 10 刻み ＝ 32
            Assert.AreEqual(32, Heal(30f, characterAttackWeight: 1f).HealTickAmount);
            Assert.AreEqual(320, Heal(30f, characterAttackWeight: 1f).HealPerField);
        }

        [Test]
        public void 持続時間は治癒の場の刻みを増やして1刻みは変えない()
        {
            RangedWeaponStats stats = Heal(30f, With(EnchantmentKind.Duration, 0.2f));

            Assert.AreEqual(12, stats.HealTickCount);
            Assert.AreEqual(12, stats.HealTickAmount);
        }

        [Test]
        public void 速射は撃つ間隔だけ縮めて治癒の1刻みは変えない()
        {
            RangedWeaponStats stats = Heal(30f, With(EnchantmentKind.RapidFire, 0.25f));

            Assert.AreEqual(3.2f, stats.FireInterval, 1e-5f);
            Assert.AreEqual(12, stats.HealTickAmount);
        }

        [Test]
        public void 治癒の場を張らない武器種では治癒の刻みは0()
        {
            Assert.AreEqual(0, Bow(100f).HealTickCount);
            Assert.AreEqual(0, Bow(100f).HealTickAmount);
        }

        [Test]
        public void 召喚は持続時間で長く居て_数で体数が増える()
        {
            Assert.AreEqual(12f, Summon().SummonDuration, 1e-5f);
            Assert.AreEqual(1, Summon().SummonCount);
            Assert.AreEqual(15f, Summon(With(EnchantmentKind.Duration, 0.25f)).SummonDuration, 1e-5f);
            Assert.AreEqual(3, Summon(With(EnchantmentKind.ProjectileCount, 1f, 2)).SummonCount);
            Assert.AreEqual(0f, Summon().AverageDps);
        }

        [Test]
        public void 召喚のDPSは強さと基礎攻撃力から出し_武器の数で1体ずつに割る()
        {
            RangedWeaponStats stats = RangedWeaponStats.Compute(new RangedWeaponInputs
            {
                Strength = 78f,
                CharacterAttack = 12f,
                CharacterAttackWeight = 1f,
                FireInterval = 10f,
                SummonDuration = 30f,
                SummonBaseCount = 3,
                Enchantments = With(EnchantmentKind.ProjectileCount, 1f, 1),
            });
            Assert.AreEqual(90f, stats.SummonDps, 1e-4f);
            Assert.AreEqual(30f, stats.SummonDpsPerUnit, 1e-4f, "数のエンチャントで増えた分では割らない");
            Assert.AreEqual(4, stats.SummonCount);
            Assert.AreEqual(0f, Bow(100f).SummonDps);
        }

        [Test]
        public void 召喚しない武器種では居る時間は0()
        {
            Assert.AreEqual(0f, Bow(100f).SummonDuration);
            Assert.IsFalse(Bow(100f).IsSupport);
        }
    
        [Test]
        public void 加護は強さに種類の係数を掛けた効き目で_持続時間で長く続く()
        {
            RangedWeaponStats stats = Blessing(20f);
            Assert.AreEqual(BlessingKind.DamageReduction, stats.BlessingKind);
            Assert.AreEqual(0.2f, stats.BlessingAmount, 1e-5f);
            RangedWeaponStats crit = Blessing(100f, kind: BlessingKind.CritMultiplier, perStrength: 0.01f, cap: float.MaxValue);
            Assert.AreEqual(BlessingKind.CritMultiplier, crit.BlessingKind);
            Assert.AreEqual(1f, crit.BlessingAmount, 1e-5f);
            Assert.AreEqual(12f, stats.BlessingDuration, 1e-5f);
            Assert.AreEqual(15f, Blessing(20f, With(EnchantmentKind.Duration, 0.25f)).BlessingDuration, 1e-5f);
            Assert.IsTrue(stats.IsSupport);
            Assert.AreEqual(0f, stats.AverageDps);
        }

        [Test]
        public void 加護の値は上限で止まる()
        {
            Assert.AreEqual(0.8f, Blessing(100f).BlessingAmount, 1e-5f);
            Assert.AreEqual(1f, Blessing(150f, kind: BlessingKind.AilmentResistance, perStrength: 0.01f, cap: 1f).BlessingAmount, 1e-5f);
        }

        [Test]
        public void ダメージ軽減と治癒は武器種の人数と数の人数に掛け_多重と速射が効く()
        {
            Assert.AreEqual(3, Blessing(20f).TargetCount);
            Assert.AreEqual(5, Blessing(20f, With(EnchantmentKind.ProjectileCount, 1f, 2)).TargetCount);
            Assert.AreEqual(3, InstantHeal(25f).TargetCount);
            Assert.AreEqual(2, InstantHeal(25f, With(EnchantmentKind.Multishot, 1f, 2)).MultishotCount);
            Assert.AreEqual(3f / 1.5f, InstantHeal(25f, With(EnchantmentKind.RapidFire, 0.5f)).FireInterval, 1e-5f);
        }

        [Test]
        public void 治癒は強さを毎秒の回復量と読み_撃つ間隔と回復量増加を掛けて1人への回復量にする()
        {
            Assert.AreEqual(75, InstantHeal(25f).HealAmount, "25 × 3 秒");
            Assert.AreEqual(90, InstantHeal(25f, With(EnchantmentKind.HealUp, 0.2f)).HealAmount);
            Assert.AreEqual(75, InstantHeal(25f, With(EnchantmentKind.DamageUp, 0.5f)).HealAmount, "ダメージ増加は効かない");
            Assert.AreEqual(75, InstantHeal(25f, With(EnchantmentKind.RapidFire, 0.5f)).HealAmount, "速射は間隔を縮めるだけで 1 回の量は変えない");
            Assert.AreEqual(225, InstantHeal(25f, characterAttackWeight: 1f).HealAmount, "(25 ＋ 50 × 1) × 3 秒");
            Assert.IsTrue(InstantHeal(25f).IsSupport);
            Assert.AreEqual(0f, InstantHeal(25f).AverageDps);
        }

        [Test]
        public void 実効DPSは平均DPSに数と多重と爆発を掛ける()
        {
            Assert.AreEqual(Bow(100f).AverageDps, Bow(100f).EffectiveDps, 1e-3f);

            var totals = new EnchantmentTotals();
            totals.Add(EnchantmentKind.ProjectileCount, 1f, 0f, 2);
            totals.Add(EnchantmentKind.Multishot, 1f, 0f, 1);
            totals.Add(EnchantmentKind.Explosion, 0.4f, 2.5f, 1);
            RangedWeaponStats stats = Bow(100f, totals);
            Assert.AreEqual(stats.AverageDps * 3f * 2f * 1.4f, stats.EffectiveDps, 1e-2f);

            Assert.AreEqual(0f, InstantHeal(25f).EffectiveDps, "敵を傷つけない武器種は 0");
        }

        [Test]
        public void 回復の毎秒の量は治癒は人数と多重_治癒持続は場の合計と数と多重を撃つ間隔で割る()
        {
            // 1 人 75（25 × 3 秒）× 3 人 × (1 ＋ 多重) ÷ 3 秒
            Assert.AreEqual(75f * 3f / 3f, InstantHeal(25f).HealPerSecond, 1e-3f);
            Assert.AreEqual(75f * 3f * 2f / 3f, InstantHeal(25f, With(EnchantmentKind.Multishot, 1f)).HealPerSecond, 1e-3f);

            RangedWeaponStats field = Heal(30f);
            Assert.AreEqual(field.HealPerField / 4f, field.HealPerSecond, 1e-3f);
            RangedWeaponStats more = Heal(30f, With(EnchantmentKind.ProjectileCount, 1f, 1));
            Assert.AreEqual(more.HealPerField * 2f / 4f, more.HealPerSecond, 1e-3f);

            Assert.AreEqual(0f, Bow(100f).HealPerSecond);
            Assert.AreEqual(0f, Summon().HealPerSecond);
        }

        [Test]
        public void 加護を張らない武器種では加護も治癒も0()
        {
            Assert.AreEqual(0f, Bow(100f).BlessingDuration);
            Assert.AreEqual(0f, Bow(100f).BlessingAmount);
            Assert.AreEqual(0, Bow(100f).HealAmount);
            Assert.AreEqual(0, Heal(30f).HealAmount, "治癒持続は刻みで回復するので、すぐの回復量は 0");
        }

        [Test]
        public void 雷は1発を当たる敵の数で割って1体ずつに与える()
        {
            RangedWeaponStats stats = Chain(100f);

            Assert.AreEqual(50, stats.ShotDamage, "100 × 2 秒 ÷ 4 体");
            Assert.AreEqual(4, stats.ChainHitCount);
            Assert.AreEqual(100f, stats.AverageDps, 1e-3f, "4 体に全部当たれば合計の DPS は強さ");
            Assert.AreEqual(100f, stats.EffectiveDps, 1e-3f);
        }

        [Test]
        public void 雷の数は1体ぶんを変えずに当たる敵を増やす()
        {
            RangedWeaponStats stats = Chain(100f, With(EnchantmentKind.ProjectileCount, 1f));

            Assert.AreEqual(50, stats.ShotDamage, "割る数は補正前の 4 体のまま");
            Assert.AreEqual(6, stats.ChainHitCount);
            Assert.AreEqual(150f, stats.EffectiveDps, 1e-3f, "6 体 ÷ 4 体ぶん増える");
        }

        [Test]
        public void 雷でない武器は割らない()
        {
            Assert.AreEqual(0, Bow(100f).ChainHitCount);
            Assert.AreEqual(80, Bow(100f).ShotDamage, "100 × 0.8 秒");
        }
    }
}

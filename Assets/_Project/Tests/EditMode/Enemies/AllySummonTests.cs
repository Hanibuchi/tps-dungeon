using NUnit.Framework;
using UnityEngine;

namespace TpsDungeon.Enemies.Tests
{
    /// <summary>召喚した味方のモブ（EnemyHealth.MarkAlly）と、体に結んだ置物（DecoyTarget.LinkBody）。</summary>
    public sealed class AllySummonTests
    {
        private GameObject ally;
        private GameObject foe;
        private EnemyHealth allyHealth;
        private EnemyHealth foeHealth;

        [SetUp]
        public void SetUp()
        {
            ally = new GameObject("Ally", typeof(CapsuleCollider));
            allyHealth = ally.AddComponent<EnemyHealth>();
            foe = new GameObject("Foe", typeof(CapsuleCollider));
            foeHealth = foe.AddComponent<EnemyHealth>();
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(ally);
            Object.DestroyImmediate(foe);
        }

        [Test]
        public void MarkAlly_味方にして経験値も落とさず_プレイヤー側の当たりから外す()
        {
            allyHealth.MarkAlly();

            Assert.IsTrue(allyHealth.IsAlly);
            Assert.IsTrue(allyHealth.IsSummoned, "経験値・武器を落とさない");
            Assert.IsFalse(allyHealth.IsHostileTarget);
            Assert.IsTrue(foeHealth.IsHostileTarget);

            Assert.IsNull(EnemyHealth.NonAllyFrom(ally.GetComponent<Collider>()));
            Assert.AreSame(foeHealth, EnemyHealth.NonAllyFrom(foe.GetComponent<Collider>()));

            int allyLayer = LayerMask.NameToLayer("Ally");
            if (allyLayer >= 0) Assert.AreEqual(allyLayer, ally.layer, "体は味方のレイヤーへ");
        }

        [Test]
        public void 体に結んだ置物は_体力もダメージも体のものを使う()
        {
            allyHealth.SetMaxHp(40);
            var decoy = ally.AddComponent<DecoyTarget>();
            decoy.LinkBody(allyHealth);
            int broken = 0;
            decoy.Broken += _ => broken++;

            Assert.AreEqual(40, decoy.MaxHp);
            Assert.AreEqual(15, decoy.TakeDamage(15));
            Assert.AreEqual(25, allyHealth.CurrentHp);
            Assert.AreEqual(25, decoy.CurrentHp);
            Assert.IsFalse(decoy.IsBroken);

            decoy.TakeDamage(100);
            Assert.IsTrue(allyHealth.IsDead);
            Assert.IsTrue(decoy.IsBroken);
            Assert.AreEqual(1, broken, "体が倒れたら 1 回だけ知らせる");
        }

        [Test]
        public void 味方のモブが狙う敵は_敵ごとに見分け_味方は味方の攻撃の相手にならない()
        {
            var target = new EnemyTarget(foeHealth);
            Assert.AreSame(foe.transform, target.Transform);
            Assert.IsTrue(target.SameAs(new EnemyTarget(foeHealth)));
            Assert.IsFalse(target.SameAs(new EnemyTarget(allyHealth)));

            allyHealth.MarkAlly();
            Assert.IsFalse(EnemyTarget.TryFrom(ally.GetComponent<Collider>(), true, out _));
        }
    }
}

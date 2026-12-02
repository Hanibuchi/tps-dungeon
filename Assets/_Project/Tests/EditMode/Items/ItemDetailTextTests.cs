using System.Reflection;
using NUnit.Framework;
using TpsDungeon.Player;
using UnityEngine;

namespace TpsDungeon.Items.Tests
{
    /// <summary>武器の情報欄の本文の書式。</summary>
    public sealed class ItemDetailTextTests
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

        [Test]
        public void 武器はランクと攻撃力と説明を出し_武器種やDPSは出さない()
        {
            var weapon = ScriptableObject.CreateInstance<WeaponDefinition>();
            var type = ScriptableObject.CreateInstance<WeaponTypeDefinition>();
            try
            {
                typeof(WeaponDefinition).GetField("rank", Private).SetValue(weapon, WeaponRank.C);
                typeof(WeaponDefinition).GetField("strength", Private).SetValue(weapon, 21f);
                typeof(WeaponDefinition).GetField("weaponType", Private).SetValue(weapon, type);
                typeof(ItemDefinition).GetField("description", Private).SetValue(weapon, "ありふれた剣。");
                typeof(WeaponTypeDefinition).GetField("displayName", Private).SetValue(type, "片手近距離");

                string text = new ItemInstance(weapon).DetailText();
                string[] lines = text.Split('\n');

                StringAssert.StartsWith("ランク ", lines[0]);
                StringAssert.Contains("C", lines[0]);
                Assert.AreEqual("攻撃力 21", lines[1]);
                Assert.AreEqual("", lines[2], "説明の前は 1 行空ける");
                Assert.AreEqual("ありふれた剣。", lines[3]);
                StringAssert.DoesNotContain("片手近距離", text);
                StringAssert.DoesNotContain("DPS", text);
            }
            finally
            {
                Object.DestroyImmediate(weapon);
                Object.DestroyImmediate(type);
            }
        }

        [Test]
        public void 攻撃力は1発のダメージで_近接は1段目_遠距離は撃つ間隔から出す()
        {
            var sword = ScriptableObject.CreateInstance<WeaponDefinition>();
            var bow = ScriptableObject.CreateInstance<WeaponDefinition>();
            var slowBow = ScriptableObject.CreateInstance<WeaponDefinition>();
            var swordType = ScriptableObject.CreateInstance<WeaponTypeDefinition>();
            var bowType = ScriptableObject.CreateInstance<WeaponTypeDefinition>();
            var slowBowType = ScriptableObject.CreateInstance<WeaponTypeDefinition>();
            try
            {
                // 段 1.4 秒 ＋ コンボの待ち（既定 0.3 秒）で 1 周 1.7 秒、比重 1:1:2。強さ（DPS）20 なら 1 周 34 で、1 段目は 34 × 1/4 = 8.5 → 9。
                typeof(WeaponTypeDefinition).GetField("comboSteps", Private).SetValue(swordType, new[]
                {
                    new MeleeComboStep { damageWeight = 1f, duration = 0.4f },
                    new MeleeComboStep { damageWeight = 1f, duration = 0.4f },
                    new MeleeComboStep { damageWeight = 2f, duration = 0.6f },
                });
                typeof(WeaponTypeDefinition).GetField("rangedKind", Private).SetValue(bowType, RangedAttackKind.Bow);
                typeof(WeaponTypeDefinition).GetField("fireInterval", Private).SetValue(bowType, 0.8f);
                typeof(WeaponTypeDefinition).GetField("rangedKind", Private).SetValue(slowBowType, RangedAttackKind.Bow);
                typeof(WeaponTypeDefinition).GetField("fireInterval", Private).SetValue(slowBowType, 1.5f);

                foreach (WeaponDefinition weapon in new[] { sword, bow, slowBow })
                {
                    typeof(WeaponDefinition).GetField("strength", Private).SetValue(weapon, 20f);
                }
                typeof(WeaponDefinition).GetField("weaponType", Private).SetValue(sword, swordType);
                typeof(WeaponDefinition).GetField("weaponType", Private).SetValue(bow, bowType);
                typeof(WeaponDefinition).GetField("weaponType", Private).SetValue(slowBow, slowBowType);

                Assert.AreEqual("攻撃力 9", new ItemInstance(sword).DetailText().Split('\n')[1]);
                Assert.AreEqual("攻撃力 16", new ItemInstance(bow).DetailText().Split('\n')[1], "20 × 武器種の撃つ間隔 0.8");
                Assert.AreEqual("攻撃力 30", new ItemInstance(slowBow).DetailText().Split('\n')[1], "20 × 撃つ間隔 1.5");
            }
            finally
            {
                Object.DestroyImmediate(sword);
                Object.DestroyImmediate(bow);
                Object.DestroyImmediate(slowBow);
                Object.DestroyImmediate(swordType);
                Object.DestroyImmediate(bowType);
                Object.DestroyImmediate(slowBowType);
            }
        }

        [Test]
        public void 武器でなければ説明だけ()
        {
            var item = ScriptableObject.CreateInstance<ItemDefinition>();
            try
            {
                typeof(ItemDefinition).GetField("description", Private).SetValue(item, "赤く澄んだ薬。");
                Assert.AreEqual("赤く澄んだ薬。", new ItemInstance(item).DetailText());
            }
            finally
            {
                Object.DestroyImmediate(item);
            }
        }

        [Test]
        public void 盾は攻撃力の代わりに防御力と効き方を出し_お守りは強さを出さない()
        {
            var shield = ScriptableObject.CreateInstance<WeaponDefinition>();
            var charm = ScriptableObject.CreateInstance<WeaponDefinition>();
            var shieldType = ScriptableObject.CreateInstance<WeaponTypeDefinition>();
            var charmType = ScriptableObject.CreateInstance<WeaponTypeDefinition>();
            try
            {
                typeof(WeaponTypeDefinition).GetField("passiveGear", Private).SetValue(shieldType, PassiveGear.Shield);
                typeof(WeaponTypeDefinition).GetField("passiveGear", Private).SetValue(charmType, PassiveGear.Charm);
                typeof(WeaponDefinition).GetField("strength", Private).SetValue(shield, 18f);
                typeof(WeaponDefinition).GetField("weaponType", Private).SetValue(shield, shieldType);
                typeof(WeaponDefinition).GetField("strength", Private).SetValue(charm, 14f);
                typeof(WeaponDefinition).GetField("weaponType", Private).SetValue(charm, charmType);

                string shieldText = new ItemInstance(shield).DetailText();
                Assert.AreEqual("防御力 18", shieldText.Split('\n')[1]);
                StringAssert.DoesNotContain("攻撃力", shieldText);
                StringAssert.Contains("片手武器を持っている間だけ効く", shieldText);

                string charmText = new ItemInstance(charm).DetailText();
                StringAssert.DoesNotContain("攻撃力", charmText);
                StringAssert.DoesNotContain("14", charmText);
                StringAssert.Contains("ホットバーに入れておくだけで効く", charmText);
            }
            finally
            {
                Object.DestroyImmediate(shield);
                Object.DestroyImmediate(charm);
                Object.DestroyImmediate(shieldType);
                Object.DestroyImmediate(charmType);
            }
        }

        [Test]
        public void 治癒持続は回復量を_召喚はおとりの体力を出して効き方を添える()
        {
            var heal = ScriptableObject.CreateInstance<WeaponDefinition>();
            var summon = ScriptableObject.CreateInstance<WeaponDefinition>();
            var healType = ScriptableObject.CreateInstance<WeaponTypeDefinition>();
            var summonType = ScriptableObject.CreateInstance<WeaponTypeDefinition>();
            GameObject mob = null;
            try
            {
                typeof(WeaponTypeDefinition).GetField("rangedKind", Private).SetValue(healType, RangedAttackKind.HealField);
                typeof(WeaponTypeDefinition).GetField("rangedKind", Private).SetValue(summonType, RangedAttackKind.Summon);
                typeof(WeaponTypeDefinition).GetField("summonHealthPerStrength", Private).SetValue(summonType, 10f);
                typeof(WeaponDefinition).GetField("strength", Private).SetValue(heal, 30f);
                typeof(WeaponDefinition).GetField("weaponType", Private).SetValue(heal, healType);
                typeof(WeaponDefinition).GetField("strength", Private).SetValue(summon, 22f);
                typeof(WeaponDefinition).GetField("weaponType", Private).SetValue(summon, summonType);

                string healText = new ItemInstance(heal).DetailText();
                Assert.AreEqual("回復量 30/秒", healText.Split('\n')[1]);
                StringAssert.DoesNotContain("攻撃力", healText);
                StringAssert.Contains("治癒の場を張る", healText);

                string summonText = new ItemInstance(summon).DetailText();
                Assert.AreEqual("おとりの体力 220", summonText.Split('\n')[1]);
                StringAssert.DoesNotContain("攻撃力", summonText);
                StringAssert.Contains("呼び直すと前の分は消える", summonText);

                // 味方のモブを呼ぶ武器は、おとりの体力の代わりに DPS（強さ）と呼ぶ数を出す。
                mob = new GameObject("Mob");
                typeof(WeaponDefinition).GetField("summonEnemy", Private).SetValue(summon, mob);
                typeof(WeaponDefinition).GetField("summonCount", Private).SetValue(summon, 3);
                string allyText = new ItemInstance(summon).DetailText();
                Assert.AreEqual("DPS 22", allyText.Split('\n')[1]);
                Assert.AreEqual("呼ぶ数 3 体", allyText.Split('\n')[2]);
                StringAssert.Contains("自分で敵を攻撃", allyText);
            }
            finally
            {
                if (mob != null) Object.DestroyImmediate(mob);
                Object.DestroyImmediate(heal);
                Object.DestroyImmediate(summon);
                Object.DestroyImmediate(healType);
                Object.DestroyImmediate(summonType);
            }
        }
    
        [Test]
        public void ダメージ軽減は杖の種類の効き目を_治癒は回復量を出して効き方を添える()
        {
            var guardian = ScriptableObject.CreateInstance<WeaponDefinition>();
            var bloodrush = ScriptableObject.CreateInstance<WeaponDefinition>();
            var seal = ScriptableObject.CreateInstance<WeaponDefinition>();
            var heal = ScriptableObject.CreateInstance<WeaponDefinition>();
            var blessingType = ScriptableObject.CreateInstance<WeaponTypeDefinition>();
            var healType = ScriptableObject.CreateInstance<WeaponTypeDefinition>();
            try
            {
                // 係数と加護の長さは武器種の既定（強さ 1 で被ダメージ −1%・クリティカル倍率 +1%・耐性 1%、12 秒）。
                typeof(WeaponTypeDefinition).GetField("rangedKind", Private).SetValue(blessingType, RangedAttackKind.Buff);
                typeof(WeaponTypeDefinition).GetField("rangedKind", Private).SetValue(healType, RangedAttackKind.Heal);
                void Setup(WeaponDefinition weapon, float strength, WeaponTypeDefinition type, BlessingKind kind)
                {
                    typeof(WeaponDefinition).GetField("strength", Private).SetValue(weapon, strength);
                    typeof(WeaponDefinition).GetField("weaponType", Private).SetValue(weapon, type);
                    typeof(WeaponDefinition).GetField("blessingKind", Private).SetValue(weapon, kind);
                }

                Setup(guardian, 20f, blessingType, BlessingKind.DamageReduction);
                Setup(bloodrush, 100f, blessingType, BlessingKind.CritMultiplier);
                Setup(seal, 80f, blessingType, BlessingKind.AilmentResistance);
                Setup(heal, 25f, healType, BlessingKind.DamageReduction);

                string guardianText = new ItemInstance(guardian).DetailText();
                Assert.AreEqual("被ダメージ −20%（12 秒）", guardianText.Split('\n')[1]);
                StringAssert.DoesNotContain("攻撃力", guardianText);
                StringAssert.Contains("ダメージ軽減の膜", guardianText);
                Assert.AreEqual("クリティカル倍率 +100%（12 秒）", new ItemInstance(bloodrush).DetailText().Split('\n')[1]);
                Assert.AreEqual("状態異常耐性 80%（12 秒）", new ItemInstance(seal).DetailText().Split('\n')[1]);

                string healText = new ItemInstance(heal).DetailText();
                Assert.AreEqual("回復量 25/秒", healText.Split('\n')[1]);
                StringAssert.DoesNotContain("攻撃力", healText);
                StringAssert.Contains("体力の割合が低い人から選んで回復する", healText);
            }
            finally
            {
                Object.DestroyImmediate(guardian);
                Object.DestroyImmediate(bloodrush);
                Object.DestroyImmediate(seal);
                Object.DestroyImmediate(heal);
                Object.DestroyImmediate(blessingType);
                Object.DestroyImmediate(healType);
            }
        }
    }
}

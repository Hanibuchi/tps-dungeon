using System.Collections.Generic;
using NUnit.Framework;

namespace TpsDungeon.Items.Tests
{
    /// <summary>召喚の武器が呼ぶ物の表（Summons.csv）の読み込みを確かめる。</summary>
    public sealed class SummonCsvTests
    {
        [Test]
        public void 見出しの名前で列を引き_空欄は既定にする()
        {
            const string text =
                "# メモ\r\n" +
                "enemy,weapon,memo,count,hp_scale\r\n" +
                "\r\n" +
                ",Weapon_Doll,,,\r\n" +
                "gunpowder_goblin,Weapon_Goblin,ほげ,3,2\r\n";
            var errors = new List<string>();
            List<SummonCsv.Row> rows = SummonCsv.Parse(text, errors);

            Assert.IsEmpty(errors);
            Assert.AreEqual(2, rows.Count);

            Assert.AreEqual("Weapon_Doll", rows[0].Weapon);
            Assert.AreEqual("", rows[0].Enemy, "空なら置物");
            Assert.AreEqual(1, rows[0].Count);
            Assert.AreEqual(1f, rows[0].HpScale);

            Assert.AreEqual("gunpowder_goblin", rows[1].Enemy);
            Assert.AreEqual(3, rows[1].Count);
            Assert.AreEqual(2f, rows[1].HpScale);
            Assert.AreEqual(5, rows[1].Line);
        }

        [Test]
        public void 読めない行は飛ばして行番号付きで積む()
        {
            const string text =
                "weapon,enemy,count,hp_scale\n" +
                "Weapon_A,goblin,0,1\n" +
                "Weapon_B,goblin,1,0\n" +
                ",goblin,1,1\n" +
                "Weapon_D,goblin,2,0.5\n" +
                "Weapon_D,goblin,2,1\n";
            var errors = new List<string>();
            List<SummonCsv.Row> rows = SummonCsv.Parse(text, errors);

            Assert.AreEqual(1, rows.Count);
            Assert.AreEqual("Weapon_D", rows[0].Weapon);
            Assert.AreEqual(0.5f, rows[0].HpScale);
            Assert.AreEqual(4, errors.Count);
            StringAssert.StartsWith("2 行目", errors[0]);
            StringAssert.StartsWith("6 行目", errors[3]);
        }
    }
}

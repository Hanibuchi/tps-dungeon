using System.Collections.Generic;
using NUnit.Framework;

namespace TpsDungeon.Party.Tests
{
    /// <summary>移動のヒントの表（Tips.csv）の読み取りと、出す順番の決め方を確かめる。</summary>
    public sealed class LoadingTipsTests
    {
        [Test]
        public void 表を読み_引き金は区切って持つ()
        {
            const string text =
                "# メモ\n" +
                "id,trigger,title,text\n" +
                "bow,weapon:Bow; weapon:RainBow ,弓,\"離れて撃つ, 近づかれる前に\"\n" +
                "tip,,見出し,一行目\\n二行目\n" +
                "empty,,見出し,\n" +
                "bow,,重複,本文\n";
            var errors = new List<string>();
            List<TipCsv.Row> rows = TipCsv.Parse(text, errors);

            Assert.AreEqual(2, rows.Count);
            Assert.AreEqual(2, errors.Count, "本文が空の行と、id が重なった行");
            CollectionAssert.AreEqual(new[] { "weapon:Bow", "weapon:RainBow" }, rows[0].Triggers);
            Assert.AreEqual("離れて撃つ, 近づかれる前に", rows[0].Text);
            Assert.IsEmpty(rows[1].Triggers);
            Assert.AreEqual("一行目\n二行目", rows[1].Text);
        }

        [Test]
        public void 直前に初めて触れた要素のヒントを先に_新しい順に出し_そのあと一般のヒント()
        {
            var entries = new List<TipTable.Entry>
            {
                Entry("general_a"),
                Entry("bow", "weapon:Bow"),
                Entry("general_b"),
                Entry("gold", "item:gold"),
                Entry("never", "enemy:goblin"),
            };

            List<int> order = TipPicker.Order(entries, new[] { "item:gold", "weapon:Bow" }, null, new System.Random(1));

            Assert.AreEqual(4, order.Count, "触れていない要素のヒントは出さない");
            Assert.AreEqual("gold", entries[order[0]].id);
            Assert.AreEqual("bow", entries[order[1]].id);
            CollectionAssert.AreEquivalent(new[] { "general_a", "general_b" }, new[] { entries[order[2]].id, entries[order[3]].id });
        }

        [Test]
        public void 一般のヒントは前に出したものを後ろへ回す()
        {
            var entries = new List<TipTable.Entry> { Entry("a"), Entry("b"), Entry("c") };
            for (int seed = 0; seed < 20; seed++)
            {
                List<int> order = TipPicker.Order(entries, null, new[] { "a", "b" }, new System.Random(seed));
                Assert.AreEqual("c", entries[order[0]].id);
            }
        }

        private static TipTable.Entry Entry(string id, params string[] triggers) =>
            new TipTable.Entry { id = id, triggers = triggers, title = id, text = id };
    }
}

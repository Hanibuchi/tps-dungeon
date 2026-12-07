using NUnit.Framework;

namespace TpsDungeon.Party.Tests
{
    /// <summary>敵が落とすゴールドの分け方を確かめる。</summary>
    public sealed class GoldDropTests
    {
        [Test]
        public void ゴールドは何枚かに分けても合計が変わらない()
        {
            foreach (int amount in new[] { 1, 2, 7, 20, 285, 10000 })
            {
                int count = EnemyGoldDrop.CoinCount(amount);
                Assert.That(count, Is.InRange(1, 8));
                int[] parts = EnemyGoldDrop.Split(amount, count);
                int sum = 0;
                foreach (int part in parts)
                {
                    Assert.GreaterOrEqual(part, 1);
                    sum += part;
                }
                Assert.AreEqual(amount, sum);
            }
            Assert.AreEqual(0, EnemyGoldDrop.CoinCount(0));
        }
    }
}

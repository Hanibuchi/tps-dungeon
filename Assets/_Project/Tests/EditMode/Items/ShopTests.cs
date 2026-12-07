using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace TpsDungeon.Items.Tests
{
    /// <summary>地上の店（表の読み取り・値段・抽選・武器屋の品・倉庫の保存）を確かめる。</summary>
    public sealed class ShopTests
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

        private readonly List<Object> created = new List<Object>();
        private string directory;

        [SetUp]
        public void SetUp()
        {
            directory = Path.Combine(Path.GetTempPath(), "ShopTests_" + System.Guid.NewGuid().ToString("N"));
            BankStore.PathOverride = Path.Combine(directory, BankStore.FileName);
            BankStore.Reload();
            WeaponShopStock.Restore(false, null, null);
        }

        [TearDown]
        public void TearDown()
        {
            BankStore.Reload();
            BankStore.PathOverride = null;
            BankStore.CatalogOverride = null;
            WeaponShopStock.Restore(false, null, null);
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
            foreach (Object o in created) Object.DestroyImmediate(o);
            created.Clear();
        }

        private T Create<T>() where T : ScriptableObject
        {
            var o = ScriptableObject.CreateInstance<T>();
            created.Add(o);
            return o;
        }

        private static void Set(object target, string field, object value)
        {
            System.Type type = target.GetType();
            FieldInfo info = null;
            while (type != null && (info = type.GetField(field, Private)) == null) type = type.BaseType;
            info.SetValue(target, value);
        }

        private WeaponDefinition Weapon(string id, WeaponRank rank, int price = 0)
        {
            var weapon = Create<WeaponDefinition>();
            weapon.name = id;
            Set(weapon, "id", id);
            Set(weapon, "displayName", id);
            Set(weapon, "rank", rank);
            Set(weapon, "basePrice", price);
            return weapon;
        }

        private EnemyDropTable Drops(params WeaponDefinition[] weapons)
        {
            var table = Create<EnemyDropTable>();
            table.Assign(null, new List<WeaponDefinition>(weapons));
            return table;
        }

        // ---- 表 ----

        [Test]
        public void 品揃えの表は最初の行を読む()
        {
            const string text = "# メモ\nstock,buy_multiplier,surface_multiplier,E,D,C,B,A,S\n5,2.5,2,10,5,,1,,\n9,9,9,1,1,1,1,1,1\n";
            var errors = new List<string>();
            ShopCsv.StockRow row = ShopCsv.ParseStock(text, errors);

            Assert.IsEmpty(errors, string.Join("\n", errors));
            Assert.AreEqual(5, row.Stock);
            Assert.AreEqual(2.5f, row.BuyMultiplier);
            Assert.AreEqual(2f, row.SurfaceMultiplier);
            CollectionAssert.AreEqual(new[] { 10f, 5f, 0f, 1f, 0f, 0f }, row.Weights);
        }

        [Test]
        public void ガチャの表は台ごとに読み_重複と読めない行は飛ばす()
        {
            const string text =
                "tier,name,price,E,D,C,B,A,S\n" +
                "1,銅,100,60,30,10,,,\n" +
                "1,重複,1,1,,,,,\n" +
                "0,台0,1,1,,,,,\n" +
                "2,銀,x,1,,,,,\n" +
                "3,金,3000,,,,6,3,1\n";
            var errors = new List<string>();
            List<ShopCsv.GachaRow> rows = ShopCsv.ParseGacha(text, errors);

            Assert.AreEqual(2, rows.Count);
            Assert.AreEqual(3, errors.Count, string.Join("\n", errors));
            Assert.AreEqual("銅", rows[0].Name);
            Assert.AreEqual(100, rows[0].Price);
            Assert.AreEqual(3, rows[1].Tier);
            CollectionAssert.AreEqual(new[] { 0f, 0f, 0f, 6f, 3f, 1f }, rows[1].Weights);
        }

        [Test]
        public void 本物の表はガチャの台が3つある()
        {
            ShopTable table = ShopTable.Default;
            Assert.IsNotNull(table, $"Resources/{ShopTable.ResourcePath} が無い（「CSV の取り込み/店の表」を実行する）");
            for (int tier = 1; tier <= 3; tier++) Assert.IsNotNull(table.MachineOf(tier), $"台 {tier}");
            Assert.Greater(table.BaseStock, 0);
            Assert.AreEqual(2f, table.SurfaceMultiplier, "地上の武器屋は 2 倍");
            for (int i = 1; i < table.StockWeights.Count; i++) Assert.AreEqual(table.StockWeights[0], table.StockWeights[i], "品のランクはどれも同じ確率");
            Assert.AreEqual(48, table.SurfaceStockCount(20), "強化を全部取ると 48 本（机の置き場所の数）");
        }

        // ---- 抽選と値段 ----

        [Test]
        public void 重みが0のランクは選ばない()
        {
            var random = new System.Random(1);
            var weights = new[] { 0f, 5f, 0f, 1f, 0f, 0f };
            for (int i = 0; i < 2000; i++)
            {
                WeaponRank? rank = ShopRules.PickRank(weights, random);
                Assert.IsTrue(rank == WeaponRank.D || rank == WeaponRank.B, rank.ToString());
            }
            Assert.IsNull(ShopRules.PickRank(new float[6], random));
        }

        [Test]
        public void 武器の無いランクに当たったらほかの重みのあるランクから選び直す()
        {
            EnemyDropTable drops = Drops(Weapon("d_sword", WeaponRank.D), Weapon("a_sword", WeaponRank.A));
            var weights = new[] { 0f, 0f, 100f, 0f, 1f, 0f };
            var random = new System.Random(3);
            for (int i = 0; i < 50; i++)
            {
                ItemInstance item = ShopRules.RollWeapon(weights, drops, random);
                Assert.IsNotNull(item);
                Assert.AreEqual(WeaponRank.A, item.Weapon.Rank);
            }
            Assert.IsNull(ShopRules.RollWeapon(new[] { 1f, 0f, 0f, 0f, 0f, 0f }, drops, random));
        }

        [Test]
        public void 買値は売値に表の倍率を掛ける()
        {
            var prices = Create<WeaponPriceTable>();
            Set(prices, "entries", new[] { new WeaponPriceTable.Entry { rank = WeaponRank.C, weapon = 60, enchantment = 20 } });
            var table = Create<ShopTable>();
            table.Assign(4, 3f, new float[6], null);

            var item = new ItemInstance(Weapon("c_sword", WeaponRank.C, price: 10));
            Assert.AreEqual(70, item.SellPrice(1f, prices));
            Assert.AreEqual(210, ShopRules.BuyPrice(item, table, prices));
            Assert.AreEqual("E〜B", ShopRules.RankRange(new[] { 1f, 1f, 0f, 1f, 0f, 0f }));
        }

        [Test]
        public void 強化していなければ売値は買値の半分_目利きの倍率は売値にだけ掛かる()
        {
            var prices = Create<WeaponPriceTable>();
            Set(prices, "entries", new[] { new WeaponPriceTable.Entry { rank = WeaponRank.C, weapon = 60, enchantment = 20 } });
            var table = Create<ShopTable>();
            table.Assign(4, 2f, new float[6], null);

            var item = new ItemInstance(Weapon("c_sword", WeaponRank.C, price: 10));
            int buy = ShopRules.BuyPrice(item, table, prices);
            Assert.AreEqual(140, buy);
            Assert.AreEqual(buy / 2, item.SellPrice(1f, prices));
            // 目利き +25%: 店が出す値段の 0.5 × 1.25。
            Assert.AreEqual(System.Math.Round(buy * 0.5 * 1.25, System.MidpointRounding.AwayFromZero), item.SellPrice(1.25f, prices));
            // 表が無いときの既定も 2 倍。
            Assert.AreEqual(140, ShopRules.BuyPrice(item, null, prices));
        }

        // ---- 武器屋の品 ----

        [Test]
        public void 品は古くなるまで並べ直さず_買うと抜ける()
        {
            var table = Create<ShopTable>();
            table.Assign(3, 3f, new[] { 1f, 0f, 0f, 0f, 0f, 0f }, null);
            EnemyDropTable drops = Drops(Weapon("e_sword", WeaponRank.E));
            var random = new System.Random(5);

            Assert.IsTrue(WeaponShopStock.EnsureStocked(3, table, drops, random));
            Assert.AreEqual(3, WeaponShopStock.Items.Count);
            ItemInstance first = WeaponShopStock.Items[0];

            Assert.IsFalse(WeaponShopStock.EnsureStocked(5, table, drops, random));
            Assert.AreSame(first, WeaponShopStock.Take(0));
            Assert.AreEqual(3, WeaponShopStock.Items.Count, "買った番号は空きのまま残す（机の置き場所をずらさない）");
            Assert.IsNull(WeaponShopStock.Items[0]);
            Assert.IsNull(WeaponShopStock.Take(0));

            WeaponShopStock.Invalidate();
            Assert.IsTrue(WeaponShopStock.EnsureStocked(5, table, drops, random));
            Assert.AreEqual(5, WeaponShopStock.Items.Count);
        }

        [Test]
        public void 品はランクの低い順に並ぶ()
        {
            var table = Create<ShopTable>();
            table.Assign(12, 3f, new[] { 1f, 1f, 1f, 1f, 1f, 1f }, null);
            EnemyDropTable drops = Drops(Weapon("s", WeaponRank.S), Weapon("e", WeaponRank.E), Weapon("b", WeaponRank.B), Weapon("d", WeaponRank.D));
            WeaponShopStock.EnsureStocked(12, table, drops, new System.Random(7));

            IReadOnlyList<ItemInstance> items = WeaponShopStock.Items;
            Assert.AreEqual(12, items.Count);
            for (int i = 1; i < items.Count; i++) Assert.LessOrEqual((int)items[i - 1].Weapon.Rank, (int)items[i].Weapon.Rank);
        }

        [Test]
        public void 買った空きも保存して戻すと同じ番号が空く()
        {
            WeaponDefinition sword = Weapon("e_sword", WeaponRank.E);
            var catalog = Create<ItemCatalog>();
            catalog.Set(new ItemDefinition[] { sword }, new EnchantmentDefinition[0]);
            var table = Create<ShopTable>();
            table.Assign(3, 3f, new[] { 1f, 0f, 0f, 0f, 0f, 0f }, null);
            WeaponShopStock.EnsureStocked(3, table, Drops(sword), new System.Random(1));
            WeaponShopStock.Take(1);

            List<ItemSaveData> saved = WeaponShopStock.Capture();
            WeaponShopStock.Restore(true, saved, catalog);
            Assert.AreEqual(3, WeaponShopStock.Items.Count);
            Assert.IsNotNull(WeaponShopStock.Items[0]);
            Assert.IsNull(WeaponShopStock.Items[1]);
            Assert.IsNotNull(WeaponShopStock.Items[2]);
        }

        [Test]
        public void 引いたまま拾っていない武器は台ごとに保存して戻せる()
        {
            WeaponDefinition sword = Weapon("e_sword", WeaponRank.E);
            var catalog = Create<ItemCatalog>();
            catalog.Set(new ItemDefinition[] { sword }, new EnchantmentDefinition[0]);
            GachaPending.ClearAll();
            GachaPending.Set(2, new ItemInstance(sword));

            List<GachaPendingSaveData> saved = GachaPending.Capture();
            GachaPending.ClearAll();
            Assert.IsFalse(GachaPending.TryGet(2, out _));

            GachaPending.Restore(saved, catalog);
            Assert.IsTrue(GachaPending.TryGet(2, out ItemInstance back));
            Assert.AreSame(sword, back.Definition);
            Assert.IsFalse(GachaPending.TryGet(1, out _));
            GachaPending.Clear(2);
            Assert.IsFalse(GachaPending.TryGet(2, out _));
        }

        [Test]
        public void ガチャの台の説明に値段と出やすさが出る()
        {
            var machine = new ShopTable.Machine { tier = 1, name = "銅", price = 100, weights = new[] { 3f, 1f, 0f, 0f, 0f, 0f } };
            string text = ShopRules.MachineDetail(machine);
            StringAssert.Contains("100 G", text);
            StringAssert.Contains("75%", text);
            StringAssert.Contains("25%", text);
        }

        [Test]
        public void 品は保存して戻せる()
        {
            WeaponDefinition sword = Weapon("e_sword", WeaponRank.E);
            var catalog = Create<ItemCatalog>();
            catalog.Set(new ItemDefinition[] { sword }, new EnchantmentDefinition[0]);
            var table = Create<ShopTable>();
            table.Assign(2, 3f, new[] { 1f, 0f, 0f, 0f, 0f, 0f }, null);
            WeaponShopStock.EnsureStocked(2, table, Drops(sword), new System.Random(1));

            List<ItemSaveData> saved = WeaponShopStock.Capture();
            WeaponShopStock.Restore(false, null, null);
            Assert.IsFalse(WeaponShopStock.Stocked);

            WeaponShopStock.Restore(true, saved, catalog);
            Assert.IsTrue(WeaponShopStock.Stocked);
            Assert.AreEqual(2, WeaponShopStock.Items.Count);
            Assert.AreSame(sword, WeaponShopStock.Items[1].Definition);
        }

        // ---- 倉庫 ----

        [Test]
        public void 倉庫は持ち物とゴールドを保存して読み直せる()
        {
            WeaponDefinition sword = Weapon("e_sword", WeaponRank.E);
            var catalog = Create<ItemCatalog>();
            catalog.Set(new ItemDefinition[] { sword }, new EnchantmentDefinition[0]);
            BankStore.CatalogOverride = catalog;

            Assert.AreEqual(0, BankStore.Items.Count);
            BankStore.EnsureCapacity(8);
            BankStore.EnsureCapacity(4);
            Assert.AreEqual(8, BankStore.Items.Count, "減らさない");

            BankStore.Items.Place(3, new ItemInstance(sword));
            BankStore.SetGold(1234);
            BankStore.Save();

            BankStore.Reload();
            Assert.AreEqual(1234, BankStore.Gold);
            Assert.AreEqual(8, BankStore.Items.Count);
            Assert.AreSame(sword, BankStore.Items[3].Definition);
            Assert.IsNull(BankStore.Items[0]);

            BankStore.Clear();
            Assert.IsFalse(File.Exists(BankStore.PathOverride));
            Assert.AreEqual(0, BankStore.Gold);
        }
    }
}

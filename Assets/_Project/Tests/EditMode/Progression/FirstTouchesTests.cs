using System.IO;
using NUnit.Framework;

namespace TpsDungeon.Progression.Tests
{
    /// <summary>初めて触れた要素の記録（touched.json）を確かめる。</summary>
    public sealed class FirstTouchesTests
    {
        private string path;

        [SetUp]
        public void SetUp()
        {
            path = Path.Combine(Path.GetTempPath(), $"touched_{System.Guid.NewGuid():N}.json");
            FirstTouches.PathOverride = path;
        }

        [TearDown]
        public void TearDown()
        {
            FirstTouches.PathOverride = null;
            if (File.Exists(path)) File.Delete(path);
        }

        [Test]
        public void 初めてのときだけ覚え_直前の要素は新しい順で_出したら消える()
        {
            Assert.IsTrue(FirstTouches.Touch(FirstTouches.Weapon("Bow")));
            Assert.IsTrue(FirstTouches.Touch(FirstTouches.Gold));
            Assert.IsFalse(FirstTouches.Touch(FirstTouches.Weapon("Bow")));

            CollectionAssert.AreEqual(new[] { "item:gold", "weapon:Bow" }, FirstTouches.Latest);
            FirstTouches.ConsumeLatest();
            Assert.IsEmpty(FirstTouches.Latest);
            Assert.IsTrue(FirstTouches.Has("weapon:Bow"));
        }

        [Test]
        public void ファイルに書き_読み直しても覚えている_消すと忘れる()
        {
            FirstTouches.Touch(FirstTouches.Place("Gacha"));
            Assert.IsTrue(File.Exists(path));

            FirstTouches.PathOverride = path;
            Assert.IsTrue(FirstTouches.Has("place:Gacha"));
            Assert.IsEmpty(FirstTouches.Latest, "直前の要素はファイルに書かない");

            FirstTouches.ClearAll();
            Assert.IsFalse(File.Exists(path));
            Assert.IsFalse(FirstTouches.Has("place:Gacha"));
        }

        [Test]
        public void JSONで往復する()
        {
            string json = FirstTouches.ToJson(new[] { "a", "b" });
            CollectionAssert.AreEqual(new[] { "a", "b" }, FirstTouches.FromJson(json));
            Assert.IsEmpty(FirstTouches.FromJson(""));
        }
    }
}

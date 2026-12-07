using NUnit.Framework;
using TpsDungeon.Hud;
using UnityEngine;

namespace TpsDungeon.Player.Tests
{
    /// <summary>地図を回したとき、印を置く場所の回し方を確かめる（記号は立てたまま、場所だけ回す）。</summary>
    public sealed class MinimapRotationTests
    {
        [Test]
        public void 時計回りに90度回すと右の点は下に来る()
        {
            Vector2 p = MinimapElement.TurnAround(new Vector2(110f, 50f), new Vector2(100f, 50f), 90f);
            Assert.That(p.x, Is.EqualTo(100f).Within(1e-4f));
            Assert.That(p.y, Is.EqualTo(60f).Within(1e-4f));
        }

        [Test]
        public void 回さなければ動かず軸の点も動かない()
        {
            Assert.That(MinimapElement.TurnAround(new Vector2(3f, 7f), new Vector2(1f, 1f), 0f), Is.EqualTo(new Vector2(3f, 7f)));
            Assert.That(MinimapElement.TurnAround(new Vector2(1f, 1f), new Vector2(1f, 1f), 123f), Is.EqualTo(new Vector2(1f, 1f)));
        }
    }
}

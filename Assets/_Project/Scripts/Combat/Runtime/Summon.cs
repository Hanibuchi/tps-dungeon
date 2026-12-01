using System;
using UnityEngine;

namespace TpsDungeon.Combat
{
    /// <summary>
    /// 召喚で呼び出した物 1 つの共通部分（置物 <see cref="SummonedDecoy"/> と味方のモブ <see cref="SummonedAlly"/>）。
    /// 呼んだ RangedAttacker が一覧に持ち、呼び直すと <see cref="Dismiss"/> で消す。消え始めたら <see cref="Vanished"/> で一覧から外す。
    /// </summary>
    public abstract class Summon : MonoBehaviour
    {
        /// <summary>消え始めた（呼び直し・時間切れ・倒れた）。</summary>
        public abstract bool IsVanishing { get; }

        /// <summary>消える見た目を出して消す。2 回目からは何もしない。</summary>
        public abstract void Dismiss();

        /// <summary>消え始めた。持ち主が一覧から外す。1 回だけ。</summary>
        public event Action<Summon> Vanished;

        private bool vanishedRaised;

        protected void RaiseVanished()
        {
            if (vanishedRaised) return;
            vanishedRaised = true;
            Vanished?.Invoke(this);
        }
    }
}

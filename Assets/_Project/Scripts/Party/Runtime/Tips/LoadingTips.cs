using System.Collections;
using System.Collections.Generic;
using TpsDungeon.Progression;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace TpsDungeon.Party
{
    /// <summary>
    /// シーンを移る暗転の間に出すヒント。GameFlow が自分の子に作り、暗転し終えたら <see cref="Begin"/>、着いたシーンで並べ終えたら
    /// <see cref="HoldThenHide"/> で、出してから決まった秒数がたつまで待ってから消す。
    /// 直前に初めて触れた要素（<see cref="FirstTouches.Latest"/>）のヒントが表（<see cref="TipTable"/>）にあればそれを、無ければ一般のヒントを出す。
    /// 出している間にクリック（決定・スペースでも）すると次のヒントに替わり、その時から数え直す。
    /// 画面は Resources の <see cref="ResourcePath"/> のプレハブ（UIDocument と UXML）。黒い背景ごと出すので、暗転の板より奥でも見える。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(UIDocument))]
    [AddComponentMenu("TPS Dungeon/Loading Tips")]
    public sealed class LoadingTips : MonoBehaviour
    {
        public const string ResourcePath = "UI/LoadingTips";

        // 一般のヒントを、この数だけ前に出したものは後回しにする。
        private const int RecentLimit = 8;

        private static readonly Queue<string> recent = new Queue<string>();
        private static readonly System.Random Rng = new System.Random();

        private VisualElement root;
        private Label title;
        private Label body;
        private Label counter;
        private readonly List<int> order = new List<int>();
        private int position;
        private float shownAt;

        /// <summary>出しているか。</summary>
        public bool IsShowing { get; private set; }

        /// <summary>parent の子にヒントの画面を作る。Resources にプレハブが無ければ null（ヒントを出さない）。</summary>
        public static LoadingTips Create(Transform parent)
        {
            var prefab = Resources.Load<LoadingTips>(ResourcePath);
            if (prefab == null) return null;
            LoadingTips tips = Instantiate(prefab, parent, false);
            tips.name = "[Loading Tips]";
            return tips;
        }

        private void OnEnable()
        {
            root = GetComponent<UIDocument>().rootVisualElement;
            title = root.Q<Label>("tips-title");
            body = root.Q<Label>("tips-body");
            counter = root.Q<Label>("tips-counter");
            SetVisible(IsShowing);
        }

        /// <summary>ヒントを出し始める。出すヒントが無ければ何もせず偽。</summary>
        public bool Begin()
        {
            order.Clear();
            position = 0;
            TipTable table = TipTable.Default;
            if (table == null || table.Entries.Count == 0) return false;

            order.AddRange(TipPicker.Order(table.Entries, FirstTouches.Latest, recent, Rng));
            FirstTouches.ConsumeLatest();
            if (order.Count == 0) return false;

            IsShowing = true;
            ShowCurrent();
            SetVisible(true);
            return true;
        }

        /// <summary>出してから（替えてから）minSeconds たつまで待ってから消す。出していなければすぐ戻る。</summary>
        public IEnumerator HoldThenHide(float minSeconds)
        {
            while (IsShowing && Time.unscaledTime - shownAt < minSeconds) yield return null;
            Hide();
        }

        public void Hide()
        {
            IsShowing = false;
            SetVisible(false);
        }

        private void Update()
        {
            if (!IsShowing || order.Count <= 1) return;
            if (PressedNext()) Next();
        }

        private static bool PressedNext()
        {
            Mouse mouse = Mouse.current;
            if (mouse != null && mouse.leftButton.wasPressedThisFrame) return true;
            Keyboard keyboard = Keyboard.current;
            if (keyboard != null && (keyboard.spaceKey.wasPressedThisFrame || keyboard.enterKey.wasPressedThisFrame)) return true;
            Gamepad pad = Gamepad.current;
            return pad != null && pad.buttonSouth.wasPressedThisFrame;
        }

        private void Next()
        {
            position = (position + 1) % order.Count;
            ShowCurrent();
        }

        private void ShowCurrent()
        {
            TipTable.Entry entry = TipTable.Default.Entries[order[position]];
            if (title != null) title.text = entry.title ?? string.Empty;
            if (body != null) body.text = TutorialHint.ResolveKeys(entry.text ?? string.Empty);
            if (counter != null) counter.text = order.Count > 1 ? "クリックで次のヒント" : string.Empty;
            shownAt = Time.unscaledTime;

            if (entry.IsGeneral)
            {
                recent.Enqueue(entry.id);
                while (recent.Count > RecentLimit) recent.Dequeue();
            }
        }

        private void SetVisible(bool visible)
        {
            if (root != null) root.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
        }
    }
}

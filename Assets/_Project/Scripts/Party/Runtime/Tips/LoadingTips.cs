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
    /// <see cref="HoldThenHide"/> で、出し始めてから決まった秒数がたつまで待ってから消す（クリックしなくても時間が来れば明ける）。
    /// 直前に初めて触れた要素（<see cref="FirstTouches.Latest"/>）のヒントが表（<see cref="TipTable"/>）にあればそれを、無ければ一般のヒントを出す。
    /// 出している間にクリック（決定・スペースでも）すると次のヒントに替わる。替えても明けるまでの時間は延びない。
    /// 出して（替えて）から <see cref="nextCooldown"/> 秒は次へ送れない（案内の文字を薄くして見せる）。
    /// 明けるまでの残り時間を、減っていく棒と秒数で出す。ヒントは出すたびに下から浮かび上がる。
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

        private const string CardEnterClass = "loading-tips__card--enter";
        private const string NextCoolingClass = "loading-tips__next--cooling";

        [SerializeField, Min(0f), Tooltip("ヒントを出してから（替えてから）、次のヒントへ送れるようになるまでの秒数。")]
        private float nextCooldown = 0.5f;

        private static readonly Queue<string> recent = new Queue<string>();
        private static readonly System.Random Rng = new System.Random();

        private VisualElement root;
        private VisualElement card;
        private Label title;
        private Label body;
        private Label counter;
        private VisualElement timerFill;
        private Label timerText;
        private float holdSeconds = 3f;
        // 浮かび上がる前の形（enter のクラス）を、描いてから外すまでのコマ数。付けたコマで外すと動かない。
        private int enterFrames;
        private readonly List<int> order = new List<int>();
        private int position;
        private float shownAt;
        // 出し始めた時刻。明けるまでの時間はここから数え、ヒントを替えても数え直さない。
        private float beganAt;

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
            card = root.Q("tips-card");
            title = root.Q<Label>("tips-title");
            timerFill = root.Q("tips-timer-fill");
            timerText = root.Q<Label>("tips-timer-text");
            body = root.Q<Label>("tips-body");
            counter = root.Q<Label>("tips-counter");
            SetVisible(IsShowing);
        }

        /// <summary>ヒントを出し始める。出すヒントが無ければ何もせず偽。holdSeconds は明けるまでに最低見せる秒数（残り時間の棒に使う）。</summary>
        public bool Begin(float holdSeconds)
        {
            this.holdSeconds = Mathf.Max(0f, holdSeconds);
            beganAt = Time.unscaledTime;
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

        /// <summary>出し始めてから <see cref="Begin"/> で渡した秒数がたつまで待ってから消す。出していなければすぐ戻る。</summary>
        public IEnumerator HoldThenHide()
        {
            while (IsShowing && Remaining > 0f) yield return null;
            Hide();
        }

        /// <summary>明けるまでの残り秒数（出し始めてから数える。ヒントを替えても変わらない）。</summary>
        public float Remaining => Mathf.Max(0f, holdSeconds - (Time.unscaledTime - beganAt));

        /// <summary>次のヒントへ送れるか（替えてから <see cref="nextCooldown"/> 秒たった）。</summary>
        public bool CanAdvance => order.Count > 1 && Time.unscaledTime - shownAt >= nextCooldown;

        public void Hide()
        {
            IsShowing = false;
            SetVisible(false);
        }

        private void Update()
        {
            if (!IsShowing) return;

            if (enterFrames > 0 && --enterFrames == 0) card?.RemoveFromClassList(CardEnterClass);

            bool canAdvance = CanAdvance;
            counter?.EnableInClassList(NextCoolingClass, !canAdvance);
            if (canAdvance && PressedNext()) Next();

            UpdateTimer();
        }

        private void UpdateTimer()
        {
            float remaining = Remaining;
            if (timerFill != null)
            {
                float ratio = holdSeconds > 0f ? remaining / holdSeconds : 0f;
                timerFill.style.width = Length.Percent(ratio * 100f);
            }
            if (timerText != null)
            {
                // 最低の時間を過ぎても読み込みが終わっていなければ、そのまま待つ。
                timerText.text = remaining > 0f ? $"あと {Mathf.CeilToInt(remaining)} 秒" : "まもなく";
            }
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
            counter?.EnableInClassList(NextCoolingClass, order.Count > 1);
            UpdateTimer();

            // 一度沈めた形にしてから外すと、USS の transition で下から浮かび上がる。
            if (card != null)
            {
                card.AddToClassList(CardEnterClass);
                enterFrames = 2;
            }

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

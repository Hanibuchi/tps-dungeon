using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using TpsDungeon.Interaction;
using TpsDungeon.Player;
using UnityEngine.InputSystem;

namespace TpsDungeon.Party
{
    /// <summary>
    /// 画面に出すチュートリアルの案内（見出しと本文）の受け渡し口。<see cref="TutorialZone"/> が出し、HUD（GameHudView）が見て描く。
    /// 文言は InteractionTexts.csv の行（title・description）から引く。本文の {Jump} のような {アクション名} は、今の操作の割り当て（キー設定の変更込み）に置き換える。
    /// 出しているのは 1 つだけ。別の区間が出したら差し替わり、出した区間が引っ込めたときだけ消える。
    /// 本文の下には、押すべき入力の一覧（<see cref="Keys"/>。押したものに印）を並べる。
    /// </summary>
    public static class TutorialHint
    {
        private static readonly Regex Placeholder = new Regex(@"\{([A-Za-z0-9]+)\}");

        private static object owner;
        private static readonly List<Key> keys = new List<Key>();

        /// <summary>押すべき入力 1 つ。Label はキーの表示（W・左クリックなど）。</summary>
        public readonly struct Key
        {
            public readonly string Label;
            public readonly bool Done;

            public Key(string label, bool done)
            {
                Label = label;
                Done = done;
            }
        }

        /// <summary>案内が変わった（出た・差し替わった・消えた）。</summary>
        public static event Action Changed;

        public static bool Visible => owner != null;
        public static string Title { get; private set; } = string.Empty;
        public static string Body { get; private set; } = string.Empty;
        public static IReadOnlyList<Key> Keys => keys;

        /// <summary>textId の行を出す。表にその行が無ければ何もしない。</summary>
        public static void Show(object by, string textId)
        {
            if (by == null || !InteractionTexts.TryGet(textId, out InteractionTextTable.Entry entry)) return;

            owner = by;
            Title = entry.title ?? string.Empty;
            Body = ResolveKeys(entry.description ?? string.Empty);
            keys.Clear();
            Changed?.Invoke();
        }

        /// <summary>押すべき入力の一覧を差し替える。by が出しているときだけ。</summary>
        public static void SetKeys(object by, IEnumerable<Key> list)
        {
            if (owner == null || owner != by) return;

            keys.Clear();
            if (list != null) keys.AddRange(list);
            Changed?.Invoke();
        }

        /// <summary>by が出しているときだけ消す。</summary>
        public static void Hide(object by)
        {
            if (owner == null || owner != by) return;

            owner = null;
            keys.Clear();
            Changed?.Invoke();
        }

        /// <summary>{アクション名} を今の割り当ての表示にする。知らない名前はそのまま残す。</summary>
        public static string ResolveKeys(string text)
        {
            if (string.IsNullOrEmpty(text) || text.IndexOf('{') < 0) return text;

            PlayerInput input = PlayerInputs.Find(null);
            if (input == null || input.actions == null) return text;

            string scheme = input.currentControlScheme;
            return Placeholder.Replace(text, m =>
            {
                InputAction action = input.actions.FindAction(m.Groups[1].Value);
                if (action == null) return m.Value;
                string display = Display(action, scheme);
                return string.IsNullOrEmpty(display) ? m.Value : display;
            });
        }

        /// <summary>
        /// アクションの割り当ての表示。<see cref="PlayerInteractor.BindingDisplay"/> と同じく空き枠は飛ばすが、
        /// 移動の WASD のような composite はまとめて 1 つ（"W/A/S/D"）として出す。
        /// </summary>
        /// <param name="schemeOnly">scheme に割り当てが無ければ空を返す（ほかの操作方法の割り当てで代えない）。</param>
        public static string Display(InputAction action, string scheme, bool schemeOnly = false)
        {
            if (!string.IsNullOrEmpty(scheme))
            {
                string inScheme = Join(action, scheme);
                if (!string.IsNullOrEmpty(inScheme) || schemeOnly) return inScheme;
            }
            return Join(action, null);
        }

        private static string Join(InputAction action, string scheme)
        {
            var result = new StringBuilder();
            var bindings = action.bindings;
            for (int i = 0; i < bindings.Count; i++)
            {
                InputBinding binding = bindings[i];
                if (binding.isPartOfComposite) continue;
                if (binding.isComposite)
                {
                    // composite は、パスのある部品のどれかがスキームに入っていれば数える（部品が全部空き枠なら飛ばす）。
                    if (!CompositeHasPart(bindings, i, scheme)) continue;
                }
                else
                {
                    if (string.IsNullOrEmpty(binding.effectivePath)) continue;
                    if (scheme != null && !InGroup(binding, scheme)) continue;
                }

                string text = Readable(action.GetBindingDisplayString(i, InputBinding.DisplayStringOptions.DontIncludeInteractions));
                if (string.IsNullOrEmpty(text)) continue;
                if (result.Length > 0) result.Append(" / ");
                result.Append(text);
            }
            return result.ToString();
        }

        /// <summary>マウスのボタン・動き・スティックの略号（LMB・Delta など）は案内の中で読みにくいので言い換える。キーの名前はそのまま。</summary>
        public static string Readable(string text)
        {
            switch (text)
            {
                case "LMB": return "左クリック";
                case "RMB": return "右クリック";
                case "MMB": return "ホイールクリック";
                case "Delta": return "マウス";
                case "LS": return "左スティック";
                case "RS": return "右スティック";
                default: return text;
            }
        }

        private static bool CompositeHasPart(System.Collections.Generic.IReadOnlyList<InputBinding> bindings, int composite, string scheme)
        {
            for (int i = composite + 1; i < bindings.Count && bindings[i].isPartOfComposite; i++)
            {
                if (string.IsNullOrEmpty(bindings[i].effectivePath)) continue;
                if (scheme == null || InGroup(bindings[i], scheme)) return true;
            }
            return false;
        }

        private static bool InGroup(InputBinding binding, string group)
        {
            if (string.IsNullOrEmpty(binding.groups)) return false;
            foreach (string g in binding.groups.Split(InputBinding.Separator))
            {
                if (string.Equals(g, group, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            owner = null;
            Title = string.Empty;
            Body = string.Empty;
            keys.Clear();
            Changed = null;
        }
    }
}

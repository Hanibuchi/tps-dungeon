using System;
using System.Collections.Generic;
using TpsDungeon.Player;
using UnityEngine;
using UnityEngine.InputSystem;

namespace TpsDungeon.Party
{
    /// <summary>
    /// チュートリアルの道の 1 区間。パーティーの先頭が区間（この物の位置を中心にした、ローカルの向きの箱。高さは見ない）に入ったら案内を出し、出たら引っ込める。
    /// 案内に対応する入力（<see cref="requiredInputs"/>）を全部押したら少し置いて消え、その案内はもう出さない（<see cref="TutorialRun"/> が覚える）。
    /// 押すべき入力は案内の下に一覧で出し、押したものに印を付ける（<see cref="TutorialHint.Keys"/>）。
    /// <see cref="after"/> の案内が済むまでは出さない（同じ場所に重ねて、順に 1 つずつ出すため）。
    /// 当たり判定のトリガーは使わず、<see cref="AfterlifeGuide"/> と同じく毎フレーム先頭の位置を見る。
    /// 文言は InteractionTexts.csv の textId の行（<see cref="TutorialHint"/>）。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("TPS Dungeon/Tutorial Zone")]
    public sealed class TutorialZone : MonoBehaviour
    {
        /// <summary>全部押してから消すまでの間（秒）。最後に押した入力の印が見えるように。</summary>
        private const float HideDelay = 0.6f;

        [SerializeField, Tooltip("InteractionTexts.csv の id。title が見出し、description が本文になる。")]
        private string textId;

        [SerializeField, Tooltip("区間の広さ（ローカルの x・z、m）。中心はこの物の位置。")]
        private Vector2 size = new Vector2(12f, 12f);

        [SerializeField, Tooltip("全部押したら案内を消す入力。Player のアクション名（Sprint など）。移動の向きは Move:up / Move:down / Move:left / Move:right。")]
        private string[] requiredInputs = new string[0];

        [SerializeField, Tooltip("この id の案内が済むまでは出さない。空なら待たない。")]
        private string after;

        private bool inside;
        private float hideAt = -1f;
        private PlayerInput input;
        private readonly Dictionary<string, InputAction> actions = new Dictionary<string, InputAction>(StringComparer.Ordinal);
        private readonly HashSet<string> pressed = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<(InputAction Action, Action<InputAction.CallbackContext> Handler)> listening =
            new List<(InputAction, Action<InputAction.CallbackContext>)>();

        public string TextId
        {
            get => textId;
            set => textId = value;
        }

        public Vector2 Size
        {
            get => size;
            set => size = value;
        }

        public string[] RequiredInputs
        {
            get => requiredInputs;
            set => requiredInputs = value ?? new string[0];
        }

        public string After
        {
            get => after;
            set => after = value;
        }

        private void OnDisable() => Leave();

        private void Update()
        {
            if (hideAt >= 0f)
            {
                if (Time.unscaledTime >= hideAt) Leave();
                return;
            }

            bool done = TutorialRun.IsDone(textId);
            // 前の案内が済んでも、消え終わる（印を見せている間）までは差し替えない。
            bool waiting = !string.IsNullOrEmpty(after) && (!TutorialRun.IsDone(after) || (!inside && TutorialHint.Visible));
            PartyMember leader = Party.Current != null ? Party.Current.Leader : null;
            bool now = !done && !waiting && leader != null && Contains(leader.transform.position);
            if (now == inside) return;

            if (now) Enter();
            else Leave();
        }

        private void Enter()
        {
            inside = true;
            TutorialHint.Show(this, textId);
            Listen();
            ShowKeys();
            CheckDone();
        }

        private void Leave()
        {
            hideAt = -1f;
            if (!inside) return;
            inside = false;
            StopListening();
            TutorialHint.Hide(this);
        }

        /// <summary>入力を聞き始める。performed で受けるので、持ち物や地図を開いて Player の操作が止まる入力も取りこぼさない。</summary>
        private void Listen()
        {
            input = PlayerInputs.Find(null);
            if (input == null || input.actions == null) return;

            foreach (string required in requiredInputs)
            {
                if (string.IsNullOrEmpty(required)) continue;
                string key = required;
                (string actionName, string direction) = Split(key);

                InputAction action = input.actions.FindAction(actionName);
                if (action == null)
                {
                    Debug.LogWarning($"チュートリアルの区間 {name}: アクション {actionName} が無いので、押したことにする", this);
                    pressed.Add(key);
                    continue;
                }

                actions[key] = action;
                Action<InputAction.CallbackContext> handler = context =>
                {
                    if (!Matches(context, direction)) return;
                    if (!pressed.Add(key)) return;
                    ShowKeys();
                    CheckDone();
                };
                action.performed += handler;
                listening.Add((action, handler));
            }
        }

        private void StopListening()
        {
            foreach (var (action, handler) in listening) action.performed -= handler;
            listening.Clear();
            actions.Clear();
        }

        private static (string Action, string Direction) Split(string key)
        {
            int colon = key.IndexOf(':');
            return colon < 0 ? (key, null) : (key.Substring(0, colon), key.Substring(colon + 1));
        }

        private static bool Matches(InputAction.CallbackContext context, string direction)
        {
            if (direction == null) return true;
            if (context.valueType != typeof(Vector2)) return false;

            Vector2 v = context.ReadValue<Vector2>();
            switch (direction)
            {
                case "up": return v.y > 0.5f;
                case "down": return v.y < -0.5f;
                case "left": return v.x < -0.5f;
                case "right": return v.x > 0.5f;
                default: return v.sqrMagnitude > 0f;
            }
        }

        /// <summary>押すべき入力の一覧を案内へ渡す。今の操作方法に割り当てが無い入力（押したことにする）は出さない。</summary>
        private void ShowKeys()
        {
            if (!inside) return;
            var list = new List<TutorialHint.Key>();
            foreach (string required in requiredInputs)
            {
                if (string.IsNullOrEmpty(required) || !actions.TryGetValue(required, out InputAction action)) continue;
                if (!HasBinding(action)) continue;
                list.Add(new TutorialHint.Key(Label(action, Split(required).Direction), pressed.Contains(required)));
            }
            TutorialHint.SetKeys(this, list);
        }

        /// <summary>
        /// 入力 1 つの表示。移動の向きは WASD のような composite の該当する部品（W など）。
        /// 向きを持つ部品が無い（スティック 1 本の割り当て）なら、割り当ての表示に矢印を添える。
        /// </summary>
        private string Label(InputAction action, string direction)
        {
            string scheme = input != null ? input.currentControlScheme : null;
            if (direction != null)
            {
                string part = CompositePart(action, direction, scheme);
                if (!string.IsNullOrEmpty(part)) return part;
                return TutorialHint.Display(action, scheme) + Arrow(direction);
            }
            return TutorialHint.Display(action, scheme);
        }

        private static string CompositePart(InputAction action, string direction, string scheme)
        {
            var bindings = action.bindings;
            for (int i = 0; i < bindings.Count; i++)
            {
                InputBinding b = bindings[i];
                if (!b.isPartOfComposite || string.IsNullOrEmpty(b.effectivePath)) continue;
                if (!string.Equals(b.name, direction, StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.IsNullOrEmpty(scheme) && !InGroup(b, scheme)) continue;
                return TutorialHint.Readable(action.GetBindingDisplayString(i, InputBinding.DisplayStringOptions.DontIncludeInteractions));
            }
            return null;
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

        private static string Arrow(string direction)
        {
            switch (direction)
            {
                case "up": return "↑";
                case "down": return "↓";
                case "left": return "←";
                case "right": return "→";
                default: return string.Empty;
            }
        }

        private void CheckDone()
        {
            if (!inside || hideAt >= 0f) return;
            foreach (string required in requiredInputs)
            {
                if (string.IsNullOrEmpty(required) || pressed.Contains(required)) continue;
                // 今の操作方法（ゲームパッドなど）に割り当てが無い入力（落とすなど）は押せないので、押したことにする。
                if (actions.TryGetValue(required, out InputAction action) && !HasBinding(action)) continue;
                return;
            }

            // 済んだことはすぐ覚え（後に続く案内が待てるように）、最後の印が見えるよう少し置いてから消す。
            TutorialRun.MarkDone(textId);
            StopListening();
            hideAt = Time.unscaledTime + HideDelay;
        }

        private bool HasBinding(InputAction action)
        {
            string scheme = input != null ? input.currentControlScheme : null;
            if (string.IsNullOrEmpty(scheme)) return true;
            return !string.IsNullOrEmpty(TutorialHint.Display(action, scheme, schemeOnly: true));
        }

        public bool Contains(Vector3 world)
        {
            Vector3 local = transform.InverseTransformPoint(world);
            Vector3 scale = transform.lossyScale;
            return Mathf.Abs(local.x * scale.x) <= size.x * 0.5f && Mathf.Abs(local.z * scale.z) <= size.y * 0.5f;
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(1f, 0.85f, 0.3f, 0.8f);
            Gizmos.matrix = Matrix4x4.TRS(transform.position, transform.rotation, Vector3.one);
            Gizmos.DrawWireCube(Vector3.up * 1f, new Vector3(size.x, 2f, size.y));
        }
    }
}

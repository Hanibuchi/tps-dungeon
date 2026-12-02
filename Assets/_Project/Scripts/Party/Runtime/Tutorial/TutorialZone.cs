using System;
using System.Collections.Generic;
using TpsDungeon.Player;
using UnityEngine;
using UnityEngine.InputSystem;

namespace TpsDungeon.Party
{
    /// <summary>
    /// チュートリアルの道の 1 区間。パーティーの先頭が区間（この物の位置を中心にした、ローカルの向きの箱。高さは見ない）に入ったら案内を出し、出たら引っ込める。
    /// 案内に対応する入力（<see cref="requiredInputs"/>）を全部押したら消え、その案内はもう出さない（<see cref="TutorialRun"/> が覚える）。
    /// 当たり判定のトリガーは使わず、<see cref="AfterlifeGuide"/> と同じく毎フレーム先頭の位置を見る。
    /// 文言は InteractionTexts.csv の textId の行（<see cref="TutorialHint"/>）。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("TPS Dungeon/Tutorial Zone")]
    public sealed class TutorialZone : MonoBehaviour
    {
        [SerializeField, Tooltip("InteractionTexts.csv の id。title が見出し、description が本文になる。")]
        private string textId;

        [SerializeField, Tooltip("区間の広さ（ローカルの x・z、m）。中心はこの物の位置。")]
        private Vector2 size = new Vector2(12f, 12f);

        [SerializeField, Tooltip("全部押したら案内を消す入力。Player のアクション名（Sprint など）。移動の向きは Move:up / Move:down / Move:left / Move:right。")]
        private string[] requiredInputs = new string[0];

        private bool inside;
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

        private void OnDisable() => Leave();

        private void Update()
        {
            bool done = TutorialRun.IsDone(textId);
            PartyMember leader = Party.Current != null ? Party.Current.Leader : null;
            bool now = !done && leader != null && Contains(leader.transform.position);
            if (now == inside) return;

            if (now) Enter();
            else Leave();
        }

        private void Enter()
        {
            inside = true;
            Listen();
            TutorialHint.Show(this, textId);
            CheckDone();
        }

        private void Leave()
        {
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
                int colon = key.IndexOf(':');
                string actionName = colon < 0 ? key : key.Substring(0, colon);
                string direction = colon < 0 ? null : key.Substring(colon + 1);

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
                    if (pressed.Add(key)) CheckDone();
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

        private void CheckDone()
        {
            if (!inside) return;
            foreach (string required in requiredInputs)
            {
                if (string.IsNullOrEmpty(required) || pressed.Contains(required)) continue;
                // 今の操作方法（ゲームパッドなど）に割り当てが無い入力（落とすなど）は押せないので、押したことにする。
                if (actions.TryGetValue(required, out InputAction action) && !HasBinding(action)) continue;
                return;
            }

            TutorialRun.MarkDone(textId);
            Leave();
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

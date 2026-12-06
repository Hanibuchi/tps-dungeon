using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.SceneManagement;

namespace TpsDungeon.Player
{
    /// <summary>
    /// 移動・視点・ジャンプ・ダッシュの入力の値。Starter Assets の StarterAssetsInputs と同じ役で、
    /// PlayerInput（SendMessages）から OnMove などを受け取る。読むのは先頭のキャラの <see cref="CharacterMotor"/>。
    /// パーティーの操作台（PlayerInput と同じ GameObject）に 1 つだけ付ける。キャラ側には付けない。
    /// GamePauser は名前で MoveInput などを呼んで、止める直前の値を離させる。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("TPS Dungeon/Character Input")]
    public sealed class CharacterInput : MonoBehaviour
    {
        [Header("入力の値")]
        public Vector2 move;
        public Vector2 look;
        public bool jump;
        public bool sprint;

        [Header("移動")]
        [Tooltip("スティックの倒し具合で歩く速さを変えるか。")]
        public bool analogMovement;

        [Header("カーソル")]
        [Tooltip("ウィンドウにフォーカスが戻ったらカーソルを固定するか。")]
        public bool cursorLocked = true;

        [Tooltip("マウスの動きで視点を回すか。")]
        public bool cursorInputForLook = true;

        [Tooltip("カメラの回転感度。")]
        public float lookSensitivity = 1f;

        [Tooltip("ダッシュのアクション名。押している間かどうかを毎フレーム読む。")]
        public string sprintActionName = "Sprint";

        private PlayerInput playerInput;
        private InputAction sprintAction;

        // カーソルを固定し直すと OS がカーソルを画面の中央へ戻し、その分（中央とマウスの位置の差）が最初のマウスの動きとして届いて
        // 視点が跳ぶ。読み込みでフレームが長く止まったあとも、たまった動きが一度に届く。そういうときは少しの間、視点の入力を捨てる。
        private const int SuppressLookFrames = 5;
        private const float DropFirstLookWindow = 1f;
        private const float StallSeconds = 0.25f;

        private int suppressLookUntilFrame = -1;
        private float dropFirstLookUntil = -1f;
        private CursorLockMode lastLockState;

        private void OnEnable()
        {
            lastLockState = Cursor.lockState;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDisable() => SceneManager.sceneLoaded -= OnSceneLoaded;

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode) => SuppressLook();

        /// <summary>
        /// しばらく視点の入力を捨てる（カーソルを固定し直したとき・読み込みのあと）。数フレームは全部捨て、そのあとも 1 秒以内に
        /// 最初に届いた動きを 1 回だけ捨てる（マウスをすぐ動かさないと、中央へ戻した分があとから届くため）。
        /// GamePauser・TitleScreen は名前で呼ぶ。
        /// </summary>
        public void SuppressLook()
        {
            look = Vector2.zero;
            suppressLookUntilFrame = Time.frameCount + SuppressLookFrames;
            dropFirstLookUntil = Time.unscaledTime + DropFirstLookWindow;
        }

        /// <summary>今の操作がキーボードとマウスか。マウスの視点移動は deltaTime を掛けないので、CharacterMotor が見る。</summary>
        public bool IsCurrentDeviceMouse
        {
            get
            {
                if (playerInput == null) playerInput = GetComponent<PlayerInput>();
                return playerInput != null && playerInput.currentControlScheme == "KeyboardMouse";
            }
        }

        public void OnMove(InputValue value) => MoveInput(value.Get<Vector2>());

        public void OnLook(InputValue value)
        {
            if (!cursorInputForLook) return;

            Vector2 delta = value.Get<Vector2>();
            if (Time.frameCount <= suppressLookUntilFrame)
            {
                look = Vector2.zero;
                return;
            }
            if (delta != Vector2.zero && Time.unscaledTime <= dropFirstLookUntil)
            {
                dropFirstLookUntil = -1f;
                look = Vector2.zero;
                return;
            }
            LookInput(delta);
        }

        public void OnJump(InputValue value) => JumpInput(value.isPressed);

        // ダッシュは押した・離したの知らせで覚えておくと、離した知らせを取りこぼしたとき（メニューや演出でマップが止まっている間に
        // 離したなど）に押していないのに走り、押すと歩く状態のまま残る。知らせは使わず、押しているかを毎フレーム読む。
        private void Update()
        {
            CursorLockMode lockState = Cursor.lockState;
            if (lockState == CursorLockMode.Locked && lastLockState != CursorLockMode.Locked) SuppressLook();
            else if (Time.unscaledDeltaTime > StallSeconds) SuppressLook();
            lastLockState = lockState;

            InputAction action = SprintAction;
            sprint = action != null && action.enabled && (TrustOsShift ? IsPressedWithOsShift(action) : action.IsPressed());
        }

        // macOS では、階の読み込みのようにフレームが長く止まると、Input System の Shift が押したまま離した扱いになり、
        // そのあとの押す・離すが逆に届き続ける（押すと歩き、離すと走る）。OS に今の修飾キーの状態を直接聞けば逆にならないので、
        // macOS ではダッシュの Shift だけそちらで見る。ほかのキーやパッドはそのまま読む。
#if UNITY_STANDALONE_OSX || UNITY_EDITOR_OSX
        [System.Runtime.InteropServices.DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
        private static extern ulong CGEventSourceFlagsState(int stateId);

        // kCGEventSourceStateCombinedSessionState と、左右の Shift の印（NX_DEVICELSHIFTKEYMASK / NX_DEVICERSHIFTKEYMASK）。
        private const int CombinedSessionState = 0;
        private const ulong LeftShiftMask = 0x2;
        private const ulong RightShiftMask = 0x4;

        private const bool TrustOsShift = true;

        private static bool OsShift(Key key)
        {
            ulong flags = CGEventSourceFlagsState(CombinedSessionState);
            return (flags & (key == Key.LeftShift ? LeftShiftMask : RightShiftMask)) != 0;
        }
#else
        private const bool TrustOsShift = false;

        private static bool OsShift(Key key) => false;
#endif

        private bool IsPressedWithOsShift(InputAction action)
        {
            foreach (InputControl control in action.controls)
            {
                bool pressed = control is KeyControl key && (key.keyCode == Key.LeftShift || key.keyCode == Key.RightShift)
                    ? OsShift(key.keyCode)
                    : control.IsPressed();
                if (pressed) return true;
            }
            return false;
        }

        // PlayerInput は OnEnable でアクションを用意し直すことがあるので、別のアセットのものになっていたら掴み直す。
        private InputAction SprintAction
        {
            get
            {
                if (playerInput == null) playerInput = GetComponent<PlayerInput>();
                InputActionAsset actions = playerInput != null ? playerInput.actions : null;
                if (actions == null) return null;
                if (sprintAction == null || sprintAction.actionMap?.asset != actions)
                {
                    sprintAction = actions.FindAction(sprintActionName);
                }
                return sprintAction;
            }
        }

        public void MoveInput(Vector2 newMoveDirection) => move = newMoveDirection;

        public void LookInput(Vector2 newLookDirection) => look = newLookDirection * lookSensitivity;

        public void JumpInput(bool newJumpState) => jump = newJumpState;

        public void SprintInput(bool newSprintState) => sprint = newSprintState;

        private void OnApplicationFocus(bool hasFocus)
        {
            SetCursorState(cursorLocked);
            if (hasFocus) SuppressLook();
        }

        private static void SetCursorState(bool locked) => Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
    }
}

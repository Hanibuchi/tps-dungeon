using TpsDungeon.Interaction;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace TpsDungeon.Menu.UI
{
    /// <summary>
    /// インタラクトで開く画面（店・倉庫・魂の強化）を、開いたのと同じインタラクトのキーで閉じるための窓口。
    /// 画面を開いている間はゲームを止めて UI のマップに切り替わるので、Player/Interact のアクションは止まっていて押しても立たない。
    /// そこで、アクションに割り当てたボタン（キー設定で変えた割り当ても）がそのフレームに押されたかを直接見る。
    /// </summary>
    public static class InteractCloseKey
    {
        public const string ActionName = "Player/Interact";

        /// <summary>インタラクトのアクション。無ければ null。</summary>
        public static InputAction Find(PlayerInput playerInput) =>
            playerInput != null && playerInput.actions != null ? playerInput.actions.FindAction(ActionName) : null;

        /// <summary>インタラクトのキーがこのフレームに押されたか。アクションが止まっていても、割り当てたボタンを見る。</summary>
        public static bool WasPressedThisFrame(InputAction action)
        {
            if (action == null) return false;
            if (action.enabled) return action.WasPressedThisFrame();
            foreach (InputControl control in action.controls)
            {
                if (control is ButtonControl button && button.wasPressedThisFrame) return true;
            }
            return false;
        }

        /// <summary>案内に出すキーの表記（E など）。</summary>
        public static string KeyText(InputAction action, string controlScheme) =>
            action != null ? InteractionPromptView.KeyCapText(PlayerInteractor.BindingDisplay(action, controlScheme)) : "?";
    }
}

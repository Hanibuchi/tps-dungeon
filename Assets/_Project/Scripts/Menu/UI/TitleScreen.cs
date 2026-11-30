using System.Collections;
using System.Collections.Generic;
using TpsDungeon.Audio.Data;
using TpsDungeon.Audio.Runtime;
using TpsDungeon.Audio.UI;
using TpsDungeon.Party;
using TpsDungeon.Player;
using TpsDungeon.UiKit;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using Cursor = UnityEngine.Cursor;

namespace TpsDungeon.Menu.UI
{
    /// <summary>
    /// 起動したときのタイトル画面。地上（Surface）に置き、1 起動に 1 回だけ出す（地上へ戻ってきたときや、はじめからやり直して読み直したときは出さない）。
    /// - 出している間はセーブの読み込みを待たせ（<see cref="BootGate"/>）、入力を UI のマップにしてカーソルを出し、ほかの画面（HUD など）を隠す。
    ///   背景は <see cref="TitleOrbitCamera"/>（地上の城を上空から回って撮る）。
    /// - はじめる：セーブが無ければそのまま始める。あれば確かめてから全部消し、パーティーごと地上を読み直して最初から。
    /// - 続きから：セーブがあるときだけ押せる。閉じて今までどおりセーブから戻す（階にいたなら暗転してそこへ）。
    /// - 設定：一時停止と同じ設定画面（<see cref="SettingsScreen"/>）。
    /// Title.uxml を差した UIDocument と同じ物に付ける。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(UIDocument))]
    [AddComponentMenu("TPS Dungeon/Title Screen")]
    public sealed class TitleScreen : MonoBehaviour
    {
        [SerializeField, Tooltip("背景を撮るカメラ。")]
        private TitleOrbitCamera orbit;

        [SerializeField, Tooltip("入力を受け取る PlayerInput。未設定ならシーンから探す。")]
        private PlayerInput playerInput;

        [SerializeField, Tooltip("操作の設定の窓口（設定画面が使う）。未設定ならシーンから探す。")]
        private PlayerControlSettings controls;

        [SerializeField, Tooltip("SE スライダーを動かしたときに鳴らす確認用の音。")]
        private AudioClip previewClip;

        [SerializeField, Tooltip("一つ戻るアクション（UI マップ側）。")]
        private string cancelActionName = "UI/Cancel";

        [SerializeField, Tooltip("ゲーム中に使うアクションマップ。")]
        private string gameplayMapName = "Player";

        [SerializeField, Tooltip("タイトルの間に使うアクションマップ。")]
        private string menuMapName = "UI";

        private enum Page
        {
            Menu,
            Confirm,
            Settings,
            Leaving,
        }

        private UIDocument document;
        private VisualElement root;
        private VisualElement logo;
        private VisualElement menuPanel;
        private VisualElement menuItems;
        private VisualElement scrim;
        private VisualElement confirmPanel;
        private VisualElement settingsPanel;
        private VisualElement blackout;
        private Button newGameButton;
        private Button continueButton;
        private SettingsScreen settings;
        private InputAction cancelAction;
        private Page page = Page.Menu;
        private bool showing;
        private readonly List<(UIDocument Document, StyleFloat Opacity)> hiddenDocuments = new List<(UIDocument, StyleFloat)>();

        private void Awake()
        {
            document = GetComponent<UIDocument>();
            if (BootGate.TitleShown)
            {
                // 地上へ戻ってきた・読み直した。もう出さない。
                gameObject.SetActive(false);
                return;
            }

            // GameFlow の Start より先に閉じる（Awake は全部 Start より先）。
            BootGate.TitleShown = true;
            BootGate.Held = true;
            showing = true;
        }

        private void OnEnable()
        {
            if (!showing) return;
            root = document.rootVisualElement;
            if (root == null) return;

            logo = root.Q<VisualElement>("title-logo");
            menuPanel = root.Q<VisualElement>("menu-panel");
            menuItems = root.Q<VisualElement>("menu-items");
            scrim = root.Q<VisualElement>("scrim");
            confirmPanel = root.Q<VisualElement>("confirm-panel");
            settingsPanel = root.Q<VisualElement>("settings-panel");
            blackout = root.Q<VisualElement>("blackout");
            newGameButton = root.Q<Button>("new-game-button");
            continueButton = root.Q<Button>("continue-button");

            if (newGameButton != null) newGameButton.clicked += OnNewGame;
            if (continueButton != null) continueButton.clicked += OnContinue;
            Button settingsButton = root.Q<Button>("settings-button");
            if (settingsButton != null) settingsButton.clicked += ShowSettings;
            Button confirmOk = root.Q<Button>("confirm-ok");
            if (confirmOk != null) confirmOk.clicked += OnConfirmNewGame;
            Button confirmCancel = root.Q<Button>("confirm-cancel");
            if (confirmCancel != null) confirmCancel.clicked += ShowMenu;
            UiSoundHooks.Silence(root.Q<Button>("back-button"));
            UiSoundHooks.Silence(confirmCancel);
            UiSoundHooks.Attach(root);

            UiTransitions.HideImmediately(scrim);
            UiTransitions.HideImmediately(confirmPanel);
            UiTransitions.HideImmediately(settingsPanel);
            UiTransitions.HideImmediately(blackout);
        }

        private void OnDisable()
        {
            // 出したまま消える（Play を止めたなど）ときも、待たせたままにしない。
            if (showing) BootGate.Held = false;
            settings?.Dispose();
            settings = null;
            if (root != null) UiSoundHooks.Detach(root);
        }

        private void Start()
        {
            if (!showing) return;

            if (playerInput == null) playerInput = FindAnyObjectByType<PlayerInput>();
            if (controls == null) controls = FindAnyObjectByType<PlayerControlSettings>();
            cancelAction = playerInput != null && playerInput.actions != null ? playerInput.actions.FindAction(cancelActionName) : null;

            settings = new SettingsScreen(settingsPanel ?? root, controls, previewClip);
            settings.BackRequested += ShowMenu;

            if (continueButton != null) continueButton.SetEnabled(SaveSlot.Exists);

            HoldGameplayInput();
            HideOtherDocuments();
            if (orbit != null) orbit.Show();

            UiTransitions.Show(logo);
            UiTransitions.Show(menuPanel);
            UiTransitions.Stagger(menuItems, 90, 500);
            FocusFirst();
        }

        private void Update()
        {
            if (!showing) return;

            // PlayerInput が後から元のマップへ戻すことがあるので、出している間は UI のマップに保つ。
            if (playerInput != null && page != Page.Leaving && playerInput.currentActionMap != null && playerInput.currentActionMap.name != menuMapName)
            {
                playerInput.SwitchCurrentActionMap(menuMapName);
            }

            if (cancelAction == null || !cancelAction.WasPressedThisFrame()) return;
            if (settings != null && settings.IsBusy) return;
            if (page == Page.Settings || page == Page.Confirm) ShowMenu();
        }

        private void LateUpdate()
        {
            // Starter Assets はウィンドウにフォーカスが戻るとカーソルを固定し直すので、出している間は外し続ける。
            if (showing && page != Page.Leaving && Cursor.lockState != CursorLockMode.None) UnlockCursor();
        }

        private void OnNewGame()
        {
            if (page != Page.Menu) return;
            if (SaveSlot.Exists) ShowConfirm();
            else Leave();
        }

        private void OnContinue()
        {
            if (page != Page.Menu || !SaveSlot.Exists) return;
            Leave();
        }

        private void OnConfirmNewGame()
        {
            if (page != Page.Confirm) return;
            page = Page.Leaving;
            GameAudio.Instance?.PlayUi(UiSound.Close);
            StartCoroutine(RestartFresh());
        }

        /// <summary>
        /// セーブを全部消して、パーティーごと地上を読み直す。読み込み済みのレベルや持ち物を捨てるため。
        /// パーティー（GameFlow の子）を先に消してから消す（消したあとにフォーカスを失った知らせで古い値を書き戻さないように）。
        /// </summary>
        private IEnumerator RestartFresh()
        {
            UiTransitions.Show(blackout);
            yield return new WaitForSecondsRealtime(UiTransitions.LongestTransitionMs(blackout) / 1000f + 0.05f);

            if (GameFlow.Instance != null) Destroy(GameFlow.Instance.gameObject);
            yield return null;

            SaveSlot.DeleteAll();
            showing = false;
            BootGate.Held = false;
            SceneManager.LoadScene(gameObject.scene.name);
        }

        /// <summary>閉じてゲームを始める（セーブがあれば戻す）。</summary>
        private void Leave()
        {
            page = Page.Leaving;
            GameAudio.Instance?.PlayUi(UiSound.Close);
            UiTransitions.ClearStagger(menuItems);
            root.AddToClassList("is-leaving");
            if (orbit != null) orbit.Hide();
            ReleaseGameplayInput();
            RestoreOtherDocuments();
            BootGate.Held = false;

            root.schedule.Execute(() =>
            {
                root.style.display = DisplayStyle.None;
                showing = false;
                enabled = false;
            }).StartingIn(UiTransitions.LongestTransitionMs(root) + 20);
        }

        private void ShowMenu()
        {
            if (page == Page.Leaving) return;
            Page previous = page;
            page = Page.Menu;
            if (previous == Page.Settings) settings?.Hide();
            GameAudio.Instance?.PlayUi(UiSound.Back);

            UiTransitions.Hide(confirmPanel);
            UiTransitions.Hide(settingsPanel);
            UiTransitions.Hide(scrim);
            UiTransitions.Show(menuPanel);
            UiTransitions.Show(logo);
            FocusFirst();
        }

        private void ShowConfirm()
        {
            page = Page.Confirm;
            GameAudio.Instance?.PlayUi(UiSound.Open);
            UiTransitions.Show(scrim);
            UiTransitions.Show(confirmPanel);
            root.Q<Button>("confirm-cancel")?.Focus();
        }

        private void ShowSettings()
        {
            if (page != Page.Menu) return;
            page = Page.Settings;
            UiTransitions.ClearStagger(menuItems);
            UiTransitions.Hide(menuPanel);
            UiTransitions.Hide(logo);
            UiTransitions.Show(scrim);
            UiTransitions.Show(settingsPanel);
            settings?.Show();
        }

        private void FocusFirst()
        {
            if (continueButton != null && continueButton.enabledSelf) continueButton.Focus();
            else newGameButton?.Focus();
        }

        /// <summary>移動・視点などの入力を止め、カーソルを出す。</summary>
        private void HoldGameplayInput()
        {
            if (playerInput != null)
            {
                playerInput.SwitchCurrentActionMap(menuMapName);
                // マップを切り替えても直前の値が残ることがあるので離させる（GamePauser と同じ。Starter Assets には依存しない）。
                GameObject target = playerInput.gameObject;
                target.SendMessage("MoveInput", Vector2.zero, SendMessageOptions.DontRequireReceiver);
                target.SendMessage("LookInput", Vector2.zero, SendMessageOptions.DontRequireReceiver);
                target.SendMessage("JumpInput", false, SendMessageOptions.DontRequireReceiver);
                target.SendMessage("SprintInput", false, SendMessageOptions.DontRequireReceiver);
            }
            UnlockCursor();
        }

        private void ReleaseGameplayInput()
        {
            controls?.Flush();
            GameAudio.Instance?.Volumes?.Flush();
            if (playerInput != null) playerInput.SwitchCurrentActionMap(gameplayMapName);
            Cursor.lockState = CursorLockMode.Locked;
        }

        /// <summary>ほかの画面（HUD・地図・案内など）を見えなくする。閉じるときに元の濃さへ戻す。</summary>
        private void HideOtherDocuments()
        {
            hiddenDocuments.Clear();
            foreach (UIDocument other in FindObjectsByType<UIDocument>(FindObjectsSortMode.None))
            {
                if (other == document || other.rootVisualElement == null) continue;
                hiddenDocuments.Add((other, other.rootVisualElement.style.opacity));
                other.rootVisualElement.style.opacity = 0f;
            }
        }

        private void RestoreOtherDocuments()
        {
            foreach ((UIDocument other, StyleFloat opacity) in hiddenDocuments)
            {
                if (other != null && other.rootVisualElement != null) other.rootVisualElement.style.opacity = opacity;
            }
            hiddenDocuments.Clear();
        }

        private static void UnlockCursor()
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }
    }
}

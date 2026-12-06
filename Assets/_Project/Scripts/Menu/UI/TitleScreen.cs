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
using UnityEngine.Serialization;
using UnityEngine.UIElements;
using Cursor = UnityEngine.Cursor;

namespace TpsDungeon.Menu.UI
{
    /// <summary>
    /// 起動したときのタイトル画面。地上（Surface）に置き、起動時と一時停止の「タイトルに戻る」のあとに出す（ふつうに地上へ戻ってきたときは出さない）。
    /// - 出している間はセーブの読み込みを待たせ（<see cref="BootGate"/>）、入力を UI のマップにしてカーソルを出し、ほかの画面（HUD など）とパーティーを隠す。
    ///   背景は <see cref="TitleCamera"/>（地上の城を正面の上空から撮る）。
    /// - はじめる：セーブが無ければそのまま始める。あれば確かめてから全部消し、パーティーごと地上を読み直して最初から。
    /// - 続きから：セーブがあるときだけ押せる。閉じて今までどおりセーブから戻す（階にいたなら暗いままそこへ）。
    /// - 設定：一時停止と同じ設定画面（<see cref="SettingsScreen"/>）。
    /// 閉じるときは暗転し、その裏でカメラの切り替え（ブレンドなし）・HUD とパーティーの表示・セーブの戻しを済ませてから明ける。
    /// Title.uxml を差した UIDocument と同じ物に付ける。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(UIDocument))]
    [AddComponentMenu("TPS Dungeon/Title Screen")]
    public sealed class TitleScreen : MonoBehaviour
    {
        [SerializeField, FormerlySerializedAs("orbit"), Tooltip("背景を撮るカメラ。")]
        private TitleCamera titleCamera;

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

        [SerializeField, Min(0f), Tooltip("暗転が明けてから、閉じきるまでに待つ秒数の上限（セーブの戻しが終わるのを待つ）。")]
        private float bootWaitTimeout = 5f;

        private enum Page
        {
            Menu,
            Confirm,
            Settings,
            Leaving,
        }

        // 「はじめる」で読み直した地上では、メニューは出さずに暗転から明けるだけにする。
        private static bool revealOnNextLoad;

        private UIDocument document;
        private VisualElement root;
        private VisualElement stage;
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
        private bool revealOnly;
        private readonly List<(UIDocument Document, StyleFloat Opacity)> hiddenDocuments = new List<(UIDocument, StyleFloat)>();
        private readonly List<Renderer> hiddenRenderers = new List<Renderer>();

        private void Awake()
        {
            document = GetComponent<UIDocument>();
            if (BootGate.TitleShown)
            {
                if (revealOnNextLoad)
                {
                    revealOnNextLoad = false;
                    revealOnly = true;
                    return;
                }

                // ふつうに地上へ戻ってきた。もう出さない。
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
            if (!showing && !revealOnly) return;
            root = document.rootVisualElement;
            if (root == null) return;

            stage = root.Q<VisualElement>("title-stage");
            logo = root.Q<VisualElement>("title-logo");
            menuPanel = root.Q<VisualElement>("menu-panel");
            menuItems = root.Q<VisualElement>("menu-items");
            scrim = root.Q<VisualElement>("scrim");
            confirmPanel = root.Q<VisualElement>("confirm-panel");
            settingsPanel = root.Q<VisualElement>("settings-panel");
            blackout = root.Q<VisualElement>("blackout");
            newGameButton = root.Q<Button>("new-game-button");
            continueButton = root.Q<Button>("continue-button");

            UiTransitions.HideImmediately(scrim);
            UiTransitions.HideImmediately(confirmPanel);
            UiTransitions.HideImmediately(settingsPanel);
            // 黒から明けて始める（タイトルに戻ってきた暗転・はじめからの読み直しから続けて）。
            blackout.style.display = DisplayStyle.Flex;
            blackout.AddToClassList(UiTransitions.ShownClass);

            if (revealOnly)
            {
                stage.style.display = DisplayStyle.None;
                return;
            }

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

            // 選んでいる表示（フォーカス）をポインタに付いてこさせる。ホバーとフォーカスが別の項目に分かれて 2 つ光らないように。
            root.Query<Button>().ForEach(button => button.RegisterCallback<PointerEnterEvent>(_ =>
            {
                if (button.enabledInHierarchy) button.Focus();
            }));
        }

        private void OnDisable()
        {
            // 出したまま消える（Play を止めたなど）ときも、待たせたままにしない。
            if (showing) BootGate.Held = false;
            settings?.Dispose();
            settings = null;
            if (root != null && !revealOnly) UiSoundHooks.Detach(root);
        }

        private void Start()
        {
            if (revealOnly)
            {
                StartCoroutine(Reveal());
                return;
            }
            if (!showing) return;

            if (playerInput == null) playerInput = FindAnyObjectByType<PlayerInput>();
            if (controls == null) controls = FindAnyObjectByType<PlayerControlSettings>();
            cancelAction = playerInput != null && playerInput.actions != null ? playerInput.actions.FindAction(cancelActionName) : null;

            settings = new SettingsScreen(settingsPanel ?? root, controls, previewClip);
            settings.BackRequested += ShowMenu;

            if (continueButton != null) continueButton.SetEnabled(SaveSlot.Exists);

            HoldGameplayInput();
            HideOtherDocuments();
            HideParty();
            if (titleCamera != null) titleCamera.Show();

            UiTransitions.Hide(blackout);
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
            if (!showing || page == Page.Leaving) return;
            // Starter Assets はウィンドウにフォーカスが戻るとカーソルを固定し直すので、出している間は外し続ける。
            if (Cursor.lockState != CursorLockMode.None) UnlockCursor();
            // 出したあとに持たせた武器なども消す。
            HideParty();
        }

        private void OnNewGame()
        {
            if (page != Page.Menu) return;
            if (SaveSlot.Exists) ShowConfirm();
            else StartCoroutine(Leave());
        }

        private void OnContinue()
        {
            if (page != Page.Menu || !SaveSlot.Exists) return;
            StartCoroutine(Leave());
        }

        private void OnConfirmNewGame()
        {
            if (page != Page.Confirm) return;
            StartCoroutine(RestartFresh());
        }

        /// <summary>
        /// セーブを全部消して、パーティーごと地上を読み直す。読み込み済みのレベルや持ち物を捨てるため。
        /// パーティー（GameFlow の子）を先に消してから消す（消したあとにフォーカスを失った知らせで古い値を書き戻さないように）。
        /// 読み直した地上ではメニューを出さず、暗転から明けるだけ。
        /// </summary>
        private IEnumerator RestartFresh()
        {
            page = Page.Leaving;
            GameAudio.Instance?.PlayUi(UiSound.Close);
            yield return FadeToBlack();

            if (GameFlow.Instance != null) Destroy(GameFlow.Instance.gameObject);
            yield return null;

            SaveSlot.DeleteAll();
            showing = false;
            BootGate.Held = false;
            revealOnNextLoad = true;
            SceneManager.LoadScene(gameObject.scene.name);
        }

        /// <summary>
        /// 閉じてゲームを始める（セーブがあれば戻す）。暗転してから、その裏でカメラ・HUD・パーティー・入力を戻し、セーブの戻しを待つ。
        /// 階へ移るなら GameFlow の暗転が黒いまま引き継ぐ。地上で始めるならここで明ける。
        /// </summary>
        private IEnumerator Leave()
        {
            page = Page.Leaving;
            GameAudio.Instance?.PlayUi(UiSound.Close);
            UiTransitions.ClearStagger(menuItems);
            yield return FadeToBlack();

            stage.style.display = DisplayStyle.None;
            if (titleCamera != null) titleCamera.Hide();
            ShowParty();
            RestoreOtherDocuments();
            ReleaseGameplayInput();
            BootGate.Held = false;

            // セーブを戻し終える（階へ移るなら移り始める）まで黒いまま待つ。
            float until = Time.unscaledTime + bootWaitTimeout;
            GameFlow flow = GameFlow.Instance;
            while (flow != null && flow.IsBooting && Time.unscaledTime < until) yield return null;
            // カメラの切り替えが描かれるまで 1 コマ待つ。
            yield return null;
            showing = false;

            if (flow != null && flow.IsTraveling)
            {
                // GameFlow の暗転が黒いので、こちらは黙って消える。
                Close();
                yield break;
            }

            UiTransitions.Hide(blackout, Close);
        }

        /// <summary>はじめからやり直して読み直した地上で、暗転から明ける。</summary>
        private IEnumerator Reveal()
        {
            // GameFlow がパーティーを並べ終えるまで待つ。
            yield return null;
            GameFlow flow = GameFlow.Instance;
            float until = Time.unscaledTime + bootWaitTimeout;
            while (flow != null && flow.IsBooting && Time.unscaledTime < until) yield return null;
            yield return null;
            // タイトルで外したカーソルは読み直しても外れたままなので、ここで固定する（Leave の ReleaseGameplayInput と同じ）。
            LockCursor();
            UiTransitions.Hide(blackout, Close);
        }

        private IEnumerator FadeToBlack()
        {
            UiTransitions.Show(blackout);
            yield return new WaitForSecondsRealtime(UiTransitions.LongestTransitionMs(blackout) / 1000f + 0.05f);
        }

        private void Close()
        {
            if (root != null) root.style.display = DisplayStyle.None;
            enabled = false;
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
            LockCursor();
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

        /// <summary>
        /// パーティー一行（GameFlow の子）の見える物を消す。城の正面に立っていて背景に写るので。閉じるときに戻す。
        /// あとから持たせた武器なども消すよう、出している間は毎フレーム呼ぶ（消した物は覚えておき、足していく）。
        /// </summary>
        private void HideParty()
        {
            GameFlow flow = GameFlow.Instance;
            if (flow == null) return;
            foreach (Renderer renderer in flow.GetComponentsInChildren<Renderer>())
            {
                if (!renderer.enabled) continue;
                renderer.enabled = false;
                hiddenRenderers.Add(renderer);
            }
        }

        private void ShowParty()
        {
            foreach (Renderer renderer in hiddenRenderers)
            {
                if (renderer != null) renderer.enabled = true;
            }
            hiddenRenderers.Clear();
        }

        private void LockCursor()
        {
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
            // 固定し直すとカーソルが中央へ戻り、その分が視点の動きとして届くので、しばらく捨てさせる（GamePauser と同じ）。
            if (playerInput != null) playerInput.gameObject.SendMessage("SuppressLook", SendMessageOptions.DontRequireReceiver);
        }

        private static void UnlockCursor()
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => revealOnNextLoad = false;
    }
}

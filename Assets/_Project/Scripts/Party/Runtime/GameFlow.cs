using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using TpsDungeon.Audio.Runtime;
using TpsDungeon.Items;
using TpsDungeon.Map.Runtime;
using TpsDungeon.Progression;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace TpsDungeon.Party
{
    /// <summary>
    /// パーティーを抱えてシーンをまたぐ。地上（Surface）のパーティー一式（操作台・仲間・カメラ）をまとめた親に付ける。
    /// - 最初の 1 つは DontDestroyOnLoad で残り、門や階段の頼み（<see cref="SceneTravel"/>）を受けてシーンを読み込む。
    /// - 読み込んだシーンにあるカメラは止め（こちらのカメラで見る）、階なら NavMesh を焼く役（<see cref="FloorNavMesh"/>）を付け、スポーン地点（<see cref="PlayerSpawnPoint"/>）ができたら先頭をそこへ移して並び直す。
    ///   階のスポーン地点は生成（FloorBootstrap.Start）のあとにできるので、しばらく待つ。
    /// - 移るときは音を鳴らして暗転し、読み込んだシーンで先頭を並べ終えたら明転する（<see cref="ScreenFade"/>）。
    /// - 全員が倒れたら全滅の演出（<see cref="WipeSequence"/>）を回してから死後の場所（Afterlife）へ送り、全快にする（そこで魂の姿で歩き、転生の渦から地上へ戻る）。
    ///   送る暗転の間に、操作していたメンバー 1 人のレベルをソウルに変え、全員を Lv1 に戻す（<see cref="SoulUpgradeWorld.Harvest"/>）。
    /// - 転生の渦に入って白く飛んだら、持ち越せる数（魂の強化）があれば持ち越す武器を選ばせ（<see cref="CarryOverPicker"/>）、ほかの持ち物を手放す。
    /// - 魂の強化をゲームに当てるのは <see cref="SoulUpgradeWorld"/>（自分の GameObject に付ける）。
    /// - 全滅から死後の場所に着いたときは、明転の代わりに目を覚ます演出（<see cref="WakeSequence"/>。瞬きしながら視界がはっきりしてくる）を回す。
    /// - 死後の場所から地上へ戻る（転生する）ときは、暗転の代わりに転生の演出（<see cref="RebirthSequence"/>。渦に吸い込まれて白く飛び、白い光の中で目覚める）を回す。
    /// - 倒れた人を残して別のシーンへ移るときは、その人をそこに置いていく（次のシーンには出さない。転生で全快にするとき戻る）。
    /// - 地上へ戻ったとき、シーンに置いてある 2 つ目は、子が起きる前に自分ごと消える（実行順を一番先にしてある）。
    /// - オートセーブ（<see cref="GameSave"/>）を付け、シーンに着くたびと全滅の演出の始まりに書かせる。地上で起動したら（タイトル画面が出ていれば閉じるのを <see cref="BootGate"/> で待って）、セーブの並び・持ち物を戻して居場所へ移る（階ならその階の入口から）。
    /// </summary>
    [DefaultExecutionOrder(-10000)]
    [DisallowMultipleComponent]
    [AddComponentMenu("TPS Dungeon/Game Flow")]
    public sealed class GameFlow : MonoBehaviour
    {
        [SerializeField, Tooltip("抱えるパーティー。未設定なら子から探す。")]
        private Party party;

        [SerializeField, Tooltip("全員が倒れたときに流す曲。")]
        private AudioClip deathBgm;

        [SerializeField, Tooltip("転生の渦に入ったときに鳴らす音。")]
        private AudioClip rebirthSound;

        [SerializeField, Min(0f), Tooltip("読み込んだシーンにスポーン地点ができるのを待つ秒数。過ぎたらその場のまま並び直す。")]
        private float spawnWaitTimeout = 5f;

        [Header("移るときの演出")]
        [SerializeField, Tooltip("シーンを移るときに鳴らす音（暗転し始めに 1 回）。")]
        private AudioClip travelSound;

        [SerializeField, Range(0f, 1f), Tooltip("移るときの音の大きさ。")]
        private float travelSoundVolume = 0.8f;

        [SerializeField, Min(0f), Tooltip("暗転にかける秒数。暗転と明転を合わせて移るときの演出の長さになる。")]
        private float fadeOutSeconds = 0.75f;

        [SerializeField, Min(0f), Tooltip("着いたシーンで先頭を並べ終えてから明転にかける秒数。")]
        private float fadeInSeconds = 0.75f;

        [SerializeField, Min(0f), Tooltip("暗転の間にヒントを出してから明けるまでの秒数（クリックでヒントを替えても延びない）。この間は明転せず、ゲームを止めておく。")]
        private float tipMinSeconds = 3f;

        private ScreenFade fade;
        private LoadingTips tips;

        private Action<string> travelHandler;
        private bool traveling;
        private WipeSequence wipe;
        private bool wiping;
        private WakeSequence wake;
        private bool wakeOnArrival;
        private RebirthSequence rebirth;
        private bool rebirthOnArrival;
        private SoulUpgradeWorld soulUpgrades;
        private GameSave save;
        private RunSaveData bootSave;
        private bool bootedOnSurface;
        private bool restoring;
        private bool quietLeave;

        /// <summary>転生で持ち越す武器を選ばせる画面。画面の側が自分を入れる。無ければ選ばせずに全部手放す。</summary>
        public static ICarryOverPicker CarryOverPicker { get; set; }

        /// <summary>今シーンをまたいで残っているもの。地上を通らずに始めたシーンでは null。</summary>
        public static GameFlow Instance { get; private set; }

        /// <summary>シーンを移っている途中か（読み込みからスポーン地点へ並べ終えるまで）。</summary>
        public bool IsTraveling => traveling;

        /// <summary>起動したときのセーブの戻しの途中か（タイトル画面を閉じるのを待っている間も含む）。戻し終えるか、階へ移り始めたら false。</summary>
        public bool IsBooting => restoring;

        /// <summary>オートセーブ。店の画面が売り買いのあとに書かせる。</summary>
        public GameSave Save => save;

        /// <summary>移る暗転の間のヒントを出しているか（この間は時間を止めている。ポーズやメニューを開かせない）。</summary>
        public bool IsShowingTips => tips != null && tips.IsShowing;

        /// <summary>全滅の演出の途中か（全員が倒れてから、死後の場所へ移る暗転まで）。この間はポーズやメニューを開かせない。</summary>
        public bool IsWiping => wiping || (wipe != null && wipe.IsPlaying);

        /// <summary>全滅の演出。</summary>
        public WipeSequence Wipe => wipe;

        /// <summary>
        /// 階を作る側（Map）は魂の強化もパーティーも知らないので、倉庫を開放してあるか（倉庫兼銀行の部屋を出すか）と、
        /// 先頭を跳ばす処理（階のデバッグで店の前へ行く）をここから渡す。
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void ConnectDungeonShops()
        {
            DungeonShops.BankUnlocked = () => MetaUpgrades.BankSlots > 0;
            DungeonShops.MoveLeader = at =>
            {
                Party party = Party.Current;
                if (party == null || at == null) return;
                party.PlaceLeaderAt(at);
                party.Regroup();
            };
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                // 地上へ戻ってきたときの、シーンに置いてある方。子（操作台・仲間）が起きる前に止めて消す。
                gameObject.SetActive(false);
                Destroy(gameObject);
                return;
            }

            Instance = this;
            if (party == null) party = GetComponentInChildren<Party>(true);
            travelHandler = sceneName => Travel(sceneName);
            fade = ScreenFade.Create(transform);
            tips = LoadingTips.Create(transform);
            wipe = WipeSequence.Create(transform);
            wipe.DeathBgm = deathBgm;
            wake = WakeSequence.Create(transform);
            rebirth = RebirthSequence.Create(transform);
            rebirth.DiveSound = rebirthSound;
            soulUpgrades = gameObject.AddComponent<SoulUpgradeWorld>();
            soulUpgrades.Party = party;

            // セーブは地上で始めたときだけ（確認用のシーンから始めた状態で上書きしないように）。
            save = gameObject.AddComponent<GameSave>();
            save.Initialize(this, party, soulUpgrades);
            // 自分の置いてあるシーンで見る（読み込みの途中ではアクティブシーンがまだ前のシーンのことがあるので）。
            bootedOnSurface = gameObject.scene.name == SceneTravel.SurfaceScene;
            save.enabled = bootedOnSurface;
            // タイトル画面が出ている間（BootGate）は、セーブを戻すのを Start で待つ。
            restoring = bootedOnSurface;

            DontDestroyOnLoad(gameObject);
        }

        /// <summary>
        /// 起動したときにセーブから戻す。PartyProgression のレベル・HP と、SoulUpgradeWorld の人数・バッグの枠が当たってから（1 フレーム待つ）。
        /// 並びと持ち物を戻し、居場所が地上でなければそこへ移る（階ならその階の入口から）。全滅の途中で閉じていたら全滅として死後の場所へ。
        /// セーブが無くても、書いてよくなるのは 1 フレーム後（PartyProgression の読み込みより先に、フォーカスを失った知らせで Lv1 を書かないように）。
        /// </summary>
        private IEnumerator Start()
        {
            yield return null;
            while (BootGate.Held) yield return null;
            // チュートリアルの武器と敵を出すのは、新しく始めて道の南端に立った回だけ（下の PlaceAtTutorialStart）。
            TutorialRun.End();

            if (bootedOnSurface && RunSaveStore.TryLoad(out bootSave))
            {
                // 地上以外から再開するなら、地上がちらっと見えないよう暗いまま移る（タイトル画面は暗転してから閉じる）。
                if (bootSave.wipePending || ResumeScene(bootSave) != null) yield return fade.FadeTo(1f, 0f);
            }

            if (bootSave == null)
            {
                restoring = false;
                save.Ready = true;
                // 地上で新しく始めたら、南のチュートリアルの道の端から。
                if (bootedOnSurface) PlaceAtTutorialStart();
                yield break;
            }

            RunSaveData data = bootSave;
            bootSave = null;
            save.Restore(data);
            save.Ready = true;
            restoring = false;

            if (data.wipePending || IsWiped())
            {
                quietLeave = true;
                Travel(SceneTravel.AfterlifeScene, revive: true);
                yield break;
            }

            string scene = ResumeScene(data);
            if (scene == null)
            {
                party.LeaveDownedBehind();
                if (fade != null && fade.Alpha > 0f) yield return fade.FadeTo(0f, fadeInSeconds);
                yield break;
            }

            if (data.Floor.HasValue)
            {
                DungeonProgress.Pending = data.Floor;
                DungeonProgress.PendingFromAbove = false;
            }
            quietLeave = true;
            Travel(scene);
        }

        /// <summary>
        /// パーティーをチュートリアルの道の南端（PointId が <see cref="PlayerSpawnPoint.TutorialStart"/> のスポーン地点）に並べる。
        /// その地点が無ければ（道をまだ足していないシーン）シーンに置いた位置のまま。
        /// </summary>
        private void PlaceAtTutorialStart()
        {
            if (party == null) return;
            // 自分は Awake で DontDestroyOnLoad へ移っているので、地上のシーンから探す。
            PlayerSpawnPoint start = PlayerSpawnPoint.In(SceneManager.GetSceneByName(SceneTravel.SurfaceScene), PlayerSpawnPoint.TutorialStart);
            if (start == null || start.PointId != PlayerSpawnPoint.TutorialStart) return;

            TutorialRun.Begin();
            party.PlaceLeaderAt(start.transform);
            foreach (CinemachineCamera camera in GetComponentsInChildren<CinemachineCamera>(true)) camera.PreviousStateIsValid = false;
            party.Regroup();
        }

        /// <summary>
        /// タイトル画面へ戻る（一時停止の「タイトルに戻る」）。今の状態を書き、暗転してからパーティーごと消して地上を読み直す。
        /// 読み直した地上ではタイトル画面がもう一度出る（<see cref="BootGate.TitleShown"/> を戻す）。
        /// onBlack は暗くなりきってから、消す前に呼ぶ（止めていたゲームを戻すなど）。移っている途中・全滅の途中は何もせず false。
        /// </summary>
        /// <returns>始めたか（始めなかったら onBlack は呼ばない）。</returns>
        public bool ReturnToTitle(Action onBlack = null)
        {
            if (traveling || restoring || IsWiping) return false;
            StartCoroutine(ReturnToTitleRoutine(onBlack));
            return true;
        }

        private IEnumerator ReturnToTitleRoutine(Action onBlack)
        {
            save.SaveNow();
            PartyProgression.Current?.Save();
            traveling = true;
            SceneTravel.Traveling = true;
            yield return fade.FadeTo(1f, fadeOutSeconds);
            onBlack?.Invoke();

            // 暗転の板だけ残し、読み直した地上が描かれるまで黒いままにする（パーティーと一緒にカメラも消えるので）。
            GameObject blackout = fade.gameObject;
            blackout.transform.SetParent(null, false);
            DontDestroyOnLoad(blackout);
            UnityEngine.Events.UnityAction<Scene, LoadSceneMode> onLoaded = null;
            onLoaded = (_, _) =>
            {
                SceneManager.sceneLoaded -= onLoaded;
                Destroy(blackout, 0.1f);
            };
            SceneManager.sceneLoaded += onLoaded;

            BootGate.TitleShown = false;
            Destroy(gameObject);
            SceneManager.LoadScene(SceneTravel.SurfaceScene);
        }

        /// <summary>セーブの居場所が地上以外で、読み込めるシーンならその名前。地上か、読み込めなければ null。</summary>
        private static string ResumeScene(RunSaveData data)
        {
            string scene = data.scene;
            if (string.IsNullOrEmpty(scene) || scene == SceneTravel.SurfaceScene) return null;
            if (Application.CanStreamedLevelBeLoaded(scene)) return scene;
            Debug.LogWarning($"セーブの居場所 {scene} はビルドに入っていないので、地上から始める");
            return null;
        }

        private void OnEnable()
        {
            if (Instance != this) return;
            SceneTravel.Handler = travelHandler;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDisable()
        {
            if (Instance != this) return;
            if (SceneTravel.Handler == travelHandler) SceneTravel.Handler = null;
            SceneManager.sceneLoaded -= OnSceneLoaded;
        }

        private void OnDestroy()
        {
            if (Instance != this) return;
            Instance = null;
            CarryOverPicker = null;
            SceneTravel.Traveling = false;
        }

        private void Update()
        {
            if (traveling || restoring || party == null) return;

            if (wiping || !IsWiped()) return;
            StartCoroutine(PlayWipe());
        }

        /// <summary>全滅の演出を回してから死後の場所へ送る。演出は暗転し終えたところで元へ戻す（<see cref="LeaveFor"/>）。</summary>
        private IEnumerator PlayWipe()
        {
            wiping = true;
            // 演出の途中で閉じても、次に始めたら全滅として扱う。
            save.WipePending = true;
            save.SaveNow();
            FirstTouches.Touch(FirstTouches.Death);
            if (wipe != null) yield return wipe.Play(party.Leader);
            wiping = false;
            Travel(SceneTravel.AfterlifeScene, revive: true);
        }

        /// <summary>sceneName へ移る。revive なら読み込む前（暗転の間）に全員を全快にして起こす。移っている途中なら何もしない。</summary>
        public void Travel(string sceneName, bool revive = false)
        {
            if (traveling || string.IsNullOrEmpty(sceneName)) return;

            traveling = true;
            SceneTravel.Traveling = true;
            wakeOnArrival = revive;
            rebirthOnArrival = IsRebirth(sceneName);
            StartCoroutine(LeaveFor(sceneName, revive));
        }

        /// <summary>死後の場所から地上へ戻る（転生の渦に入った）か。</summary>
        private static bool IsRebirth(string sceneName) =>
            sceneName == SceneTravel.SurfaceScene && SceneManager.GetActiveScene().name == SceneTravel.AfterlifeScene;

        /// <summary>音を鳴らして暗転してから読み込む。明転は着いたシーンで並べ終えてから（<see cref="Arrive"/>）。転生のときは白く飛ばしてから、その裏で暗転する。</summary>
        private IEnumerator LeaveFor(string sceneName, bool revive)
        {
            if (rebirthOnArrival && rebirth != null)
            {
                yield return rebirth.Leave();
                yield return LeaveItemsBehind();
                // 生まれ直す。仲間も全員 Lv1・HP 満タンから（置いていかれていた・隠れていた仲間も）。
                if (soulUpgrades != null) soulUpgrades.ResetForRebirth();
                if (fade != null) yield return fade.FadeTo(1f, 0f);
            }
            else
            {
                // 起動してセーブの居場所へ移るときは鳴らさない。
                if (travelSound != null && !quietLeave) GameAudio.Instance?.PlaySe(travelSound, travelSoundVolume);
                // 行き先（店・死後の場所・階）に初めて行くなら、その場所のヒントを出す。
                if (!quietLeave) FirstTouches.Touch(FirstTouches.Place(sceneName));
                if (fade != null) yield return fade.FadeTo(1f, fadeOutSeconds);
                // 暗転し終えたらヒントを出す（起動してセーブの居場所へ移るときは出さない）。ヒントの画面は黒い背景ごと出すので、暗転の板は外す。
                if (!quietLeave && tips != null && tips.Begin(tipMinSeconds) && fade != null) yield return fade.FadeTo(0f, 0f);
            }
            quietLeave = false;
            if (wipe != null) wipe.Restore();
            if (wake != null && wake.IsPlaying) wake.Finish();

            // 起こすのは読み込む前（暗転の間）。着いたシーンの魂の姿（SoulForm）は読み込んだ時点で攻撃の部品を止めるので、
            // そのあとに起こすと止めた部品がまた動いてしまう。
            if (party != null)
            {
                // 全滅して死後の場所へ。操作していたメンバーのレベルをソウルに変えて、全員 Lv1 に戻す（起こす前に。戻すと HP も満タンになる）。
                bool harvest = revive && sceneName == SceneTravel.AfterlifeScene;
                if (harvest) SoulUpgradeWorld.Harvest(party);
                if (revive) party.ReviveAll();
                else party.LeaveDownedBehind();

                // ソウルに変えたので、もう全滅の途中ではない。移っている途中でも、死後の場所に居るものとしてすぐ書く（閉じてもう一度ソウルにしないように）。
                if (harvest)
                {
                    save.WipePending = false;
                    save.SaveAt(SceneTravel.AfterlifeScene);
                }
            }
            SceneTravel.Load(sceneName);
        }

        /// <summary>
        /// 転生で持ち物を手放す。持ち越せる数があって持ち物があれば、選ぶ画面を出して決めるのを待つ。
        /// 選ぶ画面は UI Toolkit なので、その間は白い幕（uGUI）を隠し、画面が自分の白から出て白へ戻す。
        /// </summary>
        private IEnumerator LeaveItemsBehind()
        {
            var keep = new HashSet<ItemInstance>();
            int limit = MetaUpgrades.CarryOverLimit;
            if (limit > 0 && CarryOverPicker != null && HasAnyItem())
            {
                rebirth.WhiteVisible = false;
                yield return CarryOverPicker.Pick(party, limit, keep);
                rebirth.WhiteVisible = true;
            }
            if (soulUpgrades != null) soulUpgrades.DiscardItems(keep);
        }

        private bool HasAnyItem()
        {
            if (party == null) return false;
            if (HasItem(party.Bag)) return true;
            foreach (PartyMember member in party.Members)
            {
                if (member != null && member.Inventory != null && HasItem(member.Inventory.Inventory)) return true;
            }
            return false;
        }

        private static bool HasItem(Inventory items)
        {
            if (items == null) return false;
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i] != null) return true;
            }
            return false;
        }

        private bool IsWiped()
        {
            var members = party.Members;
            if (members.Count == 0) return false;
            return members.All(m => m == null || m.Health == null || m.Health.IsDead);
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode != LoadSceneMode.Single) return;

            DisableSceneCameras(scene);
            EnsureFloorNavMesh(scene);
            // 階へ入ったら、地上へ戻ったときの武器屋の品は並べ直す（店と地上を行き来しただけでは変えない）。
            if (!SceneTravel.IsTown(scene.name)) WeaponShopStock.Invalidate();
            StartCoroutine(Arrive(scene));
        }

        /// <summary>
        /// 出しているヒントを、決まった秒数（<see cref="tipMinSeconds"/>）まで見せてから消し、暗転の板に戻す。
        /// その間は着いたシーンで敵が動いたり歩き出したりしないよう、時間を止めて操作を UI のマップに切り替えておく。
        /// </summary>
        private IEnumerator HoldTips()
        {
            if (tips == null || !tips.IsShowing) yield break;

            PlayerInput input = GetComponentInChildren<PlayerInput>(true);
            string map = input != null && input.currentActionMap != null ? input.currentActionMap.name : null;
            if (input != null && input.actions != null && input.actions.FindActionMap("UI") != null)
            {
                input.SwitchCurrentActionMap("UI");
                GameObject target = input.gameObject;
                target.SendMessage("MoveInput", Vector2.zero, SendMessageOptions.DontRequireReceiver);
                target.SendMessage("LookInput", Vector2.zero, SendMessageOptions.DontRequireReceiver);
                target.SendMessage("JumpInput", false, SendMessageOptions.DontRequireReceiver);
                target.SendMessage("SprintInput", false, SendMessageOptions.DontRequireReceiver);
            }
            float timeScale = Time.timeScale;
            Time.timeScale = 0f;

            yield return tips.HoldThenHide();
            if (fade != null) yield return fade.FadeTo(1f, 0f);
            tips.Hide();

            Time.timeScale = timeScale > 0f ? timeScale : 1f;
            if (input != null && !string.IsNullOrEmpty(map) && input.currentActionMap?.name != map)
            {
                input.SwitchCurrentActionMap(map);
                input.gameObject.SendMessage("SuppressLook", SendMessageOptions.DontRequireReceiver);
            }
        }

        /// <summary>シーン側のカメラ（階の俯瞰の確認用など）を止める。こちらの Main Camera で見るので、MainCamera のタグや AudioListener がぶつからないように。</summary>
        private static void DisableSceneCameras(Scene scene)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (Camera camera in root.GetComponentsInChildren<Camera>(true)) camera.gameObject.SetActive(false);
                foreach (AudioListener listener in root.GetComponentsInChildren<AudioListener>(true)) listener.enabled = false;
            }
        }

        /// <summary>階のシーンに NavMesh を焼く役と、部屋に敵を出す役（<see cref="RoomEnemySpawner"/>）、ボス戦の役（<see cref="BossEncounter"/>）が無ければ付ける。NavMesh は後ろの仲間が歩くのに要る。生成（FloorBootstrap.Start）はこのあとなので、焼き上がりで並ぶ。</summary>
        private static void EnsureFloorNavMesh(Scene scene)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (FloorBuilder builder in root.GetComponentsInChildren<FloorBuilder>(true))
                {
                    if (!builder.TryGetComponent(out FloorNavMesh _)) builder.gameObject.AddComponent<FloorNavMesh>();
                    if (!builder.TryGetComponent(out RoomEnemySpawner _)) builder.gameObject.AddComponent<RoomEnemySpawner>();
                    if (!builder.TryGetComponent(out BossEncounter _)) builder.gameObject.AddComponent<BossEncounter>();
                }
            }
        }

        private IEnumerator Arrive(Scene scene)
        {
            // 門や階段が頼んだ立ち位置（地上の城の門の前など）。無ければ既定のスポーン地点。
            string point = SceneTravel.TakeArrivalPoint();
            PlayerSpawnPoint spawn = null;
            float until = Time.unscaledTime + spawnWaitTimeout;
            while ((spawn = PlayerSpawnPoint.In(scene, point)) == null && Time.unscaledTime < until) yield return null;

            if (spawn == null) Debug.LogWarning($"{scene.name} にスポーン地点（PlayerSpawnPoint）が無いので、パーティーはその場に居る", this);

            if (party != null)
            {
                if (spawn != null) party.PlaceLeaderAt(spawn.transform);

                // 転生なら連れて行ける人数に合わせてから並べる。
                if (soulUpgrades != null) soulUpgrades.OnArrived(rebirthOnArrival);

                // カメラが前のシーンの位置から滑ってこないように。
                foreach (CinemachineCamera camera in GetComponentsInChildren<CinemachineCamera>(true)) camera.PreviousStateIsValid = false;

                // NavMesh がまだ無ければ並べずに戻り、焼き上がり（FloorNavMesh.Baked）で並ぶ。
                party.Regroup();
            }

            traveling = false;
            SceneTravel.Traveling = false;

            // 着いたらオートセーブ（階なら、その階の入口から再開できるように）。
            if (save != null) save.SaveNow();

            if (rebirthOnArrival && rebirth != null)
            {
                // 白で覆ったまま裏の暗転を外し、白い光の中から地上を見せる。
                rebirthOnArrival = false;
                if (fade != null) yield return fade.FadeTo(0f, 0f);
                yield return rebirth.Arrive();
                yield break;
            }

            // ヒントを出していれば、決まった秒数まで見せてから消す。
            yield return HoldTips();

            if (wakeOnArrival && wake != null)
            {
                // まぶたを閉じた姿にしてから暗転を外し、瞬きしながら目を開ける。
                wakeOnArrival = false;
                wake.Close();
                if (fade != null) yield return fade.FadeTo(0f, 0f);
                yield return wake.Play();
                yield break;
            }

            if (fade != null) yield return fade.FadeTo(0f, fadeInSeconds);
        }
    }
}

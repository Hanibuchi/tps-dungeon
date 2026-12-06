using System.Collections.Generic;
using TpsDungeon.Combat;
using TpsDungeon.Items;
using TpsDungeon.Map.Authoring;
using TpsDungeon.Map.Data;
using TpsDungeon.Map.Runtime;
using TpsDungeon.Party;
using TpsDungeon.Player;
using TpsDungeon.Progression;
using UnityEngine;
using TpsDungeon.UiKit;
using UnityEngine.UIElements;

namespace TpsDungeon.Hud
{
    /// <summary>
    /// 常時表示の HUD（左上 今いる階層、左下 レベル・HP・経験値、下中央ホットバーと選んでいるアイテムの名前、右下マップ）と、マップキーで開く大きな地図。
    /// 階層は「L2 F8」（層・階とも 1 始まり。ボス階も通し番号）、地上では「地上」と出し、どちらでもないシーンでは隠す。
    /// GameHud.uxml を UIDocument に差して、パーティーの操作台（かプレイヤー）の子に置いて使う。
    /// パーティーが居れば、キャラの分（HP・レベル・ホットバー・待ち）は先頭のキャラを写し、先頭が替われば結び直す（<see cref="PartyRoster"/>）。
    /// 表示は PlayerHealth / CharacterProgression / PlayerHotbar / PlayerInventory / MeleeAttacker / RangedAttacker / PlayerMapToggle / 生成済みフロアの状態を写すだけで、入力は扱わない。
    /// 次に振れる・撃てるまでの待ち（武器種の待ち・持ち替えの待ち）は、選んでいる枠の暗幕で見せる。
    /// 遠距離の武器（弓など）を持っている間は、画面の中央に照準を出す。
    /// 経験値は数字を出さず、帯の伸びだけで見せる。
    /// モンスターハウスに閉じ込められたら上中央に大きく知らせ、閉じ込められている間は残りの敵の数を出す（<see cref="RoomEnemySpawner"/>）。
    /// 階の部屋を全部攻略して経験値ボーナス（魂の強化）をもらったときも、同じ所に知らせる（<see cref="SoulUpgradeWorld.FloorClearBonusGranted"/>）。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(UIDocument))]
    [AddComponentMenu("TPS Dungeon/Game HUD View")]
    public sealed class GameHudView : MonoBehaviour
    {
        // 残りがこの割合を切ったら HP を警告色にする。
        private const float LowHpFraction = 0.3f;

        // レベルアップで経験値の帯を端まで伸ばしてから、空に戻して余りを伸ばし直すまでの間（ミリ秒）。USS の .exp__fill の伸びる時間に合わせる。
        private const long ExpLevelUpHoldMs = 380;

        // 待ちが明けたときに枠を光らせておく時間（ミリ秒）。
        private const long CooldownReadyFlashMs = 120;

        // フロアが無いシーンで毎フレーム探さないための間隔（秒）。
        private const float FloorSearchInterval = 1f;

        // モンスターハウスの見出しを出しておく時間（ミリ秒）。閉じ込めたときと、鍵が開いたとき。
        private const long TrappedBannerMs = 2600;
        private const long ReleasedBannerMs = 1800;
        private const long ClearedBannerMs = 2600;

        // 残りの敵が 1 体減ったときに数を弾ませておく時間（ミリ秒）。
        private const long RemainingPopMs = 100;

        public const string TrappedTitle = "モンスターハウス！";
        public const string TrappedNote = "敵をすべて倒すまで扉は開かない";
        public const string ReleasedTitle = "扉が開いた";
        public const string ClearedTitle = "全部屋攻略";

        [SerializeField, Tooltip("HP の出どころ。未設定なら親から探す。")]
        private PlayerHealth health;

        [SerializeField, Tooltip("レベルと経験値の出どころ。未設定なら親から探す。")]
        private CharacterProgression progression;

        [SerializeField, Tooltip("ホットバーの選択の出どころ。未設定なら親から探す。")]
        private PlayerHotbar hotbar;

        [SerializeField, Tooltip("ホットバーの枠に入っているアイテムの出どころ。未設定なら親から探す。")]
        private PlayerInventory inventory;

        [SerializeField, Tooltip("次に振れるまでの待ちの出どころ。未設定なら親から探す。")]
        private MeleeAttacker attacker;

        [SerializeField, Tooltip("次に撃てるまでの待ちと、照準を出すか（遠距離の武器を持っているか）の出どころ。未設定なら親から探す。")]
        private RangedAttacker ranged;

        [SerializeField, Tooltip("大きな地図を開いているかの出どころ。未設定なら親から探す。")]
        private PlayerMapToggle mapToggle;

        [SerializeField, Tooltip("マップ上の現在地と向きに使う Transform。未設定なら PlayerHealth の GameObject。")]
        private Transform player;

        private UIDocument document;
        private VisualElement hpRoot;
        private VisualElement hpFill;
        private VisualElement hpTrail;
        private int lastHp = -1;
        private bool beating;
        private Label hpValue;
        private VisualElement levelRoot;
        private Label levelValue;
        private VisualElement expRoot;
        private VisualElement expFill;

        // 獲得でレベルが上がった（LeveledUp は ExpChanged より先に来る）。保存の読み込みで上がったときは演出しない。
        private bool levelUpPending;

        // レベルアップの伸ばし直しの予約。続けて上がったら前の予約は捨てる。
        private IVisualElementScheduledItem expRefill;
        private VisualElement[] slots;
        private Label itemName;

        // 選んでいる枠に出している待ちの割合。明けた瞬間を拾うために覚えておく。
        private int cooldownSlot = -1;
        private float shownCooldown;

        // 今出しているアイテム名。空の枠を選んでいる間は null。
        private string shownItemName;
        private VisualElement minimapFrame;
        private VisualElement crosshair;
        private bool crosshairShown;
        private VisualElement mapOverlay;

        // 右下の小さい地図と、開いたときの大きな地図。同じ内容を縮尺（USS の --map-pixels-per-cell）だけ変えて描く。
        private MinimapElement[] maps;

        private FloorBootstrap floorBootstrap;
        private FloorBuilder floorBuilder;
        private FloorExploration exploration;
        private RoomEnemySpawner enemySpawner;

        private VisualElement monsterHouse;
        private VisualElement monsterHouseBanner;
        private Label monsterHouseTitle;
        private Label monsterHouseNote;
        private VisualElement monsterHouseCount;
        private Label monsterHouseCountValue;

        // 見出しを退かせる予約。続けて出したら前の予約は捨てる。
        private IVisualElementScheduledItem bannerHide;
        private VisualElement tutorialHint;
        private Label tutorialHintTitle;
        private Label tutorialHintBody;
        private VisualElement tutorialHintKeys;
        private SaveIndicator saveIndicator;
        private BossBar bossBar;

        // 今出している残りの敵の数。出していなければ -1。
        private int shownRemaining = -1;
        private float nextFloorSearchTime;

        // 左上の階層の札。今出している文字（隠していれば null）。
        private VisualElement floorRoot;
        private Label floorValue;
        private string shownFloorText;
        private int? shownLayer;

        // 地上の地図の元（地上にいる間だけ）。印（解放したショートカットなど）はときどき拾い直す。
        private SurfaceMapSource surfaceMap;
        private float nextMarkerRefreshTime;
        private const float MarkerRefreshInterval = 0.5f;

        private void Reset()
        {
            health = GetComponentInParent<PlayerHealth>();
            progression = GetComponentInParent<CharacterProgression>();
            hotbar = GetComponentInParent<PlayerHotbar>();
            inventory = GetComponentInParent<PlayerInventory>();
            attacker = GetComponentInParent<MeleeAttacker>();
            ranged = GetComponentInParent<RangedAttacker>();
            mapToggle = GetComponentInParent<PlayerMapToggle>();
        }

        private void Awake()
        {
            document = GetComponent<UIDocument>();
            if (health == null) health = GetComponentInParent<PlayerHealth>();
            if (progression == null) progression = GetComponentInParent<CharacterProgression>();
            if (hotbar == null) hotbar = GetComponentInParent<PlayerHotbar>();
            if (inventory == null) inventory = GetComponentInParent<PlayerInventory>();
            if (attacker == null) attacker = GetComponentInParent<MeleeAttacker>();
            if (ranged == null) ranged = GetComponentInParent<RangedAttacker>();
            if (mapToggle == null) mapToggle = GetComponentInParent<PlayerMapToggle>();
            if (player == null && health != null) player = health.transform;
        }

        private void OnEnable()
        {
            VisualElement root = document.rootVisualElement;
            if (root == null) return;

            // HUD はクリックを受けない。上に重なる設定画面などの操作を邪魔しないように。
            root.pickingMode = PickingMode.Ignore;
            // 全滅の演出の間は HUD ごと消す（「力尽きた」と倒れた体だけを見せる）。
            root.style.transitionProperty = new List<StylePropertyName> { "opacity" };
            root.style.transitionDuration = new List<TimeValue> { new TimeValue(0.6f, TimeUnit.Second) };
            root.style.opacity = 1f;
            hpRoot = root.Q<VisualElement>("hp");
            hpFill = root.Q<VisualElement>("hp-fill");
            hpTrail = root.Q<VisualElement>("hp-trail");
            hpValue = root.Q<Label>("hp-value");
            levelRoot = root.Q<VisualElement>("level");
            levelValue = root.Q<Label>("level-value");
            expRoot = root.Q<VisualElement>("exp");
            expFill = root.Q<VisualElement>("exp-fill");
            goldValue = root.Q<Label>("gold-value");
            shownGold = -1;
            levelUpPending = false;
            minimapFrame = root.Q<VisualElement>("minimap");
            mapOverlay = root.Q<VisualElement>("map-overlay");
            UiTransitions.HideImmediately(mapOverlay);
            crosshair = root.Q<VisualElement>("crosshair");
            UiTransitions.HideImmediately(crosshair);
            crosshairShown = false;
            lastHp = -1;
            beating = false;
            maps = root.Query<MinimapElement>().ToList().ToArray();
            slots = BuildSlots(root.Q<VisualElement>("hotbar"));
            itemName = root.Q<Label>("hotbar-name");
            UiTransitions.HideImmediately(itemName);
            shownItemName = null;
            cooldownSlot = -1;
            shownCooldown = 0f;
            monsterHouse = root.Q<VisualElement>("monster-house");
            monsterHouseBanner = root.Q<VisualElement>("monster-house-banner");
            monsterHouseTitle = root.Q<Label>("monster-house-title");
            monsterHouseNote = root.Q<Label>("monster-house-note");
            monsterHouseCount = root.Q<VisualElement>("monster-house-count");
            monsterHouseCountValue = root.Q<Label>("monster-house-count-value");
            UiTransitions.HideImmediately(monsterHouseBanner);
            UiTransitions.HideImmediately(monsterHouseCount);
            shownRemaining = -1;
            tutorialHint = root.Q<VisualElement>("tutorial-hint");
            tutorialHintTitle = root.Q<Label>("tutorial-hint-title");
            tutorialHintBody = root.Q<Label>("tutorial-hint-body");
            tutorialHintKeys = root.Q<VisualElement>("tutorial-hint-keys");
            UiTransitions.HideImmediately(tutorialHint);
            floorRoot = root.Q<VisualElement>("floor");
            floorValue = root.Q<Label>("floor-value");
            if (floorRoot != null) floorRoot.style.display = DisplayStyle.None;
            shownFloorText = null;
            shownLayer = null;

            if (PartyRoster.Leader != null) TakeCharacter(PartyRoster.Leader);
            PartyRoster.LeaderChanged += OnLeaderChanged;
            SubscribeCharacter();
            if (mapToggle != null) mapToggle.Changed += OnMapToggleChanged;
            WipeSequence.Started += OnWipeStarted;
            WipeSequence.Ended += OnWipeEnded;
            SoulUpgradeWorld.FloorClearBonusGranted += OnFloorClearBonus;
            saveIndicator = new SaveIndicator(root);
            bossBar = new BossBar(root);
            GameSave.AutoSaved += OnAutoSaved;
            TutorialHint.Changed += OnTutorialHintChanged;
            OnTutorialHintChanged();
            RefreshCharacter();
            RefreshMapOverlay();
        }

        private void OnDisable()
        {
            PartyRoster.LeaderChanged -= OnLeaderChanged;
            UnsubscribeCharacter();
            expRefill?.Pause();
            expRefill = null;
            bannerHide?.Pause();
            bannerHide = null;
            if (mapToggle != null) mapToggle.Changed -= OnMapToggleChanged;
            WipeSequence.Started -= OnWipeStarted;
            WipeSequence.Ended -= OnWipeEnded;
            SoulUpgradeWorld.FloorClearBonusGranted -= OnFloorClearBonus;
            GameSave.AutoSaved -= OnAutoSaved;
            TutorialHint.Changed -= OnTutorialHintChanged;
            saveIndicator?.Stop();
            saveIndicator = null;
            bossBar = null;
            UnbindFloor();
        }

        private void OnWipeStarted()
        {
            if (document.rootVisualElement != null) document.rootVisualElement.style.opacity = 0f;
        }

        private void OnWipeEnded()
        {
            if (document.rootVisualElement != null) document.rootVisualElement.style.opacity = 1f;
        }

        /// <summary>写すキャラを leader に替える（パーティーの先頭が替わった）。</summary>
        private void OnLeaderChanged(GameObject leader)
        {
            if (leader == null) return;

            UnsubscribeCharacter();
            expRefill?.Pause();
            expRefill = null;
            TakeCharacter(leader);
            SubscribeCharacter();
            lastHp = -1;
            levelUpPending = false;
            cooldownSlot = -1;
            shownCooldown = 0f;
            RefreshCharacter();
        }

        private void TakeCharacter(GameObject character)
        {
            health = character.GetComponent<PlayerHealth>();
            progression = character.GetComponent<CharacterProgression>();
            hotbar = character.GetComponent<PlayerHotbar>();
            inventory = character.GetComponent<PlayerInventory>();
            attacker = character.GetComponent<MeleeAttacker>();
            ranged = character.GetComponent<RangedAttacker>();
            player = character.transform;
        }

        private void SubscribeCharacter()
        {
            if (health != null) health.Changed += OnHealthChanged;
            if (progression != null) progression.ExpChanged += OnExpChanged;
            if (progression != null) progression.LeveledUp += OnLeveledUp;
            if (hotbar != null) hotbar.Changed += OnHotbarChanged;
            if (inventory != null) inventory.Changed += OnInventoryChanged;
        }

        private void UnsubscribeCharacter()
        {
            if (health != null) health.Changed -= OnHealthChanged;
            if (progression != null) progression.ExpChanged -= OnExpChanged;
            if (progression != null) progression.LeveledUp -= OnLeveledUp;
            if (hotbar != null) hotbar.Changed -= OnHotbarChanged;
            if (inventory != null) inventory.Changed -= OnInventoryChanged;
        }

        private void RefreshCharacter()
        {
            RefreshHealth();
            RefreshProgression();
            RefreshHotbar();
            RefreshHotbarItems();
        }

        private Label goldValue;
        private long shownGold = -1;

        /// <summary>所持金（パーティーの手持ちのゴールド）を写す。変わった瞬間だけ光らせる（開いた直後は光らせない）。</summary>
        private void RefreshGold()
        {
            if (goldValue == null) return;
            TpsDungeon.Party.Party party = TpsDungeon.Party.Party.Current;
            long gold = party != null ? party.Gold : 0;
            if (gold == shownGold) return;
            bool first = shownGold < 0;
            shownGold = gold;
            goldValue.text = $"{gold:N0} G";
            if (!first) UiTransitions.Flash(goldValue, "gold__value--changed", 250);
        }

        private void LateUpdate()
        {
            // シーンを移ってフロアが消えたら（パーティーは次のシーンへ持ち越す）、前の階の地図を捨てて探し直す。
            if (floorBuilder == null && !ReferenceEquals(floorBuilder, null)) UnbindFloor();

            // フロアはプレイヤーより後に生成されることがあるので、見つかるまでときどき探す。
            if (floorBuilder == null && Time.unscaledTime >= nextFloorSearchTime)
            {
                nextFloorSearchTime = Time.unscaledTime + FloorSearchInterval;
                BindFloor(FindAnyObjectByType<FloorBootstrap>());
            }
            BindSurfaceMap();
            RefreshGold();
            RefreshFloor();
            UpdateMinimap();
            RefreshCooldown();
            RefreshCrosshair();
            RefreshMonsterHouseCount();
            bossBar?.Refresh();
        }

        private static VisualElement[] BuildSlots(VisualElement container)
        {
            if (container == null) return null;

            container.Clear();
            var result = new VisualElement[PlayerHotbar.SlotCount];
            for (int i = 0; i < result.Length; i++)
            {
                var slot = ItemSlot.Create($"slot-{i + 1}", (i + 1).ToString());
                slot.pickingMode = PickingMode.Ignore;
                container.Add(slot);
                result[i] = slot;
            }
            return result;
        }

        private void OnHealthChanged(PlayerHealth _) => RefreshHealth();

        private void OnExpChanged(CharacterProgression _) => RefreshProgression();

        private void OnLeveledUp(CharacterProgression _, int from, int to) => levelUpPending = true;

        private void OnHotbarChanged(PlayerHotbar _) => RefreshHotbar();

        private void OnInventoryChanged(PlayerInventory _) => RefreshHotbarItems();

        private void OnMapToggleChanged(PlayerMapToggle _) => RefreshMapOverlay();

        /// <summary>大きな地図を開いている間は、同じものを描いている右下の小さい地図を隠す。</summary>
        private void RefreshMapOverlay()
        {
            bool open = mapToggle != null && mapToggle.IsOpen;
            // 大きな地図は拡がりながら現れ、右下の小さい地図は入れ替わりにフェードで退く（GameHud.uss）。
            UiTransitions.SetShown(mapOverlay, open);
            UiTransitions.SetShown(minimapFrame, !open);
        }

        private void RefreshHealth()
        {
            if (hpRoot == null) return;

            // 体力の持ち主がいない（確認用シーンなど）なら HP 欄ごと隠す。
            hpRoot.style.display = health != null ? DisplayStyle.Flex : DisplayStyle.None;
            if (health == null) return;

            float fraction = health.Fraction;
            if (hpFill != null) hpFill.style.width = Length.Percent(fraction * 100f);

            // 削れ跡は USS の遅れ付きトランジションで、本体を後からゆっくり追いかける。
            if (hpTrail != null) hpTrail.style.width = Length.Percent(fraction * 100f);

            // 減った瞬間だけ小さく揺らす。
            if (lastHp >= 0 && health.CurrentHp < lastHp) UiTransitions.Flash(hpRoot, "hp--hit", 80);
            lastHp = health.CurrentHp;

            SetBeating(fraction < LowHpFraction);
            if (hpValue != null) hpValue.text = HpText(health.CurrentHp, health.MaxHp);
            hpRoot.EnableInClassList("hp--low", fraction < LowHpFraction);
        }

        /// <summary>
        /// レベルの数字と経験値の帯。レベルが上がったときは帯を端まで伸ばし、数字を光らせてから、
        /// 空に戻して今のレベル内の分だけ伸ばし直す。リセットや保存の読み込みで変わったときはそのまま合わせる。
        /// </summary>
        private void RefreshProgression()
        {
            bool has = progression != null;
            if (levelRoot != null) levelRoot.style.display = has ? DisplayStyle.Flex : DisplayStyle.None;
            if (expRoot != null) expRoot.style.display = has ? DisplayStyle.Flex : DisplayStyle.None;
            if (!has) return;

            bool leveledUp = levelUpPending;
            levelUpPending = false;

            if (levelValue != null) levelValue.text = LevelText(progression.Level);
            if (expRoot != null) expRoot.EnableInClassList("exp--max", progression.IsMaxLevel);
            if (expFill == null) return;

            if (!leveledUp)
            {
                // 伸ばし直しを待っている間の獲得は、予約の側が最新の値で伸ばすので任せる。
                if (expRefill == null) SetExpWidth(CurrentExpFraction());
                return;
            }

            if (levelRoot != null) UiTransitions.Flash(levelRoot, "level--up", 260);
            SetExpWidth(1f);
            expRefill?.Pause();
            expRefill = expFill.schedule.Execute(RefillExpAfterLevelUp).StartingIn(ExpLevelUpHoldMs);
        }

        private void RefillExpAfterLevelUp()
        {
            expRefill = null;
            if (expFill == null || progression == null) return;

            // 減っていく様子を見せないよう、トランジションを切って空に戻し、次のフレームで余りまで伸ばす。
            expFill.AddToClassList("exp__fill--instant");
            SetExpWidth(0f);
            expFill.schedule.Execute(() =>
            {
                expFill.RemoveFromClassList("exp__fill--instant");
                if (progression != null) SetExpWidth(CurrentExpFraction());
            }).StartingIn(16);
        }

        private float CurrentExpFraction() => progression.IsMaxLevel ? 1f : ExpFraction(progression.Exp, progression.ExpToNext);

        private void SetExpWidth(float fraction)
        {
            expFill.style.width = Length.Percent(Mathf.Clamp01(fraction) * 100f);
        }

        /// <summary>残りが少ない間は枠と帯を鼓動させる。</summary>
        private void SetBeating(bool beat)
        {
            if (beat == beating) return;

            beating = beat;
            if (beat) UiTransitions.Pulse(hpRoot, "hp--beat", 520);
            else UiTransitions.StopPulse(hpRoot, "hp--beat");
        }

        private void RefreshHotbar()
        {
            if (slots == null) return;

            int selected = hotbar != null ? hotbar.SelectedIndex : -1;
            for (int i = 0; i < slots.Length; i++) slots[i].EnableInClassList(ItemSlot.SelectedClass, i == selected);
            RefreshItemName();
        }

        /// <summary>
        /// 次に振れるまでの待ちを、選んでいる枠の暗幕に写す。ほかの枠は空ける。
        /// 炎の杖で吐いている間は、使った量を同じ暗幕で写す（待ちとは逆に、空から暗くなっていく）。
        /// 同じ枠のまま待ちが明けたら、枠を短く光らせて振れるようになったと知らせる。
        /// </summary>
        private void RefreshCooldown()
        {
            if (slots == null) return;

            int selected = hotbar != null ? hotbar.SelectedIndex : -1;
            float fraction = Mathf.Max(attacker != null && attacker.isActiveAndEnabled ? attacker.CooldownFraction : 0f,
                ranged != null && ranged.isActiveAndEnabled ? ranged.CooldownFraction : 0f);
            for (int i = 0; i < slots.Length; i++) ItemSlot.SetCooldown(slots[i], i == selected ? fraction : 0f);

            if (selected == cooldownSlot && shownCooldown > 0f && fraction <= 0f && selected >= 0)
                UiTransitions.Flash(slots[selected], ItemSlot.ReadyClass, CooldownReadyFlashMs);
            cooldownSlot = selected;
            shownCooldown = fraction;
        }

        /// <summary>遠距離の武器（狙わずに仲間へ掛ける支援の杖は除く）を持っている間だけ照準を出す。大きな地図を開いている間は隠す。</summary>
        private void RefreshCrosshair()
        {
            if (crosshair == null) return;

            bool show = ranged != null && ranged.isActiveAndEnabled && ranged.HeldWeapon != null && ranged.HeldWeapon.WeaponType.AimsWithCamera
                        && (mapToggle == null || !mapToggle.IsOpen);
            if (show == crosshairShown) return;

            crosshairShown = show;
            UiTransitions.SetShown(crosshair, show);
        }

        /// <summary>ホットバーの枠にアイテムの絵を入れる。ホットバーの枠はインベントリの先頭の枠。</summary>
        private void RefreshHotbarItems()
        {
            if (slots == null) return;

            for (int i = 0; i < slots.Length; i++)
            {
                ItemInstance item = inventory != null ? inventory.Inventory[i] : null;
                ItemSlot.SetItem(slots[i], item?.Icon, RankColor(item));
            }

            RefreshItemName();
        }

        /// <summary>
        /// 選んでいる枠のアイテム名をホットバーの上に出す。空の枠なら消す。
        /// 選び直したり中身が入れ替わったりして名前が変わったときだけ、小さく沈んで浮き直す。
        /// </summary>
        private void RefreshItemName()
        {
            if (itemName == null) return;

            string name = ItemNameText(SelectedItem());
            if (name == shownItemName) return;

            bool wasShown = shownItemName != null;
            shownItemName = name;
            if (name == null)
            {
                // 文字は消さずにおき、フェードアウトの間も前の名前を見せる。
                UiTransitions.Hide(itemName);
                return;
            }

            itemName.text = name;
            UiTransitions.Show(itemName);
            if (wasShown) UiTransitions.Flash(itemName, "hotbar-name--pop", 70);
        }

        private ItemInstance SelectedItem()
        {
            if (hotbar == null || inventory == null) return null;
            return inventory.Inventory[hotbar.SelectedIndex];
        }

        private void BindFloor(FloorBootstrap bootstrap)
        {
            if (bootstrap == null) return;

            floorBuilder = bootstrap.GetComponent<FloorBuilder>();
            if (floorBuilder == null) return;
            floorBootstrap = bootstrap;

            floorBuilder.Built += OnFloorBuilt;
            floorBuilder.DoorOpened += OnDoorOpened;
            if (floorBuilder.CurrentLayout != null) OnFloorBuilt(floorBuilder.CurrentLayout);

            enemySpawner = bootstrap.GetComponent<RoomEnemySpawner>();
            if (enemySpawner != null)
            {
                enemySpawner.Trapped += OnTrapped;
                enemySpawner.Released += OnReleased;
            }
        }

        private void UnbindFloor()
        {
            if (floorBuilder != null)
            {
                floorBuilder.Built -= OnFloorBuilt;
                floorBuilder.DoorOpened -= OnDoorOpened;
            }
            floorBuilder = null;
            floorBootstrap = null;
            if (enemySpawner != null)
            {
                enemySpawner.Trapped -= OnTrapped;
                enemySpawner.Released -= OnReleased;
            }
            enemySpawner = null;
            exploration = null;
            if (maps == null) return;
            foreach (var m in maps) m.SetExploration(null);
        }

        /// <summary>作り直されたら探索状況も白紙に戻す。</summary>
        private void OnFloorBuilt(FloorLayout layout)
        {
            exploration = layout != null ? new FloorExploration(layout) : null;
            if (maps == null) return;
            foreach (var m in maps) m.SetExploration(exploration);
        }

        /// <summary>ドアを開けたら、入らなくても両側の部屋を地図に出す。</summary>
        private void OnDoorOpened(Door door, RoomEdge edge)
        {
            if (exploration == null || edge == null) return;
            bool revealed = exploration.Reveal(edge.RoomA) | exploration.Reveal(edge.RoomB);
            if (revealed && maps != null)
            {
                foreach (var m in maps) m.Repaint();
            }
        }

        /// <summary>
        /// 地上（地図の元のあるシーン）にいる間は、地上の絵と印を地図に渡す。印は解放の切り替えに追いつくよう、ときどき拾い直す。
        /// 階に着いたら（フロアがある）地上の地図は外す。
        /// </summary>
        private void BindSurfaceMap()
        {
            if (maps == null) return;
            var current = floorBuilder == null ? SurfaceMapSource.Current : null;
            if (current != surfaceMap)
            {
                surfaceMap = current;
                nextMarkerRefreshTime = 0f;
                foreach (var m in maps) m.SetSurface(surfaceMap);
            }
            if (surfaceMap == null || Time.unscaledTime < nextMarkerRefreshTime) return;

            nextMarkerRefreshTime = Time.unscaledTime + MarkerRefreshInterval;
            var markers = surfaceMap.Markers();
            foreach (var m in maps) m.SetMarkers(markers);
        }

        /// <summary>
        /// 左上の階層の札と、地図に渡す層（井戸の印のローマ数字）。階の番号は生成のときに決まるので、毎フレーム比べて追いつく。
        /// </summary>
        private void RefreshFloor()
        {
            DungeonFloor? floor = floorBuilder != null && floorBootstrap != null ? floorBootstrap.CurrentFloor : null;
            int? layer = floor?.Layer;
            if (layer != shownLayer && maps != null)
            {
                shownLayer = layer;
                foreach (var m in maps) m.SetLayer(layer);
            }

            if (floorRoot == null) return;
            string text = floor.HasValue ? FloorText(floor.Value, floorBootstrap.Route) : floorBuilder == null && surfaceMap != null ? surfaceMap.PlaceName : null;
            if (text == shownFloorText) return;

            shownFloorText = text;
            floorRoot.style.display = text != null ? DisplayStyle.Flex : DisplayStyle.None;
            if (floorValue != null && text != null) floorValue.text = text;
        }

        private void UpdateMinimap()
        {
            if (maps == null) return;
            if (player == null)
            {
                foreach (var m in maps) m.ClearPlayer();
                return;
            }

            if (floorBuilder == null || exploration == null)
            {
                // 地上ではワールドの位置をそのまま（地上の地図のセルで）出す。フロアも地上の地図も無いシーンでは向きだけ出す。
                var at = surfaceMap != null
                    ? new Vector2(player.position.x, player.position.z) / MinimapElement.SurfaceMetersPerCell
                    : Vector2.zero;
                float surfaceView = ViewYaw(0f);
                foreach (var m in maps)
                {
                    m.SetPlayer(at, player.eulerAngles.y);
                    m.SetViewRotation(surfaceView);
                }
                return;
            }

            // 階に着いてからスポーン地点へ移されるまでは、前の階の位置のままなので記録しない（行っていない部屋が地図に出てしまう）。
            int previousRoom = exploration.CurrentRoom;
            bool firstVisit = !SceneTravel.Traveling && exploration.Visit(floorBuilder.WorldToCell(player.position));
            if (firstVisit || exploration.CurrentRoom != previousRoom)
            {
                foreach (var m in maps) m.Repaint();
            }

            var local = floorBuilder.transform.InverseTransformPoint(player.position);
            float cellSize = floorBuilder.CellSize;
            var cell = new Vector2(local.x / cellSize, local.z / cellSize);
            float yaw = player.eulerAngles.y - floorBuilder.transform.eulerAngles.y;
            float view = ViewYaw(floorBuilder.transform.eulerAngles.y);
            foreach (var m in maps)
            {
                m.SetPlayer(cell, yaw);
                m.SetViewRotation(view);
            }
        }

        /// <summary>
        /// 地図の上に向ける向き（地図の座標での Y 回転、度）。設定（<see cref="MapViewSettings.RotateWithCamera"/>）が入なら、
        /// カメラの向き（地図の基準の回転 baseYaw を引いた分）。切なら 0（北が上）。
        /// </summary>
        private static float ViewYaw(float baseYaw)
        {
            if (!MapViewSettings.RotateWithCamera) return 0f;
            Camera camera = Camera.main;
            return camera != null ? camera.transform.eulerAngles.y - baseYaw : 0f;
        }

        private void OnTrapped(int _) => ShowBanner(TrappedTitle, TrappedNote, gold: false, TrappedBannerMs);

        private void OnReleased(int _) => ShowBanner(ReleasedTitle, null, gold: true, ReleasedBannerMs);

        private void OnFloorClearBonus(int exp) => ShowBanner(ClearedTitle, ClearedNote(exp), gold: true, ClearedBannerMs);

        public static string ClearedNote(int exp) => $"経験値ボーナス +{ShortNumber.Format(exp)}";

        /// <summary>
        /// 上中央に見出しを出す。閉じ込めたときは赤い「モンスターハウス！」と添え書き、鍵が開いたときは金の「扉が開いた」だけ、
        /// 階の部屋を全部攻略したときは金の「全部屋攻略」と経験値ボーナスの量。
        /// 出すたびに頭から現れ直し、しばらくしたら上へ抜けて消える。
        /// </summary>
        private void ShowBanner(string title, string note, bool gold, long durationMs)
        {
            if (monsterHouseBanner == null) return;

            monsterHouse?.EnableInClassList("monster-house--released", gold);
            if (monsterHouseTitle != null) monsterHouseTitle.text = title;
            if (monsterHouseNote != null)
            {
                bool hasNote = !string.IsNullOrEmpty(note);
                monsterHouseNote.style.display = hasNote ? DisplayStyle.Flex : DisplayStyle.None;
                if (hasNote) monsterHouseNote.text = note;
            }

            monsterHouseBanner.RemoveFromClassList("monster-house__banner--leaving");
            UiTransitions.HideImmediately(monsterHouseBanner);
            UiTransitions.Show(monsterHouseBanner);

            bannerHide?.Pause();
            bannerHide = monsterHouseBanner.schedule.Execute(() =>
            {
                bannerHide = null;
                monsterHouseBanner.AddToClassList("monster-house__banner--leaving");
                UiTransitions.Hide(monsterHouseBanner);
            }).StartingIn(durationMs);
        }

        /// <summary>チュートリアルの案内が変わった。出ていれば文字を差し替えて出し、消えたら引っ込める。</summary>
        private void OnTutorialHintChanged()
        {
            if (tutorialHint == null) return;
            if (!TutorialHint.Visible)
            {
                UiTransitions.Hide(tutorialHint);
                return;
            }

            if (tutorialHintTitle != null) tutorialHintTitle.text = TutorialHint.Title;
            if (tutorialHintBody != null) tutorialHintBody.text = TutorialHint.Body;
            ShowTutorialKeys();
            UiTransitions.Show(tutorialHint);
        }

        /// <summary>
        /// 案内の下に押すべき入力を並べる。数が同じならチップを使い回し、印の切り替えに色の遷移が付くようにする。
        /// </summary>
        private void ShowTutorialKeys()
        {
            if (tutorialHintKeys == null) return;
            IReadOnlyList<TutorialHint.Key> keys = TutorialHint.Keys;
            if (tutorialHintKeys.childCount != keys.Count)
            {
                tutorialHintKeys.Clear();
                for (int i = 0; i < keys.Count; i++)
                {
                    var chip = new Label { pickingMode = PickingMode.Ignore };
                    chip.AddToClassList("tutorial-hint__key");
                    chip.AddToClassList("rpg-deco");
                    tutorialHintKeys.Add(chip);
                }
            }
            tutorialHintKeys.style.display = keys.Count > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            for (int i = 0; i < keys.Count; i++)
            {
                var chip = (Label)tutorialHintKeys[i];
                chip.text = keys[i].Done ? "✓ " + keys[i].Label : keys[i].Label;
                chip.EnableInClassList("is-done", keys[i].Done);
            }
        }

        /// <summary>オートセーブで書いた。右上に「セーブ中」を出す。</summary>
        private void OnAutoSaved() => saveIndicator?.Saved();

        /// <summary>閉じ込められている間だけ、残りの敵の数を出す。減ったときだけ小さく弾ませる。</summary>
        private void RefreshMonsterHouseCount()
        {
            if (monsterHouseCount == null) return;

            if (enemySpawner == null || !enemySpawner.IsTrapped)
            {
                if (shownRemaining < 0) return;
                shownRemaining = -1;
                UiTransitions.Hide(monsterHouseCount);
                return;
            }

            int remaining = enemySpawner.AliveInTrap;
            if (remaining == shownRemaining) return;

            if (shownRemaining < 0) UiTransitions.Show(monsterHouseCount);
            else if (remaining < shownRemaining) UiTransitions.Flash(monsterHouseCount, "monster-house__count--pop", RemainingPopMs);
            shownRemaining = remaining;
            if (monsterHouseCountValue != null) monsterHouseCountValue.text = remaining.ToString();
        }

        public static string HpText(int current, int max) => $"{current} / {max}";

        public static string LevelText(int level) => level.ToString();

        /// <summary>左上の階層（例:「L2 F8」）。層・階とも 1 始まりで、ボス階も通し番号。</summary>
        /// <summary>左上の階の札（例:「10階 第2層」）。階は 1 層 1 階から数えた通しの番号（道順が無ければその層の中の番号）。</summary>
        public static string FloorText(DungeonFloor floor, DungeonRoute route) =>
            $"{(route != null ? route.FloorNumber(floor) : floor.Floor + 1)}階 第{floor.Layer + 1}層";

        /// <summary>経験値の帯の伸び（0〜1）。次までが 0（最大レベル）なら満タン。</summary>
        public static float ExpFraction(int exp, int expToNext) => expToNext > 0 ? Mathf.Clamp01((float)exp / expToNext) : 1f;

        /// <summary>ホットバーの上に出す名前。アイテムが無ければ null（何も出さない）。</summary>
        private static Color? RankColor(ItemInstance item) => item != null && item.TryGetRankColor(out Color c) ? c : (Color?)null;

        public static string ItemNameText(ItemInstance item) => item != null ? item.DisplayName : null;
    }
}

using System.Collections.Generic;
using TpsDungeon.Audio.Data;
using TpsDungeon.Audio.Runtime;
using TpsDungeon.Audio.UI;
using TpsDungeon.Items;
using TpsDungeon.Party;
using TpsDungeon.Player;
using TpsDungeon.Progression;
using TpsDungeon.UiKit;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using PartyGroup = TpsDungeon.Party.Party;

namespace TpsDungeon.Menu.UI
{
    /// <summary>
    /// 地上の店の画面。店の中のカウンター（<see cref="ShopCounter"/>）を調べると開く。Shop.uxml を UIDocument に差して、パーティーの操作台の子に置く。
    /// 1 つの画面を店の種類で使い分け、要らない列は隠す。
    /// - 武器屋: 「買う」は並んでいる品（<see cref="WeaponShopStock"/>）の行を選んで買う。「売る」は仲間の手持ちとバッグの枠を選んで売る（売値は <see cref="ItemInstance.SellPrice"/>）。
    /// - 倉庫: 仲間の手持ち・バッグの枠をクリックすると倉庫（<see cref="BankStore"/>）へ、倉庫の枠をクリックするとバッグ（埋まっていれば先頭の手持ち）へ移す。下のボタンでゴールドを預ける・引き出す。
    /// - ガチャ: 解放した台の行を選び、ゴールドを払って武器を 1 本引く。空きが無ければ払う前に断る。
    /// 買った・引いた武器はバッグへ、埋まっていれば先頭の手持ちへ入れる。ゴールドが動いたら、その場でオートセーブを書く。
    /// 開いている間はゲームを止める（<see cref="GamePauser"/>）。Esc（UI/Cancel）か閉じるボタンで閉じる。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(UIDocument))]
    [AddComponentMenu("TPS Dungeon/Shop Screen")]
    public sealed class ShopScreen : MonoBehaviour
    {
        private const string SelectedRowClass = "shop-row--selected";
        private const string ShortRowClass = "shop-row--short";
        private const string SelectedSlotClass = "shop-slot--selected";
        private const string EmptySlotClass = "shop-slot--empty";
        private const string SelectedTabClass = "shop__tab--selected";
        private const string BankPanelClass = "shop--bank";

        private enum Mode
        {
            Buy,
            Sell,
            Bank,
            Gacha,
        }

        /// <summary>枠の場所（どの持ち物の何番目か）。</summary>
        private readonly struct SlotRef
        {
            public readonly Inventory Items;
            public readonly int Index;

            public SlotRef(Inventory items, int index)
            {
                Items = items;
                Index = index;
            }

            public ItemInstance Item => Items != null ? Items[Index] : null;
        }

        [SerializeField, Tooltip("入力を受け取る PlayerInput。未設定なら親から探す。")]
        private PlayerInput playerInput;

        [SerializeField, Tooltip("操作の設定の窓口。未設定なら親から探す。")]
        private PlayerControlSettings controls;

        [SerializeField, Tooltip("開くときに閉じる大きな地図。未設定なら親から探す。")]
        private PlayerMapToggle mapToggle;

        [SerializeField, Tooltip("ゲーム中に使うアクションマップ。")]
        private string gameplayMapName = "Player";

        [SerializeField, Tooltip("開いている間に使うアクションマップ。")]
        private string menuMapName = "UI";

        [SerializeField, Tooltip("閉じるアクション（マップ名/アクション名）。")]
        private string cancelActionName = "UI/Cancel";

        [SerializeField, Min(1), Tooltip("倉庫のゴールドのボタンで 1 回に動かす量。")]
        private int goldStep = 100;

        private UIDocument document;
        private VisualElement scrim;
        private VisualElement panel;
        private Label caption;
        private Label title;
        private VisualElement tabs;
        private Button tabBuy;
        private Button tabSell;
        private Label goldLabel;
        private Label bankGoldLabel;
        private VisualElement columnA;
        private VisualElement columnB;
        private VisualElement columnC;
        private Label captionA;
        private ScrollView list;
        private VisualElement partyList;
        private VisualElement bag;
        private VisualElement bank;
        private VisualElement details;
        private VisualElement detailsIcon;
        private Label detailsTitle;
        private Label detailsBody;
        private Label message;
        private Button actionButton;
        private Label hint;
        private InputAction cancelAction;
        private GamePauser pauser;
        private int openedFrame = -1;

        private Mode mode;
        private int selectedRow = -1;
        private int selectedTier;
        private SlotRef? selectedSlot;
        private readonly Dictionary<VisualElement, SlotRef> slotElements = new Dictionary<VisualElement, SlotRef>();
        private readonly List<int> gachaRows = new List<int>();
        private readonly System.Random random = new System.Random();

        private GamePauser Pauser => pauser ??= new GamePauser(playerInput, controls, mapToggle, gameplayMapName, menuMapName);

        public bool IsOpen => Pauser.IsPaused;

        private static PartyGroup Party => PartyGroup.Current;

        private void Reset()
        {
            playerInput = GetComponentInParent<PlayerInput>();
            controls = GetComponentInParent<PlayerControlSettings>();
            mapToggle = GetComponentInParent<PlayerMapToggle>();
        }

        private void Awake()
        {
            document = GetComponent<UIDocument>();
            if (playerInput == null) playerInput = GetComponentInParent<PlayerInput>();
            if (controls == null) controls = GetComponentInParent<PlayerControlSettings>();
            if (mapToggle == null) mapToggle = GetComponentInParent<PlayerMapToggle>();
        }

        private void OnEnable()
        {
            ShopCounter.Opened += OnCounterOpened;

            VisualElement root = document.rootVisualElement;
            if (root == null) return;
            root.pickingMode = PickingMode.Ignore;
            root.style.flexGrow = 1f;

            scrim = root.Q<VisualElement>("scrim");
            panel = root.Q<VisualElement>("shop-panel");
            caption = root.Q<Label>("caption");
            title = root.Q<Label>("title");
            tabs = root.Q<VisualElement>("tabs");
            tabBuy = root.Q<Button>("tab-buy");
            tabSell = root.Q<Button>("tab-sell");
            goldLabel = root.Q<Label>("gold");
            bankGoldLabel = root.Q<Label>("bank-gold");
            columnA = root.Q<VisualElement>("column-a");
            columnB = root.Q<VisualElement>("column-b");
            columnC = root.Q<VisualElement>("column-c");
            captionA = root.Q<Label>("caption-a");
            list = root.Q<ScrollView>("list");
            partyList = root.Q<VisualElement>("party-list");
            bag = root.Q<VisualElement>("bag");
            bank = root.Q<VisualElement>("bank");
            details = root.Q<VisualElement>("details");
            detailsIcon = root.Q<VisualElement>("details-icon");
            detailsTitle = root.Q<Label>("details-title");
            detailsBody = root.Q<Label>("details-body");
            message = root.Q<Label>("message");
            actionButton = root.Q<Button>("action-button");
            hint = root.Q<Label>("hint");

            if (tabBuy != null) tabBuy.clicked += () => SwitchTab(Mode.Buy);
            if (tabSell != null) tabSell.clicked += () => SwitchTab(Mode.Sell);
            if (actionButton != null) actionButton.clicked += DoAction;
            var closeButton = root.Q<Button>("close-button");
            if (closeButton != null) closeButton.clicked += Close;
            Bind(root, "deposit-100", () => MoveGold(toBank: true, all: false));
            Bind(root, "deposit-all", () => MoveGold(toBank: true, all: true));
            Bind(root, "withdraw-100", () => MoveGold(toBank: false, all: false));
            Bind(root, "withdraw-all", () => MoveGold(toBank: false, all: true));

            // 自分で音を鳴らすボタンは、押したときのクリック音を重ねない。
            UiSoundHooks.Silence(actionButton);
            UiSoundHooks.Silence(closeButton);
            UiSoundHooks.Silence(tabBuy);
            UiSoundHooks.Silence(tabSell);
            UiSoundHooks.Attach(root);

            UiTransitions.HideImmediately(scrim);
            UiTransitions.HideImmediately(panel);
        }

        private void Bind(VisualElement root, string name, System.Action action)
        {
            var button = root.Q<Button>(name);
            if (button == null) return;
            button.clicked += action;
            UiSoundHooks.Silence(button);
        }

        private void OnDisable()
        {
            ShopCounter.Opened -= OnCounterOpened;
            if (IsOpen) Close();
            UiSoundHooks.Detach(document.rootVisualElement);
        }

        private void Start()
        {
            InputActionAsset actions = playerInput != null ? playerInput.actions : null;
            cancelAction = actions != null ? actions.FindAction(cancelActionName) : null;
            if (cancelAction == null) Debug.LogWarning($"アクション '{cancelActionName}' が無いので、Esc で店の画面を閉じられない", this);
        }

        private void Update()
        {
            if (!IsOpen || Time.frameCount == openedFrame) return;
            if (cancelAction != null && cancelAction.WasPressedThisFrame()) Close();
        }

        private void LateUpdate() => Pauser.KeepCursorFree();

        private void OnCounterOpened(ShopCounter counter)
        {
            if (counter == null) return;
            switch (counter.Kind)
            {
                case ShopKind.WeaponShop: Open(Mode.Buy, 0); break;
                case ShopKind.Bank: Open(Mode.Bank, 0); break;
                case ShopKind.Gacha: Open(Mode.Gacha, counter.Tier); break;
            }
        }

        // ---- 開け閉め -------------------------------------------------------

        private void Open(Mode opening, int tier)
        {
            if (IsOpen || panel == null || Party == null || !GamePauser.CanPause) return;

            openedFrame = Time.frameCount;
            Pauser.Pause();
            mode = opening;
            selectedTier = tier;
            selectedRow = -1;
            selectedSlot = null;

            if (mode == Mode.Buy) EnsureStock();
            if (mode == Mode.Bank) BankStore.EnsureCapacity(MetaUpgrades.BankSlots);

            SetMessage(string.Empty);
            Rebuild();
            UiTransitions.Show(scrim);
            UiTransitions.Show(panel);
            GameAudio.Instance?.PlayUi(UiSound.Open);
        }

        public void Close()
        {
            if (!IsOpen) return;
            UiTransitions.Hide(panel);
            UiTransitions.Hide(scrim);
            Pauser.Resume();
            GameAudio.Instance?.PlayUi(UiSound.Close);
        }

        private void SwitchTab(Mode next)
        {
            if (mode == next || (next != Mode.Buy && next != Mode.Sell)) return;
            mode = next;
            selectedRow = -1;
            selectedSlot = null;
            SetMessage(string.Empty);
            Rebuild();
            GameAudio.Instance?.PlayUi(UiSound.Tab);
        }

        private void EnsureStock()
        {
            ShopTable table = ShopTable.Default;
            int count = (table != null ? table.BaseStock : 0) + MetaUpgrades.ShopStockBonus;
            if (WeaponShopStock.EnsureStocked(count, table, EnemyDropTable.Default, random)) SaveRun();
        }

        // ---- 組み立て -------------------------------------------------------

        private void Rebuild()
        {
            slotElements.Clear();
            list?.Clear();
            partyList?.Clear();
            bag?.Clear();
            bank?.Clear();

            bool weaponShop = mode == Mode.Buy || mode == Mode.Sell;
            Show(tabs, weaponShop);
            tabBuy?.EnableInClassList(SelectedTabClass, mode == Mode.Buy);
            tabSell?.EnableInClassList(SelectedTabClass, mode == Mode.Sell);
            panel.EnableInClassList(BankPanelClass, mode == Mode.Bank);

            Show(list, mode == Mode.Buy || mode == Mode.Gacha);
            Show(partyList, mode == Mode.Sell || mode == Mode.Bank);
            Show(columnB, mode == Mode.Sell || mode == Mode.Bank);
            Show(columnC, mode == Mode.Bank);
            Show(bankGoldLabel, mode == Mode.Bank);
            Show(actionButton, mode != Mode.Bank);

            switch (mode)
            {
                case Mode.Buy:
                    SetHeading("— WEAPON SHOP —", "武器屋", "品揃え", "行を選んで「買う」。買った武器はバッグへ入る");
                    BuildStock();
                    break;
                case Mode.Sell:
                    SetHeading("— WEAPON SHOP —", "武器屋", "仲 間", "売る武器の枠を選んで「売る」");
                    BuildPartySlots();
                    break;
                case Mode.Bank:
                    SetHeading("— BANK —", "倉庫", "仲 間", "クリックで倉庫へ預ける・倉庫から出す");
                    BuildPartySlots();
                    BuildBank();
                    break;
                case Mode.Gacha:
                    SetHeading("— GACHA —", "ガチャ屋", "宝箱", "台を選んで「引く」。出た武器はバッグへ入る");
                    BuildMachines();
                    break;
            }

            RefreshGold();
            RefreshSelection();
        }

        private void SetHeading(string captionText, string titleText, string columnCaption, string hintText)
        {
            if (caption != null) caption.text = captionText;
            if (title != null) title.text = titleText;
            if (captionA != null) captionA.text = columnCaption;
            if (hint != null) hint.text = hintText;
        }

        private static void Show(VisualElement element, bool visible)
        {
            if (element != null) element.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private void BuildStock()
        {
            IReadOnlyList<ItemInstance> items = WeaponShopStock.Items;
            if (items.Count == 0)
            {
                AddEmptyNote("今日の品は売り切れた。ダンジョンから戻るとまた並ぶ。");
                return;
            }

            ShopTable table = ShopTable.Default;
            for (int i = 0; i < items.Count; i++)
            {
                ItemInstance item = items[i];
                int price = ShopRules.BuyPrice(item, table);
                int index = i;
                VisualElement row = CreateRow(item.Icon, InventoryScreen.RankColor(item), item.DisplayName,
                    $"ランク {WeaponRanks.Label(item.Weapon != null ? item.Weapon.Rank : WeaponRank.E)}", $"{price:N0} G", Party.Gold < price);
                row.RegisterCallback<PointerDownEvent>(e =>
                {
                    if (e.button == 0) SelectRow(index);
                });
                row.RegisterCallback<PointerEnterEvent>(_ => ShowItem(item, $"買値 {price:N0} G"));
                row.RegisterCallback<PointerLeaveEvent>(_ => RefreshSelection());
                list.Add(row);
            }
        }

        private void BuildMachines()
        {
            gachaRows.Clear();
            ShopTable table = ShopTable.Default;
            if (table == null || table.Machines.Count == 0)
            {
                AddEmptyNote("台がまだ無い。");
                return;
            }

            List<int> unlocked = MetaUpgrades.GachaTiers;
            for (int i = 0; i < table.Machines.Count; i++)
            {
                ShopTable.Machine machine = table.Machines[i];
                if (machine == null) continue;
                bool open = unlocked.Contains(machine.tier);
                string range = ShopRules.RankRange(machine.weights);
                VisualElement row = CreateRow(null, null, machine.name,
                    open ? $"{range} の武器が出る" : "魂の燭台で解放すると並ぶ", open ? $"{machine.price:N0} G" : "—", open && Party.Gold < machine.price);
                row.SetEnabled(open);
                int rowIndex = gachaRows.Count;
                gachaRows.Add(machine.tier);
                if (open)
                {
                    row.RegisterCallback<PointerDownEvent>(e =>
                    {
                        if (e.button == 0) SelectRow(rowIndex);
                    });
                }
                list.Add(row);
                if (open && machine.tier == selectedTier) selectedRow = rowIndex;
            }
        }

        private void AddEmptyNote(string text)
        {
            var note = new Label(text);
            note.AddToClassList("shop__empty");
            list.Add(note);
        }

        private VisualElement CreateRow(Texture2D icon, Color? rank, string name, string sub, string price, bool short_)
        {
            var row = new VisualElement();
            row.AddToClassList("shop-row");
            row.EnableInClassList(ShortRowClass, short_);

            // 絵の無い行（ガチャの台）は枠を出さない。
            if (icon != null)
            {
                VisualElement slot = ItemSlot.Create("row-slot", null);
                slot.pickingMode = PickingMode.Ignore;
                ItemSlot.SetItem(slot, icon, rank);
                row.Add(slot);
            }

            var text = new VisualElement { pickingMode = PickingMode.Ignore };
            text.AddToClassList("shop-row__text");
            var nameLabel = new Label(name) { pickingMode = PickingMode.Ignore };
            nameLabel.AddToClassList("shop-row__name");
            nameLabel.AddToClassList("rpg-bold");
            if (rank.HasValue) nameLabel.style.color = rank.Value;
            text.Add(nameLabel);
            var subLabel = new Label(sub) { pickingMode = PickingMode.Ignore };
            subLabel.AddToClassList("shop-row__sub");
            text.Add(subLabel);
            row.Add(text);

            var priceLabel = new Label(price) { pickingMode = PickingMode.Ignore };
            priceLabel.AddToClassList("shop-row__price");
            priceLabel.AddToClassList("rpg-deco-bold");
            row.Add(priceLabel);
            return row;
        }

        private void BuildPartySlots()
        {
            PartyGroup party = Party;
            for (int i = 0; i < party.Members.Count; i++)
            {
                PartyMember member = party.Members[i];
                if (member == null) continue;

                VisualElement card = InventoryScreen.CreateCardElement($"shop-card-{i}", out VisualElement hand);
                InventoryScreen.FillCard(card, member, i);
                Inventory items = member.Inventory != null ? member.Inventory.Inventory : null;
                for (int k = 0; items != null && k < PlayerHotbar.SlotCount && k < items.Count; k++)
                {
                    VisualElement slot = CreateSlot(new SlotRef(items, k), (k + 1).ToString());
                    slot.AddToClassList("party-card__slot");
                    hand.Add(slot);
                }
                partyList.Add(card);
            }

            partyList.style.width = InventoryScreen.ColumnCount(partyList.childCount) * InventoryScreen.CardColumnWidth;

            Inventory shared = party.Bag;
            for (int i = 0; i < shared.Count; i++) bag.Add(CreateSlot(new SlotRef(shared, i), null));
        }

        private void BuildBank()
        {
            Inventory stored = BankStore.Items;
            for (int i = 0; i < stored.Count; i++) bank.Add(CreateSlot(new SlotRef(stored, i), null));
            if (stored.Count == 0)
            {
                var note = new Label("倉庫の枠がまだ無い。");
                note.AddToClassList("shop__empty");
                bank.Add(note);
            }
        }

        private VisualElement CreateSlot(SlotRef at, string number)
        {
            ItemInstance item = at.Item;
            VisualElement element = ItemSlot.Create($"shop-slot-{slotElements.Count}", number);
            ItemSlot.SetItem(element, item?.Icon, InventoryScreen.RankColor(item));
            element.EnableInClassList(EmptySlotClass, item == null);
            element.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button == 0) OnSlotClicked(at);
            });
            element.RegisterCallback<PointerEnterEvent>(_ =>
            {
                ItemInstance hovered = at.Item;
                if (hovered != null) ShowItem(hovered, mode == Mode.Sell ? $"売値 {SellPrice(hovered):N0} G" : null);
            });
            element.RegisterCallback<PointerLeaveEvent>(_ => RefreshSelection());
            slotElements[element] = at;
            return element;
        }

        // ---- 選ぶ ----------------------------------------------------------

        private void SelectRow(int index)
        {
            selectedRow = index;
            if (mode == Mode.Gacha && index >= 0 && index < gachaRows.Count) selectedTier = gachaRows[index];
            GameAudio.Instance?.PlayUi(UiSound.Pick);
            SetMessage(string.Empty);
            RefreshSelection();
        }

        private void OnSlotClicked(SlotRef at)
        {
            if (mode == Mode.Bank)
            {
                MoveItem(at);
                return;
            }

            if (mode != Mode.Sell || at.Item == null) return;
            bool same = selectedSlot.HasValue && selectedSlot.Value.Items == at.Items && selectedSlot.Value.Index == at.Index;
            selectedSlot = same ? (SlotRef?)null : at;
            GameAudio.Instance?.PlayUi(same ? UiSound.Back : UiSound.Pick);
            SetMessage(string.Empty);
            RefreshSelection();
        }

        /// <summary>選んでいる物を枠・行の見た目と情報欄・決定ボタンに写す。</summary>
        private void RefreshSelection()
        {
            if (list != null)
            {
                int rowIndex = 0;
                foreach (VisualElement child in list.Children())
                {
                    if (!child.ClassListContains("shop-row")) continue;
                    child.EnableInClassList(SelectedRowClass, rowIndex == selectedRow);
                    rowIndex++;
                }
            }

            foreach (KeyValuePair<VisualElement, SlotRef> pair in slotElements)
            {
                bool selected = selectedSlot.HasValue && selectedSlot.Value.Items == pair.Value.Items && selectedSlot.Value.Index == pair.Value.Index;
                pair.Key.EnableInClassList(SelectedSlotClass, selected);
            }

            switch (mode)
            {
                case Mode.Buy:
                {
                    ItemInstance item = SelectedStock();
                    int price = ShopRules.BuyPrice(item, ShopTable.Default);
                    ShowItem(item, item != null ? $"買値 {price:N0} G" : null);
                    SetAction(item != null ? $"買う（{price:N0} G）" : "買う", item != null);
                    break;
                }
                case Mode.Sell:
                {
                    ItemInstance item = selectedSlot?.Item;
                    int price = SellPrice(item);
                    ShowItem(item, item != null ? $"売値 {price:N0} G" : null);
                    SetAction(item != null ? $"売る（{price:N0} G）" : "売る", item != null);
                    break;
                }
                case Mode.Gacha:
                {
                    ShopTable.Machine machine = SelectedMachine();
                    ShowMachine(machine);
                    SetAction(machine != null ? $"引く（{machine.price:N0} G）" : "引く", machine != null);
                    break;
                }
                default:
                    ShowItem(null, null);
                    break;
            }
        }

        private ItemInstance SelectedStock() =>
            selectedRow >= 0 && selectedRow < WeaponShopStock.Items.Count ? WeaponShopStock.Items[selectedRow] : null;

        private ShopTable.Machine SelectedMachine()
        {
            if (selectedRow < 0 || selectedRow >= gachaRows.Count) return null;
            int tier = gachaRows[selectedRow];
            return MetaUpgrades.GachaTiers.Contains(tier) ? ShopTable.Default?.MachineOf(tier) : null;
        }

        private void SetAction(string text, bool enabled)
        {
            if (actionButton == null) return;
            actionButton.text = text;
            actionButton.SetEnabled(enabled);
        }

        private void ShowItem(ItemInstance item, string priceLine)
        {
            if (details == null) return;
            details.EnableInClassList("inventory__details--empty", item == null);
            if (detailsTitle != null) detailsTitle.text = item != null ? item.DisplayName : string.Empty;
            if (detailsBody != null)
            {
                string body = item != null ? item.DetailTextForLeader() : string.Empty;
                if (item != null && !string.IsNullOrEmpty(priceLine)) body = $"<color=#F8DC96>{priceLine}</color>\n{body}";
                detailsBody.text = body;
            }
            SetDetailsIcon(item?.Icon, InventoryScreen.RankColor(item));
        }

        private void ShowMachine(ShopTable.Machine machine)
        {
            if (details == null) return;
            details.EnableInClassList("inventory__details--empty", machine == null);
            if (detailsTitle != null) detailsTitle.text = machine != null ? machine.name : string.Empty;
            if (detailsBody != null) detailsBody.text = machine != null ? MachineText(machine) : string.Empty;
            SetDetailsIcon(null, null);
        }

        /// <summary>台の説明。1 回の値段と、ランクごとの出やすさ（%）。</summary>
        private static string MachineText(ShopTable.Machine machine)
        {
            float total = 0f;
            foreach (float w in machine.weights) total += Mathf.Max(0f, w);
            var text = new System.Text.StringBuilder();
            text.Append($"<color=#F8DC96>1 回 {machine.price:N0} G</color>");
            WeaponRankTable ranks = WeaponRankTable.Default;
            for (int i = 0; i < machine.weights.Length && i < ShopCsv.RankCount; i++)
            {
                if (machine.weights[i] <= 0f || total <= 0f) continue;
                var rank = (WeaponRank)i;
                string label = WeaponRanks.Label(rank);
                if (ranks != null) label = $"<color=#{ColorUtility.ToHtmlStringRGB(ranks.ColorOf(rank))}>{label}</color>";
                text.Append($"\nランク {label}　{machine.weights[i] / total * 100f:0.#}%");
            }
            return text.ToString();
        }

        private void SetDetailsIcon(Texture2D icon, Color? rank)
        {
            if (detailsIcon == null) return;
            detailsIcon.style.backgroundImage = icon != null ? new StyleBackground(icon) : new StyleBackground(StyleKeyword.None);
            ItemSlot.SetRankGlow(detailsIcon.parent, rank);
        }

        // ---- 売り買い ------------------------------------------------------

        private void DoAction()
        {
            switch (mode)
            {
                case Mode.Buy: Buy(); break;
                case Mode.Sell: Sell(); break;
                case Mode.Gacha: Draw(); break;
            }
        }

        private void Buy()
        {
            ItemInstance item = SelectedStock();
            if (item == null) return;
            int price = ShopRules.BuyPrice(item, ShopTable.Default);
            if (Party.Gold < price)
            {
                Deny("ゴールドが足りない");
                return;
            }
            if (!HasRoom())
            {
                Deny("バッグも手持ちも埋まっている");
                return;
            }

            Party.TrySpendGold(price);
            WeaponShopStock.Take(selectedRow);
            Give(item);
            selectedRow = -1;
            Done($"{item.DisplayName} を買った");
            Rebuild();
            Reveal(item, null);
        }

        private void Sell()
        {
            if (!selectedSlot.HasValue) return;
            SlotRef at = selectedSlot.Value;
            ItemInstance item = at.Item;
            if (item == null) return;

            int price = SellPrice(item);
            at.Items.RemoveAt(at.Index);
            Party.AddGold(price);
            selectedSlot = null;
            Done($"{item.DisplayName} を {price:N0} G で売った");
            Rebuild();
        }

        private void Draw()
        {
            ShopTable.Machine machine = SelectedMachine();
            if (machine == null) return;
            if (Party.Gold < machine.price)
            {
                Deny("ゴールドが足りない");
                return;
            }
            if (!HasRoom())
            {
                Deny("バッグも手持ちも埋まっている");
                return;
            }

            ItemInstance item = ShopRules.RollWeapon(machine.weights, EnemyDropTable.Default, random);
            if (item == null)
            {
                Deny("この台から出る武器が無い");
                return;
            }

            Party.TrySpendGold(machine.price);
            Give(item);
            Done($"{item.DisplayName} が出た！");
            Rebuild();
            Reveal(item, "引いた武器はバッグへ入れた");
            GameAudio.Instance?.PlayUi(UiSound.Reveal);
        }

        /// <summary>出た・買った武器を情報欄に出して光らせる。</summary>
        private void Reveal(ItemInstance item, string note)
        {
            ShowItem(item, note);
            UiTransitions.Flash(details, "shop-details--reveal", 220);
        }

        private static int SellPrice(ItemInstance item) => item != null ? item.SellPrice(MetaUpgrades.SellPriceMultiplier) : 0;

        /// <summary>バッグか先頭の手持ちに空きがあるか。</summary>
        private static bool HasRoom() => InventoryTransfer.FirstEmpty(Party.Bag) >= 0 || InventoryTransfer.FirstEmpty(LeaderHand) >= 0;

        private static Inventory LeaderHand
        {
            get
            {
                PartyMember leader = Party != null ? Party.Leader : null;
                return leader != null && leader.Inventory != null ? leader.Inventory.Inventory : null;
            }
        }

        /// <summary>バッグへ、埋まっていれば先頭の手持ちへ入れる。入れられたら真。</summary>
        private static bool Give(ItemInstance item)
        {
            int at = InventoryTransfer.FirstEmpty(Party.Bag);
            if (at >= 0)
            {
                Party.Bag.Place(at, item);
                return true;
            }

            Inventory hand = LeaderHand;
            at = InventoryTransfer.FirstEmpty(hand);
            if (at < 0) return false;
            hand.Place(at, item);
            return true;
        }

        // ---- 倉庫 ----------------------------------------------------------

        private void MoveItem(SlotRef at)
        {
            ItemInstance item = at.Item;
            if (item == null) return;

            Inventory stored = BankStore.Items;
            if (at.Items == stored)
            {
                Inventory target = InventoryTransfer.FirstEmpty(Party.Bag) >= 0 ? Party.Bag : LeaderHand;
                int to = InventoryTransfer.FirstEmpty(target);
                if (to < 0)
                {
                    Deny("バッグも手持ちも埋まっている");
                    return;
                }
                InventoryTransfer.Move(stored, at.Index, target, to);
                GameAudio.Instance?.PlayUi(UiSound.ToBag);
            }
            else
            {
                int to = InventoryTransfer.FirstEmpty(stored);
                if (to < 0)
                {
                    Deny("倉庫が埋まっている");
                    return;
                }
                InventoryTransfer.Move(at.Items, at.Index, stored, to);
                GameAudio.Instance?.PlayUi(UiSound.Place);
            }

            BankStore.Save();
            SaveRun();
            SetMessage(string.Empty);
            Rebuild();
            ShowItem(item, null);
        }

        private void MoveGold(bool toBank, bool all)
        {
            if (mode != Mode.Bank) return;
            long have = toBank ? Party.Gold : BankStore.Gold;
            long amount = all ? have : System.Math.Min(goldStep, have);
            if (amount <= 0)
            {
                Deny(toBank ? "手持ちのゴールドが無い" : "倉庫にゴールドが無い");
                return;
            }

            if (toBank)
            {
                Party.TrySpendGold(amount);
                BankStore.SetGold(BankStore.Gold + amount);
            }
            else
            {
                BankStore.SetGold(BankStore.Gold - amount);
                Party.AddGold(amount);
            }

            BankStore.Save();
            Done(toBank ? $"{amount:N0} G 預けた" : $"{amount:N0} G 引き出した");
            RefreshGold();
        }

        // ---- 表示 ----------------------------------------------------------

        private void RefreshGold()
        {
            if (goldLabel != null) goldLabel.text = $"所持金 {Party.Gold:N0} G";
            if (bankGoldLabel != null) bankGoldLabel.text = $"倉庫 {BankStore.Gold:N0} G";
        }

        /// <summary>ゴールドが動いた。音を鳴らして所持金を光らせ、オートセーブを書く。</summary>
        private void Done(string text)
        {
            GameAudio.Instance?.PlayUi(UiSound.Coin);
            SetMessage(text, ok: true);
            RefreshGold();
            UiTransitions.Flash(goldLabel, "is-flash", 200);
            if (mode == Mode.Bank) UiTransitions.Flash(bankGoldLabel, "is-flash", 200);
            SaveRun();
        }

        private void Deny(string text)
        {
            GameAudio.Instance?.PlayUi(UiSound.Denied);
            SetMessage(text, denied: true);
            UiTransitions.Flash(goldLabel, "shop__gold--denied", 300);
        }

        private void SetMessage(string text, bool ok = false, bool denied = false)
        {
            if (message == null) return;
            message.text = text;
            message.EnableInClassList("shop__message--ok", ok);
            message.EnableInClassList("shop__message--denied", denied);
        }

        private static void SaveRun()
        {
            GameSave save = GameFlow.Instance != null ? GameFlow.Instance.Save : null;
            if (save != null) save.SaveNow();
        }
    }
}

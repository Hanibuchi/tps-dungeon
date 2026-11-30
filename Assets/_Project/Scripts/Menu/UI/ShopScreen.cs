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
    /// 店の中で開く画面。Shop.uxml を UIDocument に差して、パーティーの操作台の子に置く。
    /// - 武器屋の店主（<see cref="ShopKind.Sell"/>）: 仲間の手持ちとバッグの枠をクリックで選び（何本でも。もう一度クリックで外す）、まとめて「売る」。売値は <see cref="ItemInstance.SellPrice"/>（魂の強化の上乗せ込み）。
    /// - 金庫（<see cref="ShopKind.Vault"/>）: 手持ちのゴールドを金庫（<see cref="BankStore"/>）へ預ける・引き出す。金庫の分は転生しても残る。
    /// 倉庫の箱（<see cref="ShopKind.Storage"/>）はインベントリ画面が倉庫の列を足して開く（<see cref="InventoryScreen.OpenStorage"/>）。
    /// 武器屋の品とガチャの宝箱は画面を開かず、その場で買う・引く（Party の ShopWeaponOffer・GachaChest）。
    /// ゴールドが動いたら、その場でオートセーブを書く。開いている間はゲームを止める（<see cref="GamePauser"/>）。開いたのと同じインタラクトのキーか Esc（UI/Cancel）で閉じる。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(UIDocument))]
    [AddComponentMenu("TPS Dungeon/Shop Screen")]
    public sealed class ShopScreen : MonoBehaviour
    {
        private const string SelectedSlotClass = "shop-slot--selected";
        private const string EmptySlotClass = "shop-slot--empty";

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

        private UIDocument document;
        private VisualElement scrim;
        private VisualElement panel;
        private Label caption;
        private Label title;
        private Label goldLabel;
        private VisualElement sellPage;
        private VisualElement vaultPage;
        private VisualElement partyList;
        private VisualElement bag;
        private VisualElement details;
        private VisualElement detailsIcon;
        private Label detailsTitle;
        private Label detailsBody;
        private Label vaultHand;
        private Label vaultSafe;
        private Label message;
        private Button actionButton;
        private Label hint;
        private InputAction cancelAction;
        private InputAction interactAction;
        private GamePauser pauser;
        private int openedFrame = -1;

        private ShopKind kind;
        private readonly List<SlotRef> selected = new List<SlotRef>();
        private readonly Dictionary<VisualElement, SlotRef> slotElements = new Dictionary<VisualElement, SlotRef>();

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
            goldLabel = root.Q<Label>("gold");
            sellPage = root.Q<VisualElement>("sell-page");
            vaultPage = root.Q<VisualElement>("vault-page");
            partyList = root.Q<VisualElement>("party-list");
            bag = root.Q<VisualElement>("bag");
            details = root.Q<VisualElement>("details");
            detailsIcon = root.Q<VisualElement>("details-icon");
            detailsTitle = root.Q<Label>("details-title");
            detailsBody = root.Q<Label>("details-body");
            vaultHand = root.Q<Label>("vault-hand");
            vaultSafe = root.Q<Label>("vault-safe");
            message = root.Q<Label>("message");
            actionButton = root.Q<Button>("action-button");
            hint = root.Q<Label>("hint");

            if (actionButton != null) actionButton.clicked += Sell;
            Bind(root, "deposit-100", () => MoveGold(toVault: true, 100));
            Bind(root, "deposit-1000", () => MoveGold(toVault: true, 1000));
            Bind(root, "deposit-all", () => MoveGold(toVault: true, long.MaxValue));
            Bind(root, "withdraw-100", () => MoveGold(toVault: false, 100));
            Bind(root, "withdraw-1000", () => MoveGold(toVault: false, 1000));
            Bind(root, "withdraw-all", () => MoveGold(toVault: false, long.MaxValue));

            // 自分で音を鳴らすボタンは、押したときのクリック音を重ねない。
            UiSoundHooks.Silence(actionButton);
            UiSoundHooks.Attach(root);

            UiTransitions.HideImmediately(scrim);
            UiTransitions.HideImmediately(panel);
        }

        private static void Bind(VisualElement root, string name, System.Action action)
        {
            var button = root.Q<Button>(name);
            if (button == null) return;
            // 押したあとにフォーカスが残ると、選んだままの見た目（:focus）になるので、フォーカスを取らせない。
            button.focusable = false;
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
            interactAction = InteractCloseKey.Find(playerInput);
        }

        private void Update()
        {
            if (!IsOpen || Time.frameCount == openedFrame) return;
            if ((cancelAction != null && cancelAction.WasPressedThisFrame()) || InteractCloseKey.WasPressedThisFrame(interactAction)) Close();
        }

        private void LateUpdate() => Pauser.KeepCursorFree();

        private void OnCounterOpened(ShopCounter counter)
        {
            if (counter != null && (counter.Kind == ShopKind.Sell || counter.Kind == ShopKind.Vault)) Open(counter.Kind);
        }

        // ---- 開け閉め -------------------------------------------------------

        private void Open(ShopKind opening)
        {
            if (IsOpen || panel == null || Party == null || !GamePauser.CanPause) return;

            openedFrame = Time.frameCount;
            Pauser.Pause();
            kind = opening;
            selected.Clear();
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

        // ---- 組み立て -------------------------------------------------------

        private void Rebuild()
        {
            slotElements.Clear();
            partyList?.Clear();
            bag?.Clear();

            bool sell = kind == ShopKind.Sell;
            Show(sellPage, sell);
            Show(vaultPage, !sell);
            Show(actionButton, sell);
            Show(goldLabel, sell);

            if (sell)
            {
                SetHeading("— WEAPON SHOP —", "武器を売る", "売る武器の枠をクリックで選ぶ（何本でも・もう一度で外す）。選んだらまとめて「売る」");
                BuildPartySlots();
            }
            else
            {
                SetHeading("— VAULT —", "金庫", "金庫に預けたゴールドは、転生しても失われない");
            }

            RefreshGold();
            RefreshSelection();
        }

        private void SetHeading(string captionText, string titleText, string hintText)
        {
            if (caption != null) caption.text = captionText;
            if (title != null) title.text = titleText;
            if (hint != null) hint.text = $"{hintText}\n{CloseHint()}";
        }

        /// <summary>閉じ方の案内（キー設定で変えたキーを出す）。</summary>
        private string CloseHint()
        {
            string scheme = playerInput != null ? playerInput.currentControlScheme : null;
            return $"{InteractCloseKey.KeyText(interactAction, scheme)} か {InteractCloseKey.KeyText(cancelAction, scheme)} で閉じる";
        }

        private static void Show(VisualElement element, bool visible)
        {
            if (element != null) element.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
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

            // 巻き取るので 1 列に並べる。
            partyList.style.width = InventoryScreen.CardColumnWidth;

            Inventory shared = party.Bag;
            for (int i = 0; i < shared.Count; i++) bag.Add(CreateSlot(new SlotRef(shared, i), null));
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
                if (hovered != null) ShowItem(hovered);
            });
            element.RegisterCallback<PointerLeaveEvent>(_ => RefreshSelection());
            slotElements[element] = at;
            return element;
        }

        // ---- 売る ----------------------------------------------------------

        private void OnSlotClicked(SlotRef at)
        {
            if (at.Item == null) return;
            int index = IndexOfSelected(at);
            if (index >= 0) selected.RemoveAt(index);
            else selected.Add(at);
            GameAudio.Instance?.PlayUi(index >= 0 ? UiSound.Back : UiSound.Pick);
            SetMessage(string.Empty);
            RefreshSelection();
            if (index < 0) ShowItem(at.Item);
        }

        private int IndexOfSelected(SlotRef at)
        {
            for (int i = 0; i < selected.Count; i++)
            {
                if (selected[i].Items == at.Items && selected[i].Index == at.Index) return i;
            }
            return -1;
        }

        /// <summary>選んだ物の売値の合計。</summary>
        private int SelectedTotal()
        {
            int total = 0;
            foreach (SlotRef at in selected) total += SellPrice(at.Item);
            return total;
        }

        private void RefreshSelection()
        {
            // 売ったり動いたりして空いた枠は選びから外す。
            selected.RemoveAll(at => at.Item == null);
            foreach (KeyValuePair<VisualElement, SlotRef> pair in slotElements)
            {
                pair.Key.EnableInClassList(SelectedSlotClass, IndexOfSelected(pair.Value) >= 0);
            }

            ShowItem(selected.Count > 0 ? selected[selected.Count - 1].Item : null);
            if (actionButton != null)
            {
                actionButton.text = selected.Count switch
                {
                    0 => "売る",
                    1 => $"売る（{SelectedTotal():N0} G）",
                    _ => $"{selected.Count} 本まとめて売る（{SelectedTotal():N0} G）",
                };
                actionButton.SetEnabled(selected.Count > 0);
            }
        }

        private void ShowItem(ItemInstance item)
        {
            if (details == null) return;
            details.EnableInClassList("inventory__details--empty", item == null);
            if (detailsTitle != null) detailsTitle.text = item != null ? item.DisplayName : string.Empty;
            if (detailsBody != null)
            {
                detailsBody.text = item != null ? $"<color=#F8DC96>売値 {SellPrice(item):N0} G</color>\n{item.DetailTextForLeader()}" : string.Empty;
            }
            if (detailsIcon != null)
            {
                detailsIcon.style.backgroundImage = item != null && item.Icon != null ? new StyleBackground(item.Icon) : new StyleBackground(StyleKeyword.None);
                ItemSlot.SetRankGlow(detailsIcon.parent, InventoryScreen.RankColor(item));
            }
        }

        private void Sell()
        {
            if (kind != ShopKind.Sell || selected.Count == 0) return;

            int total = 0;
            int count = 0;
            string first = null;
            foreach (SlotRef at in selected)
            {
                ItemInstance item = at.Item;
                if (item == null) continue;
                total += SellPrice(item);
                first ??= item.DisplayName;
                count++;
                at.Items.RemoveAt(at.Index);
            }
            selected.Clear();
            if (count == 0) return;

            Party.AddGold(total);
            Done(count == 1 ? $"{first} を {total:N0} G で売った" : $"{count} 本を {total:N0} G で売った");
            Rebuild();
        }

        private static int SellPrice(ItemInstance item) => item != null ? item.SellPrice(MetaUpgrades.SellPriceMultiplier) : 0;

        // ---- 金庫 ----------------------------------------------------------

        private void MoveGold(bool toVault, long step)
        {
            if (kind != ShopKind.Vault) return;
            long have = toVault ? Party.Gold : BankStore.Gold;
            long amount = System.Math.Min(step, have);
            if (amount <= 0)
            {
                Deny(toVault ? "手持ちのゴールドが無い" : "金庫にゴールドが無い");
                return;
            }

            if (toVault)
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
            Done(toVault ? $"{amount:N0} G 預けた" : $"{amount:N0} G 引き出した");
            UiTransitions.Flash(vaultHand, "is-flash", 200);
            UiTransitions.Flash(vaultSafe, "is-flash", 200);
        }

        // ---- 表示 ----------------------------------------------------------

        private void RefreshGold()
        {
            if (goldLabel != null) goldLabel.text = $"所持金 {Party.Gold:N0} G";
            if (vaultHand != null) vaultHand.text = $"{Party.Gold:N0} G";
            if (vaultSafe != null) vaultSafe.text = $"{BankStore.Gold:N0} G";
        }

        /// <summary>ゴールドが動いた。音を鳴らして所持金を光らせ、オートセーブを書く。</summary>
        private void Done(string text)
        {
            GameAudio.Instance?.PlayUi(UiSound.Coin);
            SetMessage(text, ok: true);
            RefreshGold();
            UiTransitions.Flash(goldLabel, "is-flash", 200);
            GameSave save = GameFlow.Instance != null ? GameFlow.Instance.Save : null;
            if (save != null) save.SaveNow();
        }

        private void Deny(string text)
        {
            GameAudio.Instance?.PlayUi(UiSound.Denied);
            SetMessage(text, denied: true);
            UiTransitions.Flash(kind == ShopKind.Vault ? vaultHand : goldLabel, "shop__gold--denied", 300);
        }

        private void SetMessage(string text, bool ok = false, bool denied = false)
        {
            if (message == null) return;
            message.text = text;
            message.EnableInClassList("shop__message--ok", ok);
            message.EnableInClassList("shop__message--denied", denied);
        }
    }
}

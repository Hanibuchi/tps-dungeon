using TpsDungeon.Items;
using TpsDungeon.Map.Runtime;
using TpsDungeon.Progression;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace TpsDungeon.Party.Editor
{
    /// <summary>
    /// お金と店を確かめるためのウィンドウ（Tools/TPS Dungeon/デバッグ/お金と店のデバッグ）。
    /// - 手持ちのゴールド（Play 中だけ。ラン中の状態なので run.json に書く）を足す・引く・0 にする。
    /// - 金庫のゴールドを足す・引く・0 にする。倉庫の中身を全部消す。Play していなくても使え、本物の保存（bank.json）に書く。
    /// - Play 中は、武器屋の品を並べ直す（武器屋の中に居れば入り直して並べ直す）、ガチャの引いたまま拾っていない武器を消す。
    /// </summary>
    public sealed class CurrencyDebugWindow : EditorWindow
    {
        private Label status;
        private IntegerField amount;
        private VisualElement handRow;
        private Button restockButton;
        private Button pendingButton;

        [MenuItem("Tools/TPS Dungeon/デバッグ/お金と店のデバッグ", false, 3)]
        public static void Open()
        {
            var window = GetWindow<CurrencyDebugWindow>();
            window.titleContent = new GUIContent("お金と店のデバッグ");
            window.minSize = new Vector2(320f, 260f);
        }

        private void OnEnable() => EditorApplication.playModeStateChanged += OnPlayModeChanged;

        private void OnDisable() => EditorApplication.playModeStateChanged -= OnPlayModeChanged;

        /// <summary>Play で書き換わった保存を、Play を抜けたら読み直す（古い中身で上書きしないように）。</summary>
        private static void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.EnteredEditMode) BankStore.Reload();
        }

        private void CreateGUI()
        {
            VisualElement root = rootVisualElement;
            root.style.paddingLeft = 8;
            root.style.paddingRight = 8;
            root.style.paddingTop = 8;

            status = new Label { style = { whiteSpace = WhiteSpace.Normal, marginBottom = 6 } };
            root.Add(status);

            amount = new IntegerField("量") { value = 1000 };
            amount.labelElement.style.minWidth = 50;
            root.Add(amount);

            root.Add(Heading("手持ち（Play 中・転生で失う）"));
            handRow = Row();
            handRow.Add(new Button(() => AddHand(amount.value)) { text = "足す", style = { flexGrow = 1 } });
            handRow.Add(new Button(() => AddHand(-amount.value)) { text = "引く", style = { flexGrow = 1 } });
            handRow.Add(new Button(() => SetHand(0)) { text = "0 にする", style = { flexGrow = 1 } });
            root.Add(handRow);

            root.Add(Heading("金庫（転生しても残る）"));
            var vaultRow = Row();
            vaultRow.Add(new Button(() => SetVault(BankStore.Gold + amount.value)) { text = "足す", style = { flexGrow = 1 } });
            vaultRow.Add(new Button(() => SetVault(BankStore.Gold - amount.value)) { text = "引く", style = { flexGrow = 1 } });
            vaultRow.Add(new Button(() => SetVault(0)) { text = "0 にする", style = { flexGrow = 1 } });
            root.Add(vaultRow);

            root.Add(Heading("倉庫・店"));
            root.Add(new Button(ClearStorage) { text = "倉庫の中身を全部消す（金庫のゴールドはそのまま）" });
            restockButton = new Button(Restock) { text = "武器屋の品を並べ直す（Play 中）", tooltip = "次に武器屋に入ったときに並べ直す。武器屋の中に居れば入り直す。" };
            root.Add(restockButton);
            pendingButton = new Button(ClearPending) { text = "ガチャの引いたまま拾っていない武器を消す（Play 中）" };
            root.Add(pendingButton);

            root.schedule.Execute(Refresh).Every(250);
            Refresh();
        }

        private static Label Heading(string text) => new Label(text) { style = { marginTop = 8, unityFontStyleAndWeight = FontStyle.Bold } };

        private static VisualElement Row() => new VisualElement { style = { flexDirection = FlexDirection.Row, marginBottom = 2 } };

        private static Party CurrentParty => EditorApplication.isPlaying ? Party.Current : null;

        private void Refresh()
        {
            if (status == null) return;

            Party party = CurrentParty;
            Inventory stored = BankStore.Items;
            int used = 0;
            for (int i = 0; i < stored.Count; i++)
            {
                if (stored[i] != null) used++;
            }

            int remaining = 0;
            foreach (ItemInstance item in WeaponShopStock.Items)
            {
                if (item != null) remaining++;
            }

            int pending = 0;
            for (int tier = 1; tier <= 3; tier++)
            {
                if (GachaPending.TryGet(tier, out _)) pending++;
            }

            status.text = $"手持ち: {(party != null ? $"{party.Gold:N0} G" : "（Play 中だけ）")}　金庫: {BankStore.Gold:N0} G"
                + $"\n倉庫: {used} / {stored.Count} 枠（強化で {MetaUpgrades.BankSlots} 枠）"
                + $"\n武器屋の品: {(WeaponShopStock.Stocked ? $"残り {remaining} / {WeaponShopStock.Items.Count}" : "次に入ったら並べる")}"
                + $"\nガチャの拾っていない武器: {pending} 台";

            handRow.SetEnabled(party != null);
            restockButton.SetEnabled(EditorApplication.isPlaying);
            pendingButton.SetEnabled(EditorApplication.isPlaying && pending > 0);
        }

        private static void AddHand(long delta)
        {
            Party party = CurrentParty;
            if (party == null) return;
            party.SetGold(party.Gold + delta);
            SaveRun();
        }

        private static void SetHand(long value)
        {
            Party party = CurrentParty;
            if (party == null) return;
            party.SetGold(value);
            SaveRun();
        }

        private static void SetVault(long value)
        {
            BankStore.SetGold(value);
            BankStore.Save();
        }

        private static void ClearStorage()
        {
            if (!EditorUtility.DisplayDialog("倉庫を消す", "倉庫に預けた持ち物を全部消す。金庫のゴールドはそのまま。", "消す", "やめる")) return;
            Inventory stored = BankStore.Items;
            for (int i = 0; i < stored.Count; i++) stored.Place(i, null);
            BankStore.Save();
        }

        private static void Restock()
        {
            WeaponShopStock.Invalidate();
            if (EditorApplication.isPlaying && SceneManager.GetActiveScene().name == SceneTravel.WeaponShopScene)
            {
                SceneTravel.Go(SceneTravel.WeaponShopScene);
                return;
            }
            SaveRun();
        }

        private static void ClearPending()
        {
            GachaPending.ClearAll();
            SaveRun();
            // 開いたままの宝箱は、入り直すと閉じた状態から始まる。
            if (SceneManager.GetActiveScene().name == SceneTravel.GachaScene) SceneTravel.Go(SceneTravel.GachaScene);
        }

        private static void SaveRun()
        {
            if (!EditorApplication.isPlaying) return;
            GameSave save = GameFlow.Instance != null ? GameFlow.Instance.Save : null;
            if (save != null) save.SaveNow();
        }
    }
}

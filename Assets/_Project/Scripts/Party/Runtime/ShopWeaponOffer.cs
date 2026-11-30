using TpsDungeon.Audio.Data;
using TpsDungeon.Audio.Runtime;
using TpsDungeon.Interaction;
using TpsDungeon.Items;
using UnityEngine;

namespace TpsDungeon.Party
{
    /// <summary>
    /// 武器屋の机に並んだ品 1 つ。照準を合わせると右の情報欄に武器の説明と買値が出て、インタラクトで買う（手持ち、埋まっていればバッグへ入る）。
    /// ゴールドが足りない・持ちきれないときも案内は出したまま、理由を案内に出す。買ったら品の並び（地上は <see cref="WeaponShopStock"/>、ダンジョンは置いた側の並び）から外して消える。
    /// 置くのは <see cref="WeaponShopDisplay"/>。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ShopWeaponOffer : MonoBehaviour, IInteractable, IInteractableDetails
    {
        private int index;
        private ItemInstance item;
        private PlayerInventory lastInventory;
        private System.Action<int> taken;

        public int Index => index;

        public ItemInstance Item => item;

        /// <param name="onTaken">買われたときに並びから外す処理。null なら地上の武器屋の並び（WeaponShopStock）から外す。</param>
        public void Setup(int stockIndex, ItemInstance offered, System.Action<int> onTaken = null)
        {
            index = stockIndex;
            item = offered;
            taken = onTaken;
        }

        private int Price => ShopRules.BuyPrice(item, ShopTable.Default);

        private static long Gold => Party.Current != null ? Party.Current.Gold : 0;

        public string PromptLabel
        {
            get
            {
                if (Gold < Price) return $"ゴールドが足りない（{Price:N0} G）";
                if (lastInventory != null && !lastInventory.HasSpace) return "持ちきれない";
                return $"買う（{Price:N0} G）";
            }
        }

        public bool CanInteract(GameObject interactor)
        {
            if (item == null || interactor == null) return false;
            lastInventory = interactor.GetComponent<PlayerInventory>();
            return lastInventory != null;
        }

        public void Interact(GameObject interactor)
        {
            if (!CanInteract(interactor) || Party.Current == null) return;
            int price = Price;
            if (Gold < price || !lastInventory.HasSpace)
            {
                GameAudio.Instance?.PlayUi(UiSound.Denied);
                return;
            }

            if (!lastInventory.TryAdd(item))
            {
                GameAudio.Instance?.PlayUi(UiSound.Denied);
                return;
            }

            Party.Current.TrySpendGold(price);
            if (taken != null) taken(index);
            else WeaponShopStock.Take(index);
            item = null;
            GameAudio.Instance?.PlayUi(UiSound.Coin);
            GameSave save = GameFlow.Instance != null ? GameFlow.Instance.Save : null;
            if (save != null) save.SaveNow();

            // 同じフレームにもう一度買われないよう、判定から先に外す。
            foreach (Collider c in GetComponentsInChildren<Collider>()) c.enabled = false;
            Destroy(gameObject);
        }

        public string DetailTitle => item != null ? item.DisplayName : string.Empty;

        public string DetailBody => item != null ? $"<color=#F8DC96>買値 {Price:N0} G</color>\n{item.DetailTextForLeader()}" : string.Empty;

        public Texture2D DetailIcon => item != null ? item.Icon : null;

        public Color? DetailBackground => item != null && item.TryGetRankColor(out Color color) ? color : (Color?)null;
    }
}

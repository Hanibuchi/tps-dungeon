using TpsDungeon.Audio.Data;
using TpsDungeon.Audio.Runtime;
using TpsDungeon.Interaction;
using TpsDungeon.Items;
using UnityEngine;

namespace TpsDungeon.Party
{
    /// <summary>
    /// 倉庫の部屋の武器掛けに吊るした、預けた物 1 つ。照準を合わせると情報欄に出て、インタラクトで取り出す（手持ち、埋まっていればバッグへ）。
    /// 取り出したら倉庫（<see cref="BankStore"/>）の枠を空けて書く。見た目は倉庫の中身が変わったのを受けて <see cref="BankStorageDisplay"/> が消す。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class StoredItemOffer : MonoBehaviour, IInteractable, IInteractableDetails
    {
        private int index;
        private ItemInstance item;
        private PlayerInventory lastInventory;

        public ItemInstance Item => item;

        public void Setup(int slot, ItemInstance stored)
        {
            index = slot;
            item = stored;
        }

        public string PromptLabel => lastInventory != null && !lastInventory.HasSpace ? "持ちきれない" : "取り出す";

        public bool CanInteract(GameObject interactor)
        {
            if (item == null || interactor == null) return false;
            lastInventory = interactor.GetComponent<PlayerInventory>();
            return lastInventory != null;
        }

        public void Interact(GameObject interactor)
        {
            if (!CanInteract(interactor)) return;
            if (BankStore.Items[index] != item || !lastInventory.TryAdd(item))
            {
                GameAudio.Instance?.PlayUi(UiSound.Denied);
                return;
            }

            // 同じフレームにもう一度取られないよう、判定から先に外す。
            foreach (Collider c in GetComponentsInChildren<Collider>()) c.enabled = false;
            item = null;
            BankStore.Items.RemoveAt(index);
            BankStore.Save();
            GameAudio.Instance?.PlayUi(UiSound.ToHand);
            GameSave save = GameFlow.Instance != null ? GameFlow.Instance.Save : null;
            if (save != null) save.SaveNow();
        }

        public string DetailTitle => item != null ? item.DisplayName : string.Empty;

        public string DetailBody => item != null ? "<color=#F8DC96>倉庫に預けてある</color>\n" + item.DetailTextForLeader() : string.Empty;

        public Texture2D DetailIcon => item != null ? item.Icon : null;

        public Color? DetailBackground => item != null && item.TryGetRankColor(out Color color) ? color : (Color?)null;
    }
}

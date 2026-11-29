using System;
using TpsDungeon.Interaction;
using UnityEngine;

namespace TpsDungeon.Party
{
    /// <summary>店の中で画面を開く所の種類。</summary>
    public enum ShopKind
    {
        /// <summary>武器屋の店主。持っている武器を売る画面。</summary>
        Sell = 0,

        /// <summary>倉庫の箱。持ち物を預ける・出す画面（インベントリ画面に倉庫の列を足したもの）。</summary>
        Storage = 1,

        /// <summary>金庫。ゴールドを預ける・引き出す画面。</summary>
        Vault = 3,
    }

    /// <summary>
    /// 店の中で、調べると画面を開く所（武器屋の店主・倉庫の箱・金庫）。調べると <see cref="Opened"/> を飛ばし、Menu の画面が受けて開く。
    /// 武器屋の品（<see cref="ShopWeaponOffer"/>）とガチャの宝箱（<see cref="GachaChest"/>）は画面を開かず、その場で買う・引く。
    /// 案内・見出し・本文は、文字の ID（textId）の行がインタラクトの文字の表（Settings/Tables/InteractionTexts.csv）にあればそちらを使う。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("TPS Dungeon/Shop Counter")]
    public sealed class ShopCounter : MonoBehaviour, IInteractable, IInteractableDetails
    {
        [SerializeField, Tooltip("どの画面を開くか。")]
        private ShopKind kind;

        [SerializeField, Tooltip("インタラクトの文字の表（InteractionTexts.csv）の ID。行があれば案内・見出し・本文はそちらを使う。")]
        private string textId;

        [SerializeField, Tooltip("プロンプトに出す動詞。")]
        private string promptLabel = "話す";

        [SerializeField, Tooltip("情報欄の見出し。")]
        private string title;

        [SerializeField, TextArea, Tooltip("情報欄の本文。")]
        private string description;

        /// <summary>調べられた。店の画面が受けて開く。</summary>
        public static event Action<ShopCounter> Opened;

        public ShopKind Kind
        {
            get => kind;
            set => kind = value;
        }

        public string TextId
        {
            get => textId;
            set => textId = value;
        }

        public string PromptLabel => InteractionTexts.TryGet(textId, out var entry) ? entry.prompt : promptLabel;

        public bool CanInteract(GameObject interactor) => true;

        public void Interact(GameObject interactor)
        {
            if (Opened != null) Opened.Invoke(this);
            else Debug.LogWarning("店の画面が無いので開けない（Party.prefab に店の画面を置く）", this);
        }

        public string DetailTitle => InteractionTexts.TryGet(textId, out var entry) ? entry.title : title;

        public string DetailBody => InteractionTexts.TryGet(textId, out var entry) ? entry.description : description;

        public Texture2D DetailIcon => null;

        public Color? DetailBackground => null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Opened = null;
    }
}

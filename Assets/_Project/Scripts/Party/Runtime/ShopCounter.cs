using System;
using TpsDungeon.Interaction;
using TpsDungeon.Progression;
using UnityEngine;

namespace TpsDungeon.Party
{
    /// <summary>店のカウンターの種類。</summary>
    public enum ShopKind
    {
        WeaponShop = 0,
        Bank = 1,
        Gacha = 2,
    }

    /// <summary>
    /// 店の中のカウンター（武器屋の売り台・倉庫の窓口・ガチャの台）。調べると <see cref="Opened"/> を飛ばし、Menu の店の画面が受けて開く。
    /// ガチャの台は台番号（tier）を持ち、魂の強化でその台を解放するまでは閉じた案内だけ出す。
    /// 案内・見出し・本文は、文字の ID（textId）の行がインタラクトの文字の表（Settings/Tables/InteractionTexts.csv）にあればそちらを使う。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("TPS Dungeon/Shop Counter")]
    public sealed class ShopCounter : MonoBehaviour, IInteractable, IInteractableDetails
    {
        [SerializeField, Tooltip("どの店のカウンターか。")]
        private ShopKind kind;

        [SerializeField, Min(1), Tooltip("ガチャの台番号（魂の強化「ガチャ」の値。1=E〜B、2=D〜A、3=B〜S）。ガチャ以外は使わない。")]
        private int tier = 1;

        [SerializeField, Tooltip("インタラクトの文字の表（InteractionTexts.csv）の ID。行があれば案内・見出し・本文はそちらを使う。")]
        private string textId;

        [SerializeField, Tooltip("プロンプトに出す動詞。")]
        private string promptLabel = "話す";

        [SerializeField, Tooltip("まだ開いていない（ガチャの台を解放していない）ときの案内。")]
        private string closedLabel = "まだ並んでいない";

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

        public int Tier
        {
            get => tier;
            set => tier = Mathf.Max(1, value);
        }

        public string TextId
        {
            get => textId;
            set => textId = value;
        }

        /// <summary>使えるか。ガチャの台はその台を解放してから。</summary>
        public bool IsOpen => kind != ShopKind.Gacha || MetaUpgrades.GachaTiers.Contains(tier);

        public string PromptLabel
        {
            get
            {
                bool hasRow = InteractionTexts.TryGet(textId, out var entry);
                if (!IsOpen) return hasRow && !string.IsNullOrEmpty(entry.closedPrompt) ? entry.closedPrompt : closedLabel;
                return hasRow ? entry.prompt : promptLabel;
            }
        }

        public bool CanInteract(GameObject interactor) => true;

        public void Interact(GameObject interactor)
        {
            if (!IsOpen) return;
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

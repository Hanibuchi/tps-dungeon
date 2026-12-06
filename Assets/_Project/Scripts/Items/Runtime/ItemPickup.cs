using TpsDungeon.Audio.Runtime;
using TpsDungeon.Interaction;
using TpsDungeon.Progression;
using UnityEngine;

namespace TpsDungeon.Items
{
    /// <summary>
    /// 床に落ちている、インタラクトで拾えるアイテム。照準を合わせると「[E] 拾う」と、右側にアイテムの情報が出る。
    /// コライダを持つ GameObject（か、その親）に付ける。拾われたら自分ごと消える。
    /// シーンに置いたものは定義だけを持ち、初めて見られたときに個体を作る（武器ならこのときエンチャントが決まる）。
    /// 捨てたものは個体ごと渡されるので、エンチャントは捨てる前のまま。
    /// 武器は床にあるあいだランクの色の光をまとう（<see cref="WeaponAura"/>。ユニークは派手に、ほかは控えめに。手に持つとユニーク以外は光らない）。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("TPS Dungeon/Item Pickup")]
    public sealed class ItemPickup : MonoBehaviour, IInteractable, IInteractableDetails
    {
        [SerializeField, Tooltip("拾うと手に入るアイテム。")]
        private ItemDefinition definition;

        [SerializeField] private string pickupLabel = "拾う";
        [SerializeField] private string fullLabel = "持ちきれない";

        private static readonly System.Random Rng = new System.Random();

        private ItemInstance instance;

        // 案内の文言は満杯かどうかで変わるが、PromptLabel は相手を受け取らないので、直前に CanInteract で見た相手を覚えておく。
        private PlayerInventory lastInventory;

        public ItemDefinition Definition
        {
            get => instance != null ? instance.Definition : definition;
            set
            {
                definition = value;
                instance = null;
            }
        }

        /// <summary>拾うと手に入る個体。まだ無ければ定義から作る。</summary>
        public ItemInstance Instance
        {
            get
            {
                if (instance == null && definition != null) instance = ItemInstance.Create(definition, Rng);
                return instance;
            }
            set
            {
                instance = value;
                definition = value != null ? value.Definition : null;
            }
        }

        /// <summary>
        /// 床に落ちた音を鳴らす（ランク表で音を決めたランクの武器だけ。今はユニーク）。
        /// 床に出した側が呼ぶ。シーンに最初から置いてある物は鳴らさない。
        /// </summary>
        public void PlayDropSound()
        {
            WeaponDefinition weapon = Definition as WeaponDefinition;
            WeaponRankTable table = WeaponRankTable.Default;
            if (weapon == null || table == null || !table.TryGet(weapon.Rank, out WeaponRankTable.Entry style)) return;
            if (style.dropSound != null) GameAudio.Instance?.PlaySeAt(style.dropSound, transform.position, style.dropSoundVolume);
        }

        private void Start()
        {
            // 捨てたときは Instantiate の後に個体を渡すので、Awake ではまだ定義が入っていない。
            if (Definition is WeaponDefinition weapon) WeaponAura.Attach(gameObject, weapon.Rank, held: false);
        }

        public string PromptLabel => lastInventory != null && !lastInventory.HasSpace ? fullLabel : pickupLabel;

        public string DetailTitle => Instance != null ? Instance.DisplayName : string.Empty;
        public string DetailBody => Instance != null ? Instance.DetailTextForLeader() : string.Empty;
        public Texture2D DetailIcon => Instance != null ? Instance.Icon : null;
        public Color? DetailBackground => Instance != null && Instance.TryGetRankColor(out Color color) ? color : (Color?)null;

        /// <summary>
        /// 持ちきれないときも触れる扱いにして案内を出したままにする。偽にすると案内ごと消え、なぜ拾えないのか分からないため。
        /// </summary>
        public bool CanInteract(GameObject interactor)
        {
            if (Definition == null || interactor == null) return false;

            lastInventory = interactor.GetComponent<PlayerInventory>();
            return lastInventory != null;
        }

        /// <summary>初めて拾った武器の種類・ユニーク・エンチャント付きを覚える（移動の暗転のヒントを選ぶのに使う）。</summary>
        private static void TouchFirst(ItemInstance item)
        {
            WeaponDefinition weapon = item?.Weapon;
            if (weapon == null) return;
            if (weapon.WeaponType != null) FirstTouches.Touch(FirstTouches.Weapon(weapon.WeaponType.Id));
            if (weapon.Rank == WeaponRank.Unique) FirstTouches.Touch(FirstTouches.Unique);
            else if (item.Enchantments.Count > 0) FirstTouches.Touch(FirstTouches.Enchanted);
        }

        public void Interact(GameObject interactor)
        {
            if (!CanInteract(interactor)) return;
            if (!lastInventory.TryAdd(Instance)) return;
            TouchFirst(Instance);

            // 同じフレームにもう一度拾われないよう、判定から先に外す。
            foreach (var c in GetComponentsInChildren<Collider>()) c.enabled = false;
            Destroy(gameObject);
        }
    }
}

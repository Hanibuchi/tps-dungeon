using TpsDungeon.Items;
using UnityEngine;

namespace TpsDungeon.Party
{
    /// <summary>
    /// 地上で拾わせる物の置き場所（チュートリアルの道の剣・ガチャ屋の前のベンチの弓）。
    /// シーンを読み込むたびにここへ 1 つ落とすが、この生で一度拾ったら（<see cref="PickedItemSpots"/>）もう出さない。死ぬと（転生で）また出る。
    /// シーンに拾える物をそのまま置くと、地上を読み込むたびに増えて稼げてしまうので、置き場所だけを持つ。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("TPS Dungeon/Tutorial Item Spot")]
    public sealed class TutorialItemSpot : MonoBehaviour
    {
        [SerializeField, Tooltip("落とす物。")]
        private ItemDefinition item;

        [SerializeField, Tooltip("拾ったかを覚えておく名前。地上の置き場所どうしで重ねない。空なら GameObject の名前。")]
        private string id;

        [SerializeField, Tooltip("この置き場所の向きのまま落とす（ベンチの上など）。外すと向きはばらばら。")]
        private bool keepRotation;

        private bool dropped;
        private ItemPickup pickup;

        public ItemDefinition Item
        {
            get => item;
            set => item = value;
        }

        public string Id
        {
            get => string.IsNullOrEmpty(id) ? gameObject.name : id;
            set => id = value;
        }

        public bool KeepRotation
        {
            get => keepRotation;
            set => keepRotation = value;
        }

        private void Update()
        {
            if (dropped)
            {
                // 落とした物が消えた（拾われた）ら、この生ではもう出さない。シーンを離れるときはこちらも一緒に消えるので、ここへは来ない。
                if (pickup == null)
                {
                    PickedItemSpots.Add(Id);
                    enabled = false;
                }
                return;
            }

            if (item == null || !SaveRestored || PickedItemSpots.Contains(Id)) return;

            dropped = true;
            ItemInstance instance = ItemInstance.Create(item, new System.Random());
            Vector3 at = transform.position + Vector3.up * 0.5f;
            pickup = keepRotation
                ? ItemDropper.Drop(instance, at, Quaternion.Euler(0f, transform.eulerAngles.y, 0f))
                : ItemDropper.Drop(instance, at);
            if (pickup == null) enabled = false;
        }

        // 起動したときは、セーブから拾った置き場所を戻し終えるまで待つ（GameSave.Ready）。
        private static bool SaveRestored
        {
            get
            {
                GameFlow flow = GameFlow.Instance;
                return flow == null || flow.Save == null || flow.Save.Ready;
            }
        }

        private void OnDrawGizmos()
        {
            Gizmos.color = new Color(0.4f, 0.8f, 1f, 0.9f);
            Gizmos.DrawWireSphere(transform.position + Vector3.up * 0.3f, 0.3f);
        }
    }
}

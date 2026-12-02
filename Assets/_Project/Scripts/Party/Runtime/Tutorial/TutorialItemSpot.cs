using TpsDungeon.Items;
using UnityEngine;

namespace TpsDungeon.Party
{
    /// <summary>
    /// チュートリアルの道で拾わせる物の置き場所。新しく始めた回（<see cref="TutorialRun.Active"/>）だけ、ここに 1 つ落とす。
    /// シーンに拾える物をそのまま置くと、地上を読み込むたびに増えて稼げてしまうので、置き場所だけを持つ。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("TPS Dungeon/Tutorial Item Spot")]
    public sealed class TutorialItemSpot : MonoBehaviour
    {
        [SerializeField, Tooltip("落とす物。")]
        private ItemDefinition item;

        private bool dropped;

        public ItemDefinition Item
        {
            get => item;
            set => item = value;
        }

        private void Update()
        {
            if (dropped || !TutorialRun.Active || item == null) return;

            dropped = true;
            ItemDropper.Drop(ItemInstance.Create(item, new System.Random()), transform.position + Vector3.up * 0.5f);
        }

        private void OnDrawGizmos()
        {
            Gizmos.color = new Color(0.4f, 0.8f, 1f, 0.9f);
            Gizmos.DrawWireSphere(transform.position + Vector3.up * 0.3f, 0.3f);
        }
    }
}

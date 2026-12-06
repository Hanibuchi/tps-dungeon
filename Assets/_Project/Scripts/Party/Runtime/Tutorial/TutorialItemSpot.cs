using TpsDungeon.Items;
using UnityEngine;

namespace TpsDungeon.Party
{
    /// <summary>
    /// チュートリアルの道で拾わせる物の置き場所。新しく始めた回（<see cref="TutorialRun.Active"/>）だけ、ここに 1 つ落とす。
    /// シーンに拾える物をそのまま置くと、地上を読み込むたびに増えて稼げてしまうので、置き場所だけを持つ。
    /// <see cref="OnlyInTutorial"/> を外すと、シーンを読み込むたびに（続きから始めても・地上へ帰ってきても）落とす（ガチャ屋の前のベンチの弓）。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("TPS Dungeon/Tutorial Item Spot")]
    public sealed class TutorialItemSpot : MonoBehaviour
    {
        [SerializeField, Tooltip("落とす物。")]
        private ItemDefinition item;

        [SerializeField, Tooltip("新しく始めた回だけ落とす。外すとシーンを読み込むたびに落とす（地上に来るたびに 1 つ増える）。")]
        private bool onlyInTutorial = true;

        [SerializeField, Tooltip("この置き場所の向きのまま落とす（ベンチの上など）。外すと向きはばらばら。")]
        private bool keepRotation;

        private bool dropped;

        public ItemDefinition Item
        {
            get => item;
            set => item = value;
        }

        public bool OnlyInTutorial
        {
            get => onlyInTutorial;
            set => onlyInTutorial = value;
        }

        public bool KeepRotation
        {
            get => keepRotation;
            set => keepRotation = value;
        }

        private void Update()
        {
            if (dropped || item == null || (onlyInTutorial && !TutorialRun.Active)) return;

            dropped = true;
            ItemInstance instance = ItemInstance.Create(item, new System.Random());
            Vector3 at = transform.position + Vector3.up * 0.5f;
            if (keepRotation) ItemDropper.Drop(instance, at, Quaternion.Euler(0f, transform.eulerAngles.y, 0f));
            else ItemDropper.Drop(instance, at);
        }

        private void OnDrawGizmos()
        {
            Gizmos.color = new Color(0.4f, 0.8f, 1f, 0.9f);
            Gizmos.DrawWireSphere(transform.position + Vector3.up * 0.3f, 0.3f);
        }
    }
}

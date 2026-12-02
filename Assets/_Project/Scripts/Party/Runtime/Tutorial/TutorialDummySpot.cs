using TpsDungeon.Enemies;
using UnityEngine;

namespace TpsDungeon.Party
{
    /// <summary>
    /// チュートリアルの攻撃の練習に置くかかしの場所。Play を始めたらここに倒れないかかし（<see cref="TrainingDummy"/>）を作る。
    /// かかしはプリミティブから組むので、シーンには置き場所だけを持つ。足元がこの物の位置、正面（+Z）がこの物の向き。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("TPS Dungeon/Tutorial Dummy Spot")]
    public sealed class TutorialDummySpot : MonoBehaviour
    {
        [SerializeField, Tooltip("頭の上に DPS を出すか。確認用の OnGUI の箱なので既定では出さない。")]
        private bool showDps;

        private void Start()
        {
            TrainingDummy dummy = TrainingDummy.Spawn(transform.position, transform.rotation, transform);
            dummy.ShowLabel = showDps;
        }

        private void OnDrawGizmos()
        {
            Gizmos.color = new Color(0.78f, 0.64f, 0.36f, 0.9f);
            Gizmos.DrawWireCube(transform.position + Vector3.up * 0.9f, new Vector3(0.7f, 1.8f, 0.7f));
        }
    }
}

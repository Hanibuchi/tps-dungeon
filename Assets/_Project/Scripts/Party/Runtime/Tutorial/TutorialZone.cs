using UnityEngine;

namespace TpsDungeon.Party
{
    /// <summary>
    /// チュートリアルの道の 1 区間。パーティーの先頭が区間（この物の位置を中心にした、ローカルの向きの箱。高さは見ない）に入ったら案内を出し、出たら消す。
    /// 当たり判定のトリガーは使わず、<see cref="AfterlifeGuide"/> と同じく毎フレーム先頭の位置を見る。
    /// 文言は InteractionTexts.csv の textId の行（<see cref="TutorialHint"/>）。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("TPS Dungeon/Tutorial Zone")]
    public sealed class TutorialZone : MonoBehaviour
    {
        [SerializeField, Tooltip("InteractionTexts.csv の id。title が見出し、description が本文になる。")]
        private string textId;

        [SerializeField, Tooltip("区間の広さ（ローカルの x・z、m）。中心はこの物の位置。")]
        private Vector2 size = new Vector2(12f, 12f);

        private bool inside;

        public string TextId
        {
            get => textId;
            set => textId = value;
        }

        public Vector2 Size
        {
            get => size;
            set => size = value;
        }

        private void OnDisable()
        {
            if (!inside) return;
            inside = false;
            TutorialHint.Hide(this);
        }

        private void Update()
        {
            PartyMember leader = Party.Current != null ? Party.Current.Leader : null;
            bool now = leader != null && Contains(leader.transform.position);
            if (now == inside) return;

            inside = now;
            if (now) TutorialHint.Show(this, textId);
            else TutorialHint.Hide(this);
        }

        public bool Contains(Vector3 world)
        {
            Vector3 local = transform.InverseTransformPoint(world);
            Vector3 scale = transform.lossyScale;
            return Mathf.Abs(local.x * scale.x) <= size.x * 0.5f && Mathf.Abs(local.z * scale.z) <= size.y * 0.5f;
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(1f, 0.85f, 0.3f, 0.8f);
            Gizmos.matrix = Matrix4x4.TRS(transform.position, transform.rotation, Vector3.one);
            Gizmos.DrawWireCube(Vector3.up * 1f, new Vector3(size.x, 2f, size.y));
        }
    }
}

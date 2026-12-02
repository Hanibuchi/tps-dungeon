using UnityEngine;

namespace TpsDungeon.Party
{
    /// <summary>
    /// チュートリアルの道で戦わせる敵の置き場所。新しく始めた回（<see cref="TutorialRun.Active"/>）だけ、
    /// パーティーの先頭が近づいたら（<see cref="spawnRadius"/>）ここに 1 体出す。倒したらもう出さない。
    /// 先に出しておくと、武器を拾う前に見つかって寄ってくるので、近づいてから出す。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("TPS Dungeon/Tutorial Enemy Spot")]
    public sealed class TutorialEnemySpot : MonoBehaviour
    {
        [SerializeField, Tooltip("出す敵のプレハブ。")]
        private GameObject enemy;

        [SerializeField, Min(0f), Tooltip("先頭がここからこの距離（水平、m）まで近づいたら出す。")]
        private float spawnRadius = 16f;

        private bool spawned;

        public GameObject Enemy
        {
            get => enemy;
            set => enemy = value;
        }

        private void Update()
        {
            if (spawned || !TutorialRun.Active || enemy == null) return;

            PartyMember leader = Party.Current != null ? Party.Current.Leader : null;
            if (leader == null) return;

            Vector3 offset = leader.transform.position - transform.position;
            offset.y = 0f;
            if (offset.sqrMagnitude > spawnRadius * spawnRadius) return;

            spawned = true;
            GameObject spawnedEnemy = Instantiate(enemy, transform.position, transform.rotation);
            spawnedEnemy.name = $"{enemy.name}_Tutorial";
        }

        private void OnDrawGizmos()
        {
            Gizmos.color = new Color(1f, 0.35f, 0.3f, 0.9f);
            Gizmos.DrawWireCube(transform.position + Vector3.up * 0.5f, Vector3.one);
        }
    }
}

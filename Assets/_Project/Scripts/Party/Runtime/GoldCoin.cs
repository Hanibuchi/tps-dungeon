using TpsDungeon.Audio.Data;
using TpsDungeon.Audio.Runtime;
using TpsDungeon.Player;
using TpsDungeon.Progression;
using UnityEngine;
using UnityEngine.AI;

namespace TpsDungeon.Party
{
    /// <summary>
    /// 床に落ちたゴールド 1 枚。倒れた敵から跳ねて床へ落ち、くるくる回って待つ。
    /// 操作キャラ（パーティの先頭）が近づくと吸い寄せられ、触れたらパーティの手持ちに入る。
    /// 敵の多い階でも探さずに済むように、コインのほうから先頭との距離を見る。
    /// 見た目は Resources の <see cref="ResourcePath"/> のプレハブ（無ければ黄色い円盤をその場で作る）。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("TPS Dungeon/Gold Coin")]
    public sealed class GoldCoin : MonoBehaviour
    {
        /// <summary>Resources から読むときのパス（拡張子なし）。</summary>
        public const string ResourcePath = "Items/GoldCoin";

        [SerializeField, Min(0), Tooltip("拾ったときに入るゴールド。")]
        private int amount = 1;

        [SerializeField, Min(0f), Tooltip("先頭がこの距離（m）まで来ると吸い寄せられる。")]
        private float magnetRadius = 4.5f;

        [SerializeField, Min(0f), Tooltip("落ちてから吸い寄せられるようになるまでの時間（秒）。")]
        private float settleSeconds = 0.6f;

        [SerializeField, Min(0.1f), Tooltip("吸い寄せられる速さ（m/秒）。近づくほど速くなる。")]
        private float magnetSpeed = 9f;

        [SerializeField, Tooltip("床の上で回る速さ（度/秒）。")]
        private float spinSpeed = 180f;

        [SerializeField, Min(0f), Tooltip("床から浮かせる高さ（m）。")]
        private float hover = 0.25f;

        private static GoldCoin prefab;
        private static bool prefabLoaded;
        private static float lastSoundTime = -1f;

        private Vector3 from;
        private Vector3 landing;
        private float hopSeconds;
        private float age;
        private bool magnet;
        private bool collected;

        public int Amount
        {
            get => amount;
            set => amount = Mathf.Max(0, value);
        }

        /// <summary>total を何枚かのコインに分けて、center のまわりへ散らす。</summary>
        public static void Scatter(int total, Vector3 center)
        {
            int[] parts = EnemyGoldDrop.Split(total, EnemyGoldDrop.CoinCount(total));
            float angle0 = Random.Range(0f, 360f);
            for (int i = 0; i < parts.Length; i++)
            {
                float angle = (angle0 + i * 360f / parts.Length + Random.Range(-20f, 20f)) * Mathf.Deg2Rad;
                float radius = parts.Length == 1 ? Random.Range(0f, 0.4f) : Random.Range(0.6f, 1.4f);
                Vector3 offset = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * radius;
                Spawn(parts[i], center, center + offset);
            }
        }

        private static void Spawn(int value, Vector3 start, Vector3 target)
        {
            if (!prefabLoaded)
            {
                prefab = Resources.Load<GoldCoin>(ResourcePath);
                prefabLoaded = true;
            }

            GoldCoin coin = prefab != null ? Instantiate(prefab, start, Quaternion.identity) : MakeFallback(start);
            coin.name = "GoldCoin";
            coin.amount = value;
            coin.from = start;
            coin.landing = FindFloor(target, start) + Vector3.up * coin.hover;
            coin.hopSeconds = Random.Range(0.4f, 0.55f);
        }

        private static GoldCoin MakeFallback(Vector3 at)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Destroy(go.GetComponent<Collider>());
            go.transform.position = at;
            go.transform.localScale = new Vector3(0.28f, 0.02f, 0.28f);
            go.GetComponent<Renderer>().material.color = new Color(1f, 0.8f, 0.2f);
            return go.AddComponent<GoldCoin>();
        }

        /// <summary>target の真下の床（NavMesh の上）。見つからなければ fallback の真下の床。</summary>
        private static Vector3 FindFloor(Vector3 target, Vector3 fallback)
        {
            Vector3 probe = new Vector3(target.x, fallback.y + 0.5f, target.z);
            Vector3 point = Physics.Raycast(probe, Vector3.down, out RaycastHit hit, 6f, FloorMask, QueryTriggerInteraction.Ignore)
                ? hit.point
                : new Vector3(target.x, fallback.y - 0.6f, target.z);
            if (NavMesh.SamplePosition(point, out NavMeshHit onMesh, 1.5f, NavMesh.AllAreas)) return onMesh.position;
            return point;
        }

        /// <summary>床を探すレイが当たる層。体・壊せる物・落とし物・敵は素通しする。</summary>
        private static int FloorMask
        {
            get
            {
                int mask = Physics.DefaultRaycastLayers;
                foreach (string layer in new[] { "Ally", "Breakable", "Debris", "Enemy" })
                {
                    int index = LayerMask.NameToLayer(layer);
                    if (index >= 0) mask &= ~(1 << index);
                }
                return mask;
            }
        }

        private void Update()
        {
            if (collected) return;
            age += Time.deltaTime;

            Transform leader = PartyRoster.Leader != null ? PartyRoster.Leader.transform : null;
            if (!magnet && leader != null && age >= hopSeconds + settleSeconds &&
                (leader.position - transform.position).sqrMagnitude <= magnetRadius * magnetRadius)
            {
                magnet = true;
            }

            transform.Rotate(Vector3.up, spinSpeed * Time.deltaTime, Space.World);

            if (magnet && leader != null)
            {
                Vector3 to = leader.position + Vector3.up * 0.9f;
                Vector3 delta = to - transform.position;
                float distance = delta.magnitude;
                if (distance < 0.5f)
                {
                    Collect();
                    return;
                }

                float speed = magnetSpeed * (1f + 2f / Mathf.Max(0.5f, distance));
                transform.position += delta / distance * Mathf.Min(distance, speed * Time.deltaTime);
                return;
            }

            if (age < hopSeconds)
            {
                // 敵の居た所から、弧を描いて床へ跳ねる。
                float t = age / hopSeconds;
                Vector3 p = Vector3.Lerp(from, landing, t);
                p.y += Mathf.Sin(t * Mathf.PI) * 0.8f;
                transform.position = p;
                return;
            }

            // 床の上で、ゆっくり上下する。
            transform.position = landing + Vector3.up * (Mathf.Sin((age - hopSeconds) * 3f) * 0.05f);
        }

        private void Collect()
        {
            collected = true;
            Party party = Party.Current;
            if (party != null) party.AddGold(amount);
            FirstTouches.Touch(FirstTouches.Gold);

            // 何枚も続けて拾うと音が重なるので、間を空ける。
            if (Time.unscaledTime - lastSoundTime > 0.07f)
            {
                lastSoundTime = Time.unscaledTime;
                GameAudio.Instance?.PlayUi(UiSound.Coin);
            }

            Destroy(gameObject);
        }
    }
}

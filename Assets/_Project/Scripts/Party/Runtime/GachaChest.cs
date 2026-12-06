using System.Collections;
using TpsDungeon.Audio.Data;
using TpsDungeon.Audio.Runtime;
using TpsDungeon.Interaction;
using TpsDungeon.Items;
using TpsDungeon.Progression;
using UnityEngine;

namespace TpsDungeon.Party
{
    /// <summary>
    /// ガチャ屋の宝箱の台 1 つ。照準を合わせると右の情報欄に台の名前・1 回の値段・ランクごとの出やすさが出る。
    /// インタラクトでゴールドを払って引くと、ふたが開いて中から武器がせり上がる。武器にインタラクトすると拾え（手持ち、埋まっていればバッグへ）、
    /// 拾われるとふたが閉まってまた引ける。持ちきれないときは払う前に断る。
    /// 引いたまままだ拾っていない武器は <see cref="GachaPending"/> に持つので、店を出て戻っても宝箱は開いたまま同じ武器が入っている。
    /// 台は魂の強化「ガチャ」でその番号（tier）を解放するまで出てこない（台ごと隠す）。値段と重みは店の表（GachaMachines.csv）の台 tier の行。
    /// ダンジョンの台（dungeon）も地上と同じく tier を開放するまで引けない。階は出ると作り直しなので、引いたままの武器は保存しない
    /// （<see cref="GachaPending"/> は地上の台のもので、同じ tier を触らない）。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("TPS Dungeon/Gacha Chest")]
    public sealed class GachaChest : MonoBehaviour, IInteractable, IInteractableDetails
    {
        private enum State
        {
            Closed,
            Opening,
            Open,
            Closing,
        }

        [SerializeField, Min(1), Tooltip("台の番号（魂の強化「ガチャ」の値。1=E〜B、2=D〜A、3=B〜S）。")]
        private int tier = 1;

        [SerializeField, Tooltip("ダンジョンの台。引いたままの武器は保存しない（拾わずに階を出ると失う）。")]
        private bool dungeon;

        [SerializeField, Tooltip("ふた。原点が蝶番で、openAxis まわりに開く。")]
        private Transform lid;

        [SerializeField, Tooltip("ふたを開く軸（ふたのローカル）。")]
        private Vector3 openAxis = Vector3.forward;

        [SerializeField, Tooltip("開いたときの角度（度）。")]
        private float openAngle = -110f;

        [SerializeField, Min(0.05f), Tooltip("ふたが開くのにかける時間（秒）。")]
        private float openSeconds = 0.6f;

        [SerializeField, Min(0.05f), Tooltip("ふたが閉まるのにかける時間（秒）。")]
        private float closeSeconds = 0.35f;

        [SerializeField, Tooltip("出た武器が浮かぶ所。")]
        private Transform prizeAnchor;

        [SerializeField, Min(0f), Tooltip("出た武器がせり上がる高さ（m）。箱の中から anchor まで。")]
        private float riseHeight = 0.45f;

        [SerializeField, Tooltip("出た武器が回る速さ（度/秒）。")]
        private float spinSpeed = 45f;

        private State state;
        private Quaternion lidClosed;
        private ItemPickup prize;
        private PlayerInventory lastInventory;

        public int Tier
        {
            get => tier;
            set => tier = Mathf.Max(1, value);
        }

        public bool Dungeon
        {
            get => dungeon;
            set => dungeon = value;
        }

        public Transform Lid
        {
            get => lid;
            set => lid = value;
        }

        public Transform PrizeAnchor
        {
            get => prizeAnchor;
            set => prizeAnchor = value;
        }

        /// <summary>この台を解放してあるか。</summary>
        public bool IsUnlocked => MetaUpgrades.GachaTiers.Contains(tier);

        /// <summary>隠すときの単位。生成器は台ごとに Machine_{tier} の下へ宝箱・ろうそく・明かりを置く。無ければ宝箱だけ。</summary>
        private Transform Stand =>
            transform.parent != null && transform.parent.name.StartsWith("Machine_") ? transform.parent : transform;

        private ShopTable.Machine Machine => ShopTable.Default != null ? ShopTable.Default.MachineOf(tier) : null;

        private static long Gold => Party.Current != null ? Party.Current.Gold : 0;

        private void Awake()
        {
            if (lid != null) lidClosed = lid.localRotation;
        }

        private void Start()
        {
            // まだ解放していない台は並べない（台ごと、ろうそくや明かりも含めて隠す）。
            // 解放は死後の世界でしか起きないので、部屋に入ったときに 1 回見れば足りる。
            if (!IsUnlocked)
            {
                Stand.gameObject.SetActive(false);
                return;
            }

            if (dungeon) return;

            // 前に引いたまま拾わずに出ていった武器があれば、開いたまま置いておく。
            if (GachaPending.TryGet(tier, out ItemInstance pending))
            {
                SetLid(1f);
                SpawnPrize(pending, rise: false);
                state = State.Open;
            }
        }

        private void Update()
        {
            if (state != State.Open) return;

            if (prize == null)
            {
                // 拾われた。ふたを閉めて、また引けるようにする。
                if (!dungeon) GachaPending.Clear(tier);
                SaveRun();
                StartCoroutine(Close());
                return;
            }

            prize.transform.Rotate(Vector3.up, spinSpeed * Time.deltaTime, Space.World);
        }

        // ---- インタラクト ----------------------------------------------------

        public string PromptLabel
        {
            get
            {
                if (state == State.Open && prize != null) return prize.PromptLabel;
                if (!IsUnlocked) return "まだ並んでいない";
                ShopTable.Machine machine = Machine;
                if (machine == null) return string.Empty;
                if (Gold < machine.price) return $"ゴールドが足りない（{machine.price:N0} G）";
                if (lastInventory != null && !lastInventory.HasSpace) return "持ちきれない";
                return $"引く（{machine.price:N0} G）";
            }
        }

        public bool CanInteract(GameObject interactor)
        {
            if (interactor == null) return false;
            lastInventory = interactor.GetComponent<PlayerInventory>();
            if (state == State.Open && prize != null) return prize.CanInteract(interactor);
            // 開け閉めの途中は触れない。
            return state == State.Closed && lastInventory != null && Machine != null;
        }

        public void Interact(GameObject interactor)
        {
            if (!CanInteract(interactor)) return;

            if (state == State.Open)
            {
                prize.Interact(interactor);
                return;
            }

            ShopTable.Machine machine = Machine;
            if (!IsUnlocked || Party.Current == null || Gold < machine.price || !lastInventory.HasSpace)
            {
                GameAudio.Instance?.PlayUi(UiSound.Denied);
                return;
            }

            ItemInstance item = ShopRules.RollWeapon(machine.weights, EnemyDropTable.Default, new System.Random());
            if (item == null)
            {
                Debug.LogWarning($"ガチャの台 {tier} から出る武器が無い（重みと武器の表を見る）", this);
                GameAudio.Instance?.PlayUi(UiSound.Denied);
                return;
            }

            Party.Current.TrySpendGold(machine.price);
            if (!dungeon) GachaPending.Set(tier, item);
            SaveRun();
            GameAudio.Instance?.PlayUi(UiSound.Coin);
            StartCoroutine(Open(item));
        }

        public string DetailTitle
        {
            get
            {
                if (state == State.Open && prize != null) return prize.DetailTitle;
                ShopTable.Machine machine = Machine;
                return machine != null ? machine.name : string.Empty;
            }
        }

        public string DetailBody
        {
            get
            {
                if (state == State.Open && prize != null) return prize.DetailBody;
                string body = ShopRules.MachineDetail(Machine);
                if (!IsUnlocked) return body + "\n\n魂の燭台で解放すると引ける。";
                return dungeon ? body + "\n\n引いた武器を拾わずに階を出ると失う。" : body;
            }
        }

        public Texture2D DetailIcon => state == State.Open && prize != null ? prize.DetailIcon : null;

        public Color? DetailBackground => state == State.Open && prize != null ? prize.DetailBackground : null;

        // ---- 開け閉め --------------------------------------------------------

        private IEnumerator Open(ItemInstance item)
        {
            state = State.Opening;
            for (float t = 0f; t < openSeconds; t += Time.deltaTime)
            {
                SetLid(EaseOutBack(t / openSeconds));
                yield return null;
            }
            SetLid(1f);

            SpawnPrize(item, rise: true);
            GameAudio.Instance?.PlayUi(UiSound.Reveal);
            state = State.Open;
        }

        private IEnumerator Close()
        {
            state = State.Closing;
            for (float t = 0f; t < closeSeconds; t += Time.deltaTime)
            {
                float k = t / closeSeconds;
                SetLid(1f - k * k);
                yield return null;
            }
            SetLid(0f);
            state = State.Closed;
        }

        private void SetLid(float amount)
        {
            if (lid == null) return;
            lid.localRotation = lidClosed * Quaternion.AngleAxis(openAngle * amount, openAxis);
        }

        private static float EaseOutBack(float x)
        {
            const float c1 = 1.2f;
            const float c3 = c1 + 1f;
            x = Mathf.Clamp01(x);
            return 1f + c3 * Mathf.Pow(x - 1f, 3f) + c1 * Mathf.Pow(x - 1f, 2f);
        }

        private void SpawnPrize(ItemInstance item, bool rise)
        {
            Transform anchor = prizeAnchor != null ? prizeAnchor : transform;
            ItemPickup prefab = item.WorldPrefab;
            if (prefab == null)
            {
                Debug.LogWarning($"{item.DisplayName} に落ちている物のプレハブが無いので、宝箱に出せない", this);
                return;
            }

            prize = Instantiate(prefab, anchor.position, anchor.rotation);
            prize.Instance = item;
            if (rise) StartCoroutine(Rise(prize.transform, anchor.position));
        }

        private IEnumerator Rise(Transform target, Vector3 to)
        {
            Vector3 from = to - Vector3.up * riseHeight;
            const float seconds = 0.45f;
            for (float t = 0f; t < seconds && target != null; t += Time.deltaTime)
            {
                float k = 1f - Mathf.Pow(1f - t / seconds, 3f);
                target.position = Vector3.LerpUnclamped(from, to, k);
                yield return null;
            }
            if (target != null) target.position = to;
        }

        private static void SaveRun()
        {
            GameSave save = GameFlow.Instance != null ? GameFlow.Instance.Save : null;
            if (save != null) save.SaveNow();
        }
    }
}

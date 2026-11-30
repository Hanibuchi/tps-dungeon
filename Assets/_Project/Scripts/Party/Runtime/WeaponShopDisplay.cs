using System.Collections.Generic;
using TpsDungeon.Items;
using TpsDungeon.Progression;
using UnityEngine;

namespace TpsDungeon.Party
{
    /// <summary>
    /// 武器屋の机の上に品を並べる。シーンが始まったときに品の並び（<see cref="WeaponShopStock"/>）が古ければ並べ直し、
    /// 並びの番号の順（ランクの低い順）に、机（tables）へ同じ数ずつ分けて置く（1 つ目の机にいちばん低いランク）。
    /// 机 1 つに置く数が perRow 以下なら 1 列、多ければ 2 列にし、2 列のときは前後で重ならないよう長い物を縮める。
    /// 並べる数は (基本 + 品揃えの強化の分) × 地上の倍率。買われた番号は空けたまま（ほかの品は動かない）。
    /// 武器の見た目は落ちている物のプレハブ（WeaponDefinition.WorldPrefab）を借り、拾う役（ItemPickup）を外して <see cref="ShopWeaponOffer"/> を付ける。
    /// ダンジョンの武器屋（dungeon）は地上の並びを使わず、その場で (基本 + 品揃えの強化の分) 本を引いた自前の並びを置く（倍率は掛けない。保存しない。階を出れば消える）。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("TPS Dungeon/Weapon Shop Display")]
    public sealed class WeaponShopDisplay : MonoBehaviour
    {
        [SerializeField, Tooltip("品を置く机。原点が机の天板の真ん中で、ローカル X が机の長い向き、ローカル Z が奥行き。手前の机から順に。")]
        private List<Transform> tables = new List<Transform>();

        [SerializeField, Min(0.1f), Tooltip("机の上で品を並べられる幅（m、ローカル X）。")]
        private float usableWidth = 2.3f;

        [SerializeField, Min(1), Tooltip("1 列に置く数の上限。これより多ければ 2 列にする。")]
        private int perRow = 6;

        [SerializeField, Min(0.1f), Tooltip("2 列のときの、前後の列の間（m、ローカル Z）。")]
        private float rowGap = 0.75f;

        [SerializeField, Min(0.1f), Tooltip("2 列のときの品の長さの上限（m）。長い物はこの長さまで縮める。")]
        private float twoRowLength = 0.7f;

        [SerializeField, Min(0.1f), Tooltip("1 列のときの品の長さの上限（m）。")]
        private float oneRowLength = 1.4f;

        [SerializeField, Min(1), Tooltip("並べる数の上限（机の数 × 1 机に置ける数）。")]
        private int capacity = 48;

        [SerializeField, Tooltip("ダンジョンの武器屋。地上の並びを使わず、その場で (基本 + 品揃えの強化の分) 本を引いて置く。")]
        private bool dungeon;

        private readonly System.Random random = new System.Random();

        // ダンジョンの武器屋の並び。買われた番号は null。
        private readonly List<ItemInstance> localItems = new List<ItemInstance>();

        public bool Dungeon
        {
            get => dungeon;
            set => dungeon = value;
        }

        public List<Transform> Tables => tables;

        private void Start()
        {
            IReadOnlyList<ItemInstance> items = dungeon ? StockDungeon() : StockSurface();
            if (tables.Count == 0 || items.Count == 0) return;

            // 机ごとに同じ数ずつ。端数は手前の机から 1 つずつ多くする。
            int total = Mathf.Min(items.Count, capacity);
            int baseCount = total / tables.Count;
            int extra = total % tables.Count;
            int index = 0;
            for (int t = 0; t < tables.Count && index < total; t++)
            {
                int onTable = baseCount + (t < extra ? 1 : 0);
                Layout(tables[t], index, onTable, items);
                index += onTable;
            }
        }

        /// <summary>地上の武器屋は (基本 + 品揃えの強化の分) × 地上の倍率（ShopStock.csv の surface_multiplier）。並びは保存して持ち越す。</summary>
        private IReadOnlyList<ItemInstance> StockSurface()
        {
            ShopTable table = ShopTable.Default;
            int count = table != null ? table.SurfaceStockCount(MetaUpgrades.ShopStockBonus) : 0;
            if (WeaponShopStock.EnsureStocked(Mathf.Min(count, capacity), table, EnemyDropTable.Default, random))
            {
                GameSave save = GameFlow.Instance != null ? GameFlow.Instance.Save : null;
                if (save != null) save.SaveNow();
            }
            return WeaponShopStock.Items;
        }

        /// <summary>ダンジョンの武器屋は (基本 + 品揃えの強化の分)。その場で引いてランクの低い順に並べる。</summary>
        private IReadOnlyList<ItemInstance> StockDungeon()
        {
            localItems.Clear();
            ShopTable table = ShopTable.Default;
            EnemyDropTable drops = EnemyDropTable.Default;
            if (table == null || drops == null) return localItems;

            int count = Mathf.Min(table.BaseStock + MetaUpgrades.ShopStockBonus, capacity);
            for (int i = 0; i < count; i++)
            {
                ItemInstance item = ShopRules.RollWeapon(table.StockWeights, drops, random);
                if (item != null) localItems.Add(item);
            }
            localItems.Sort((a, b) =>
            {
                int rank = ((int)a.Weapon.Rank).CompareTo((int)b.Weapon.Rank);
                return rank != 0 ? rank : string.CompareOrdinal(a.DisplayName, b.DisplayName);
            });
            return localItems;
        }

        private void TakeLocal(int index)
        {
            if (index >= 0 && index < localItems.Count) localItems[index] = null;
        }

        /// <summary>机 table の上に、並びの first 番目から count 個を並べる。</summary>
        private void Layout(Transform table, int first, int count, IReadOnlyList<ItemInstance> items)
        {
            if (table == null || count <= 0) return;
            int rows = count > perRow ? 2 : 1;
            int columns = Mathf.CeilToInt(count / (float)rows);
            float spacing = columns > 1 ? Mathf.Min(0.45f, usableWidth / (columns - 1)) : 0f;
            float maxLength = rows == 2 ? twoRowLength : oneRowLength;

            for (int k = 0; k < count; k++)
            {
                ItemInstance item = items[first + k];
                if (item == null) continue;
                int row = k / columns;
                int column = k % columns;
                int inRow = row == rows - 1 ? count - columns * (rows - 1) : columns;
                float x = (column - (inRow - 1) * 0.5f) * spacing;
                float z = rows == 2 ? (row == 0 ? -rowGap * 0.5f : rowGap * 0.5f) : 0f;
                Place(first + k, item, table, table.TransformPoint(new Vector3(x, 0f, z)), maxLength);
            }
        }

        private void Place(int index, ItemInstance item, Transform table, Vector3 position, float maxLength)
        {
            ItemPickup prefab = item.WorldPrefab;
            GameObject shown;
            if (prefab != null)
            {
                shown = Instantiate(prefab.gameObject, position, table.rotation, table);
                // 拾う役は外す（照準を合わせたときに「拾う」ではなく「買う」を出すため）。
                foreach (ItemPickup pickup in shown.GetComponentsInChildren<ItemPickup>(true)) DestroyImmediate(pickup);
                Fit(shown.transform, position, maxLength);
            }
            else
            {
                shown = new GameObject(item.DisplayName);
                shown.transform.SetParent(table, false);
                shown.transform.position = position;
                shown.AddComponent<BoxCollider>().size = new Vector3(0.3f, 0.2f, 0.6f);
            }

            shown.name = $"Offer_{index}_{item.Definition.Id}";
            shown.AddComponent<ShopWeaponOffer>().Setup(index, item, dungeon ? TakeLocal : (System.Action<int>)null);
            if (item.Weapon != null) WeaponAura.Attach(shown, item.Weapon.Rank, held: false);
        }

        /// <summary>長すぎる物は縮め、見た目の真ん中を置き場所の上に、底を天板に合わせる。</summary>
        private static void Fit(Transform target, Vector3 position, float maxLength)
        {
            Renderer[] renderers = target.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) return;
            Bounds bounds = Encapsulate(renderers);
            float length = Mathf.Max(bounds.size.x, bounds.size.z);
            if (length > maxLength)
            {
                target.localScale *= maxLength / length;
                bounds = Encapsulate(renderers);
            }
            target.position += new Vector3(position.x - bounds.center.x, position.y - bounds.min.y, position.z - bounds.center.z);
        }

        private static Bounds Encapsulate(Renderer[] renderers)
        {
            Bounds bounds = renderers[0].bounds;
            foreach (Renderer r in renderers) bounds.Encapsulate(r.bounds);
            return bounds;
        }
    }
}

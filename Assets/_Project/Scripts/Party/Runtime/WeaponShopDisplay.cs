using System.Collections.Generic;
using TpsDungeon.Items;
using TpsDungeon.Progression;
using UnityEngine;

namespace TpsDungeon.Party
{
    /// <summary>
    /// 武器屋の机の上に品を並べる。シーンが始まったときに品の並び（<see cref="WeaponShopStock"/>）が古ければ並べ直し、
    /// 並びの番号の順（ランクの低い順）に置き場所（spots）へ武器を置く。買われた番号は空けたまま（ほかの品は動かない）。
    /// 並べる数は (基本 + 品揃えの強化の分) × 地上の倍率。置き場所より品が多いときは、置き場所の数までしか並べない。
    /// 武器の見た目は落ちている物のプレハブ（WeaponDefinition.WorldPrefab）を借り、拾う役（ItemPickup）を外して <see cref="ShopWeaponOffer"/> を付ける。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("TPS Dungeon/Weapon Shop Display")]
    public sealed class WeaponShopDisplay : MonoBehaviour
    {
        [SerializeField, Tooltip("品を置く場所。並びの番号の順に使う。")]
        private List<Transform> spots = new List<Transform>();

        private readonly System.Random random = new System.Random();

        public List<Transform> Spots => spots;

        private void Start()
        {
            ShopTable table = ShopTable.Default;
            // 地上の武器屋は (基本 + 品揃えの強化の分) × 地上の倍率（ShopStock.csv の surface_multiplier）。
            int count = table != null ? table.SurfaceStockCount(MetaUpgrades.ShopStockBonus) : 0;
            if (WeaponShopStock.EnsureStocked(Mathf.Min(count, spots.Count), table, EnemyDropTable.Default, random))
            {
                GameSave save = GameFlow.Instance != null ? GameFlow.Instance.Save : null;
                if (save != null) save.SaveNow();
            }

            IReadOnlyList<ItemInstance> items = WeaponShopStock.Items;
            for (int i = 0; i < items.Count && i < spots.Count; i++)
            {
                if (items[i] != null && spots[i] != null) Place(i, items[i], spots[i]);
            }
        }

        private static void Place(int index, ItemInstance item, Transform spot)
        {
            ItemPickup prefab = item.WorldPrefab;
            GameObject shown;
            if (prefab != null)
            {
                shown = Instantiate(prefab.gameObject, spot.position, spot.rotation, spot);
                // 拾う役は外す（照準を合わせたときに「拾う」ではなく「買う」を出すため）。
                foreach (ItemPickup pickup in shown.GetComponentsInChildren<ItemPickup>(true)) DestroyImmediate(pickup);
            }
            else
            {
                shown = new GameObject(item.DisplayName);
                shown.transform.SetParent(spot, false);
                shown.AddComponent<BoxCollider>().size = new Vector3(0.3f, 0.2f, 0.8f);
            }

            shown.name = $"Offer_{index}_{item.Definition.Id}";
            shown.AddComponent<ShopWeaponOffer>().Setup(index, item);
            if (item.Weapon != null) WeaponAura.Attach(shown, item.Weapon.Rank, held: false);
        }
    }
}

using System;
using System.Collections.Generic;
using TpsDungeon.Items;
using TpsDungeon.Progression;
using UnityEngine;

namespace TpsDungeon.Party
{
    /// <summary>
    /// 倉庫（<see cref="BankStore"/>）に預けた物を、倉庫の部屋の武器掛けに吊るして見せる。倉庫の枠の番号の順に置き場所を使う。
    /// 吊るした物は照準を合わせると情報欄に出て、インタラクトで取り出せる（<see cref="StoredItemOffer"/>）。
    /// 倉庫の中身が変わったら（倉庫の画面で預けた・出した）、変わった番号だけ置き直す。
    /// 置き場所は掛け（racks）ごとに、起点からローカルの +X（reverse なら -X）へ spacing ずつ count 個。物は長い向きを上に、平らな面を起点のローカル +Z へ向けて吊るす。
    /// 見た目は落ちている物のプレハブ（WeaponDefinition.WorldPrefab）を借り、拾う役（ItemPickup）を外し、長さが maxLength を超える物は縮める。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("TPS Dungeon/Bank Storage Display")]
    public sealed class BankStorageDisplay : MonoBehaviour
    {
        [Serializable]
        public sealed class Rack
        {
            [Tooltip("最初の置き場所。ローカル +X へ並べ、ローカル +Z が部屋の側。")]
            public Transform origin;

            [Min(0)] public int count = 30;

            [Min(0.05f)] public float spacing = 0.3f;

            [Tooltip("ローカル -X へ並べる（部屋の側を向いたまま並べる向きを逆にしたいとき）。")]
            public bool reverse;
        }

        [SerializeField] private List<Rack> racks = new List<Rack>();

        [SerializeField, Min(0.1f), Tooltip("吊るす物の長さの上限（m）。長い物はこの長さまで縮める。")]
        private float maxLength = 1f;

        private readonly List<(Vector3 position, Quaternion rotation)> spots = new List<(Vector3, Quaternion)>();
        private readonly List<StoredItemOffer> shown = new List<StoredItemOffer>();
        private Inventory watched;

        public List<Rack> Racks => racks;

        private void Start()
        {
            foreach (Rack rack in racks)
            {
                if (rack?.origin == null) continue;
                // 長い向き（模型のローカル Z）を上へ、平らな面（模型のローカル Y）を部屋の側へ。
                Quaternion hang = Quaternion.LookRotation(Vector3.up, rack.origin.forward);
                Vector3 step = rack.origin.right * (rack.reverse ? -rack.spacing : rack.spacing);
                for (int k = 0; k < rack.count; k++) spots.Add((rack.origin.position + step * k, hang));
            }

            BankStore.EnsureCapacity(MetaUpgrades.BankSlots);
            watched = BankStore.Items;
            watched.Changed += OnChanged;
            Sync();
        }

        private void OnDestroy()
        {
            if (watched != null) watched.Changed -= OnChanged;
        }

        private void OnChanged(Inventory _) => Sync();

        /// <summary>倉庫の中身と吊るした物を揃える。違う番号だけ置き直す。</summary>
        private void Sync()
        {
            Inventory items = BankStore.Items;
            int count = Mathf.Min(items.Count, spots.Count);
            while (shown.Count < count) shown.Add(null);

            for (int i = 0; i < shown.Count; i++)
            {
                ItemInstance item = i < count ? items[i] : null;
                StoredItemOffer current = shown[i];
                // 取り出された見た目は Item が空になっている。倉庫の番号も空なので「同じ」と見なさず消す。
                if (current != null && current.Item != null && current.Item == item) continue;
                if (current != null) Destroy(current.gameObject);
                shown[i] = item != null ? Hang(i, item) : null;
            }

            if (items.Count > spots.Count) Debug.LogWarning($"倉庫の枠（{items.Count}）が掛けの置き場所（{spots.Count}）より多い。はみ出た分は見えない", this);
        }

        private StoredItemOffer Hang(int index, ItemInstance item)
        {
            (Vector3 position, Quaternion rotation) = spots[index];
            ItemPickup prefab = item.WorldPrefab;
            GameObject hung;
            if (prefab != null)
            {
                hung = Instantiate(prefab.gameObject, position, rotation, transform);
                // 拾う役は外す（照準を合わせたときに「取り出す」を出し、倉庫から外すため）。
                foreach (ItemPickup pickup in hung.GetComponentsInChildren<ItemPickup>(true)) DestroyImmediate(pickup);
                FitAndCenter(hung.transform, position);
            }
            else
            {
                hung = new GameObject(item.DisplayName);
                hung.transform.SetParent(transform, false);
                hung.transform.SetPositionAndRotation(position, rotation);
                hung.AddComponent<BoxCollider>().size = new Vector3(0.3f, 0.1f, 0.8f);
            }

            hung.name = $"Stored_{index}_{item.Definition.Id}";
            var offer = hung.AddComponent<StoredItemOffer>();
            offer.Setup(index, item);
            if (item.Weapon != null) WeaponAura.Attach(hung, item.Weapon.Rank, held: false);
            return offer;
        }

        /// <summary>長すぎる物は縮め、見た目の真ん中を置き場所に合わせる。</summary>
        private void FitAndCenter(Transform target, Vector3 position)
        {
            Renderer[] renderers = target.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) return;
            Bounds bounds = renderers[0].bounds;
            foreach (Renderer r in renderers) bounds.Encapsulate(r.bounds);

            float length = Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z);
            if (length > maxLength)
            {
                float scale = maxLength / length;
                target.localScale *= scale;
                bounds = renderers[0].bounds;
                foreach (Renderer r in renderers) bounds.Encapsulate(r.bounds);
            }
            target.position += position - bounds.center;
        }
    }
}

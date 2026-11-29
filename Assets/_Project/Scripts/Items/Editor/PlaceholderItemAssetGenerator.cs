using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TpsDungeon.Items.Editor
{
    /// <summary>
    /// アイテムの絵と拾える物を手続きで作る部品（武器の生成器 PlaceholderWeaponAssetGenerator が使う）。
    /// - 枠に出す絵（64px の PNG を手続きで描く）: Assets/_Project/Items/Icons/
    /// - 床に落ちている拾える物（プリミティブを組んだプレハブ）: Assets/_Project/Prefabs/Items/
    /// 仮アイテム（回復薬・古びた鍵・松明・蒼い宝石）を作り直すメニューは、手で直した定義を上書きするので外した。定義は Assets/_Project/Items/ にあるものが正。
    /// </summary>
    public static class PlaceholderItemAssetGenerator
    {
        public const string ItemsFolder = "Assets/_Project/Items";
        internal const string IconsFolder = ItemsFolder + "/Icons";
        internal const string PrefabsFolder = "Assets/_Project/Prefabs/Items";
        private const string MaterialsFolder = "Assets/_Project/Materials/Placeholder";

        // 照準で狙いやすいよう、見た目より一回り大きい判定を張る。
        private static readonly Vector3 PickupVolume = new Vector3(0.5f, 0.5f, 0.5f);

        internal sealed class Spec
        {
            public string Id;
            public string Name;
            public string Description;
            public Action<GameObject, Func<string, Color, Material>> BuildModel;
        }

        // ---- 拾える物のプレハブ ------------------------------------------

        internal static ItemPickup BuildPickupPrefab(Spec spec, ItemDefinition definition)
        {
            var root = new GameObject($"Pickup_{spec.Id}");

            var volume = root.AddComponent<BoxCollider>();
            volume.isTrigger = true;
            volume.size = PickupVolume;
            volume.center = new Vector3(0f, PickupVolume.y * 0.5f, 0f);

            var pickup = root.AddComponent<ItemPickup>();
            pickup.Definition = definition;

            var model = new GameObject("Model");
            model.transform.SetParent(root.transform, false);
            spec.BuildModel(model, Material);

            string path = $"{PrefabsFolder}/{root.name}.prefab";
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
            return prefab.GetComponent<ItemPickup>();
        }

        internal static void Part(GameObject parent, PrimitiveType type, Material material, Vector3 position, Vector3 scale)
        {
            Part(parent, type, material, position, scale, Quaternion.identity);
        }

        /// <summary>見た目だけの部品。当たり判定はルートの箱に任せるので、プリミティブのコライダは外す。</summary>
        internal static void Part(GameObject parent, PrimitiveType type, Material material, Vector3 position, Vector3 scale, Quaternion rotation)
        {
            GameObject part = GameObject.CreatePrimitive(type);
            Object.DestroyImmediate(part.GetComponent<Collider>());
            part.transform.SetParent(parent.transform, false);
            part.transform.SetLocalPositionAndRotation(position, rotation);
            part.transform.localScale = scale;
            part.GetComponent<MeshRenderer>().sharedMaterial = material;
        }

        internal static Material Material(string name, Color color)
        {
            string path = $"{MaterialsFolder}/{name}.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                var shader = Shader.Find("Universal Render Pipeline/Lit");
                material = new Material(shader != null ? shader : Shader.Find("Standard"));
                AssetDatabase.CreateAsset(material, path);
            }

            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
            if (material.HasProperty("_Color")) material.SetColor("_Color", color);
            EditorUtility.SetDirty(material);
            return material;
        }

        // ---- 絵 ----------------------------------------------------------

        /// <summary>絵を Icons/Icon_{id}.png に書き出し、UI 向けの設定で取り込んだアセットを返す。</summary>
        internal static Texture2D SaveIcon(Texture2D texture, string id)
        {
            string path = $"{IconsFolder}/Icon_{id}.png";
            File.WriteAllBytes(path, texture.EncodeToPNG());

            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = TextureImporterType.Default;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        // ---- 共通 --------------------------------------------------------

        internal static T LoadOrCreate<T>(string path) where T : ScriptableObject
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset != null) return asset;

            asset = ScriptableObject.CreateInstance<T>();
            AssetDatabase.CreateAsset(asset, path);
            return asset;
        }

        internal static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;

            var parts = path.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = $"{current}/{parts[i]}";
                if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(current, parts[i]);
                current = next;
            }
        }
    }
}

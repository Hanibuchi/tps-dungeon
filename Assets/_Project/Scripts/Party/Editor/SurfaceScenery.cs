using TpsDungeon.Enemies;
using TpsDungeon.Map.Authoring;
using TpsDungeon.Map.Runtime;
using TpsDungeon.Player;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace TpsDungeon.Party.Editor
{
    /// <summary>
    /// 地上（Surface）の景色まわりの手入れ。景色そのもの（村・森・遠くの景色）はシーンに置いてあるものが正で、ここでは置き直さない。
    /// - 村の物の当たりを、今置いてある見た目のメッシュどおりに付け直し、NavMesh を焼き直す（<see cref="RefitColliders"/>）。手で動かした物・足した物にも効く。
    ///   当たりは見た目のメッシュそのまま（閉じた建物は凸に包む）。草花・茂みと小さな物には付けない。
    /// - 階のシーンの設定（FloorConfig）と、窓の外の景色の真ん中を引く（霧の調節の窓が使う）。
    /// </summary>
    public static class SurfaceScenery
    {
        private const string NavMeshPath = "Assets/_Project/Scenes/Surface/NavMesh-Surface.asset";

        /// <summary>階のシーンの FloorBootstrap に差してある FloorConfig。無ければ null（地上など）。</summary>
        internal static FloorConfig FindFloorConfig(Scene scene)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (FloorBootstrap bootstrap in root.GetComponentsInChildren<FloorBootstrap>(true))
                {
                    if (new SerializedObject(bootstrap).FindProperty("config").objectReferenceValue is FloorConfig config) return config;
                }
            }
            return null;
        }

        /// <summary>景色を置く真ん中。部屋は (0, 0) の角から並ぶグリッドの真ん中あたりに生え、高い建物の上の階なので高さの分だけ下（地面）にする。</summary>
        internal static Vector3 OutlookCenter(FloorConfig config)
        {
            var center = new Vector3(config.widthInCells, 0f, config.heightInCells) * (config.cellSize * 0.5f);
            center.y = -config.elevation;
            return center;
        }

        // 草花・茂みは通り抜ける。
        private static readonly string[] Passable = { "grass", "flower", "plant", "bush" };

        [MenuItem("Tools/TPS Dungeon/シーン/地上の当たり判定を付け直す", false, 215)]
        public static void RefitFromMenu()
        {
            Scene scene = SceneManager.GetActiveScene();
            GameObject surface = FindRoot(scene, "[Surface]");
            Transform village = surface != null ? surface.transform.Find("Village") : null;
            if (village == null)
            {
                Debug.LogError("開いているシーンに [Surface]/Village が無い。地上のシーンを開いてから実行すること。");
                return;
            }

            int count = RefitColliders(village);
            BakeNavMesh(surface);
            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log($"地上の当たり判定を付け直した（{count} 個にメッシュの当たり）。NavMesh も焼き直した。シーンは保存していない。");
        }

        /// <summary>
        /// 村の物の当たりを見た目のメッシュどおりに付け直す（手で置き直した物・足した物にも効く）。地面と道（Ground・Roads）と扉のトリガーは触らない。
        /// 閉じた建物（中に入れない）は凸に包んで、屋根を平らな坂にする（<see cref="AddMeshColliders"/>）。
        /// 草花・茂みと、小さい物（高さ 0.45 m 未満か、幅 0.5 m 未満）には付けない。メッシュの当たりを付けた数を返す。
        /// </summary>
        internal static int RefitColliders(Transform village)
        {
            int count = 0;
            foreach (Transform group in village)
            {
                if (group.name == "Ground" || group.name == "Roads") continue;
                if (PrefabUtility.IsAnyPrefabInstanceRoot(group.gameObject))
                {
                    if (Refit(group.gameObject)) count++;
                    continue;
                }
                foreach (Transform item in group)
                {
                    if (Refit(item.gameObject)) count++;
                }
            }
            return count;
        }

        private static bool Refit(GameObject item)
        {
            // 壊せる草花は、すり抜けられるレイヤーの箱を自分で持つ（BreakablePlantSetup）。
            if (item.GetComponent<BreakableProp>() != null) return false;

            foreach (Collider c in item.GetComponentsInChildren<Collider>(true))
            {
                if (!c.isTrigger) Object.DestroyImmediate(c);
            }

            if (!IsSolid(item)) return false;
            AddMeshColliders(item, convex: SourceName(item).Contains("building_"));
            return true;
        }

        private static string SourceName(GameObject item)
        {
            GameObject source = PrefabUtility.GetCorrespondingObjectFromSource(item);
            return (source != null ? source : item).name;
        }

        private static bool IsSolid(GameObject item)
        {
            string name = SourceName(item);
            foreach (string soft in Passable)
            {
                if (name.Contains(soft)) return false;
            }

            Bounds b = LocalBounds(item);
            Vector3 s = item.transform.lossyScale;
            float height = b.size.y * s.y;
            float width = Mathf.Max(b.size.x * s.x, b.size.z * s.z);
            return height >= 0.45f && width >= 0.5f;
        }

        /// <summary>instance の見た目の大きさ（instance のローカル空間）。</summary>
        private static Bounds LocalBounds(GameObject instance)
        {
            Transform root = instance.transform;
            bool any = false;
            var bounds = new Bounds();
            foreach (MeshFilter filter in instance.GetComponentsInChildren<MeshFilter>())
            {
                if (filter.sharedMesh == null) continue;
                Bounds mb = filter.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var corner = new Vector3((i & 1) == 0 ? mb.min.x : mb.max.x, (i & 2) == 0 ? mb.min.y : mb.max.y, (i & 4) == 0 ? mb.min.z : mb.max.z);
                    Vector3 local = root.InverseTransformPoint(filter.transform.TransformPoint(corner));
                    // InverseTransformPoint はスケールも戻すので、ここで掛け直さない（コライダはローカル空間で張る）。
                    if (!any) { bounds = new Bounds(local, Vector3.zero); any = true; }
                    else bounds.Encapsulate(local);
                }
            }
            return bounds;
        }

        internal static void BakeNavMesh(GameObject surfaceRoot)
        {
            var surface = surfaceRoot.GetComponent<NavMeshSurface>();
            if (surface == null) return;

            // 歩ける範囲（ショートカットのまわりまで）を揃えてから焼く。
            SurfaceWalkArea.Apply(surfaceRoot);

            // 味方と、すり抜けられる壊せる草花（Breakable）は焼かない。
            surface.layerMask = BreakableLayer.Exclude(AllyLayer.Exclude(~0));
            Physics.SyncTransforms();
            surface.BuildNavMesh();
            AssetDatabase.DeleteAsset(NavMeshPath);
            AssetDatabase.CreateAsset(surface.navMeshData, NavMeshPath);
            EditorUtility.SetDirty(surface);
        }

        /// <summary>
        /// 見た目のメッシュから当たりを付ける。convex でなければメッシュそのまま（露店の屋根の下に入れる）。
        /// convex なら外側を包む凸の形（屋根は板を重ねた段々なので、そのままだと段に引っかかって登れない。包めば平らな坂になる）。
        /// </summary>
        private static void AddMeshColliders(GameObject instance, bool convex = false)
        {
            foreach (MeshFilter filter in instance.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null) continue;
                var mesh = filter.gameObject.AddComponent<MeshCollider>();
                mesh.sharedMesh = filter.sharedMesh;
                mesh.convex = convex;
            }
        }


        private static GameObject FindRoot(Scene scene, string name)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (root.name == name) return root;
            }
            return null;
        }
    }
}

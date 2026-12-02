using System.Collections.Generic;
using TpsDungeon.Map.Runtime;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TpsDungeon.Party.Editor
{
    /// <summary>
    /// 地上の南（村のスポーンの背後）に、チュートリアルの道（[Surface]/Tutorial）を足す。
    /// 南端（<see cref="PlayerSpawnPoint.TutorialStart"/>）から北へ村まで、道に沿って区間（<see cref="TutorialZone"/>）を並べ、
    /// 入ると操作の案内が出る（文言は InteractionTexts.csv の tutorial_* の行）。跳ぶ練習の丸太、攻撃の練習のかかしの場所（<see cref="TutorialDummySpot"/>）も置く。
    /// 無い物だけを足す（置いた物を手で動かしていても戻さない）。道と広場にかかる森の木・藪・岩は脇へずらす。
    /// 足したら歩ける範囲を広げて NavMesh を焼き直す（<see cref="SurfaceScenery.BakeNavMesh"/>。見えない壁と地図も揃う）。
    /// </summary>
    public static class SurfaceTutorial
    {
        public const string HolderName = "Tutorial";

        private const string TerrainFolder = "Assets/ThirdParty/3D Model/RPGPP_LT/Prefabs/Nature/Terrain/";
        private const string PathA = TerrainFolder + "rpgpp_lt_terrain_path_01a.prefab";
        private const string PathB = TerrainFolder + "rpgpp_lt_terrain_path_01b.prefab";
        private const string Sand = TerrainFolder + "rpgpp_lt_terrain_sand_01.prefab";
        private const string Log = "Assets/ThirdParty/3D Model/RPGPP_LT/Prefabs/Props/Wood/rpgpp_lt_log_wood_02a.prefab";

        // 道は x = 0 に沿って、村の道の南端（z ≈ −33.5）から南へ。部品 1 枚は長さ約 11 m。
        // 村の道と同じく約 8.5 m おきに少し重ねて並べる（11 m おきだと見た目の端が欠けて隙間が空く）。
        // z ≈ −80 より南は遠景の丘（[Scenery]/Land、当たり無し）の裾が地面を覆うので、道はその手前で終える。
        private static readonly float[] RoadZ = { -36.5f, -45f, -53.5f, -62f, -70.5f };
        private const float RoadHalfWidth = 3.2f;
        private const float RoadSouth = -78f;
        private const float RoadNorth = -31f;

        // 道を置く前に当たりを付けておく地面の範囲（道と広場を含む）。
        private static readonly Rect GroundArea = Rect.MinMaxRect(-8f, -80f, 14f, -31f);

        private static readonly Vector3 Start = new Vector3(0f, 0f, -75f);

        // 跳ぶ練習の丸太。地面に沈めて、跳べる高さ（1.2 m）より十分低くする。
        private static readonly float[] LogZ = { -57f, -54f };
        private const float LogSink = 0.3f;

        // 攻撃の練習の広場（道の東）。
        private static readonly Vector3 PlazaCenter = new Vector3(7f, 0f, -47f);
        private static readonly Rect PlazaClear = Rect.MinMaxRect(2f, -53f, 11f, -41f);
        private static readonly Vector3[] DummyAt = { new Vector3(6f, 0f, -44f), new Vector3(8f, 0f, -47f), new Vector3(6f, 0f, -50f) };

        private readonly struct Zone
        {
            public readonly string Name;
            public readonly string TextId;
            public readonly Vector3 Center;
            public readonly Vector2 Size;

            public Zone(string name, string textId, Vector3 center, Vector2 size)
            {
                Name = name;
                TextId = textId;
                Center = center;
                Size = size;
            }
        }

        private static readonly Zone[] Zones =
        {
            new Zone("Zone_Move", "tutorial_move", new Vector3(0f, 0f, -72f), new Vector2(14f, 8f)),
            new Zone("Zone_Sprint", "tutorial_sprint", new Vector3(0f, 0f, -63.5f), new Vector2(14f, 9f)),
            new Zone("Zone_Jump", "tutorial_jump", new Vector3(0f, 0f, -55.5f), new Vector2(14f, 7f)),
            new Zone("Zone_Attack", "tutorial_attack", new Vector3(3f, 0f, -47f), new Vector2(22f, 10f)),
            new Zone("Zone_Items", "tutorial_items", new Vector3(0f, 0f, -37f), new Vector2(14f, 10f)),
        };

        [MenuItem("Tools/TPS Dungeon/シーン/地上にチュートリアルの道を足す", false, 216)]
        public static void AddFromMenu()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Play 中は触らない。Play を終えてから回す");
                return;
            }

            Scene scene = SceneManager.GetSceneByPath(SurfaceScene.ScenePath);
            if (!scene.isLoaded)
            {
                Debug.LogWarning($"地上のシーン（{SurfaceScene.ScenePath}）を開いてから回す");
                return;
            }

            GameObject surface = null;
            foreach (GameObject top in scene.GetRootGameObjects())
            {
                if (top.name == "[Surface]") surface = top;
            }
            if (surface == null)
            {
                Debug.LogError("地上のシーンに [Surface] が無い");
                return;
            }

            bool wasDirty = scene.isDirty;
            var log = new List<string>();

            // 南の地面のタイルは当たりが無く、その下の当たりは見た目より低い。先に当たりを付けてから地面の高さを測る。
            int ground = SurfaceWalkArea.SolidifyGround(scene, GroundArea);
            if (ground > 0) log.Add($"地面のタイル {ground} 枚に当たりを付けた");
            Physics.SyncTransforms();

            Transform holder = Child(surface.transform, HolderName, log);
            AddStart(holder, log);
            AddRoad(Child(holder, "Road", log), log);
            AddObstacles(Child(holder, "Obstacles", log), log);
            AddDummies(Child(holder, "Dummies", log), log);
            AddZones(Child(holder, "Zones", log), log);
            int moved = ClearForest(scene);
            if (moved > 0) log.Add($"道と広場にかかる森の物 {moved} 個を脇へずらした");

            if (log.Count == 0)
            {
                Debug.Log("地上のチュートリアルの道はもう全部ある");
                return;
            }

            // 歩ける範囲を道まで広げ（見えない壁・森の当たり・地図）、NavMesh を焼き直す。
            SurfaceScenery.BakeNavMesh(surface);
            log.Add("歩ける範囲を広げて NavMesh を焼き直した");

            EditorSceneManager.MarkSceneDirty(scene);
            if (wasDirty)
            {
                Debug.LogWarning("地上のチュートリアルの道: " + string.Join(" / ", log) + "。地上のシーンに前から未保存の変更があったので保存していない。確かめてから保存する");
                return;
            }
            EditorSceneManager.SaveScene(scene);
            Debug.Log("地上のチュートリアルの道: " + string.Join(" / ", log));
        }

        private static Transform Child(Transform parent, string name, List<string> log)
        {
            Transform existing = parent.Find(name);
            if (existing != null) return existing;

            var child = new GameObject(name).transform;
            child.SetParent(parent, false);
            Undo.RegisterCreatedObjectUndo(child.gameObject, "チュートリアルの道");
            if (parent.name == "[Surface]") log.Add($"[Surface]/{name} を作った");
            return child;
        }

        private static void AddStart(Transform holder, List<string> log)
        {
            foreach (PlayerSpawnPoint p in holder.GetComponentsInChildren<PlayerSpawnPoint>(true))
            {
                if (p.PointId == PlayerSpawnPoint.TutorialStart) return;
            }

            var go = new GameObject("TutorialStart");
            go.transform.SetParent(holder, false);
            go.transform.SetPositionAndRotation(OnGround(Start, holder) + Vector3.up * 0.05f, Quaternion.identity);
            go.AddComponent<PlayerSpawnPoint>().PointId = PlayerSpawnPoint.TutorialStart;
            Undo.RegisterCreatedObjectUndo(go, "チュートリアルの道");
            log.Add("南端に開始地点を置いた");
        }

        private static void AddRoad(Transform road, List<string> log)
        {
            int added = 0;
            for (int i = 0; i < RoadZ.Length; i++)
            {
                string name = $"Path_{i}";
                if (road.Find(name) != null) continue;

                // 村の道と同じく、部品を縦（z）に寝かせて少しずつ向きを揺らす。
                float yaw = 90f + (i % 2 == 0 ? -1.5f : 1.8f);
                GameObject tile = Place(i % 2 == 0 ? PathA : PathB, road, name, new Vector3(0f, 0f, RoadZ[i]), yaw, 0.2f);
                if (tile != null) added++;
            }

            if (road.Find("Plaza") == null)
            {
                GameObject sand = Place(Sand, road, "Plaza", PlazaCenter, 20f, 0.05f);
                if (sand != null)
                {
                    sand.transform.localScale = new Vector3(0.75f, 1f, 0.75f);
                    added++;
                }
            }
            if (added > 0) log.Add($"道の部品 {added} 枚を置いた");
        }

        private static void AddObstacles(Transform obstacles, List<string> log)
        {
            int added = 0;
            for (int i = 0; i < LogZ.Length; i++)
            {
                string name = $"Log_{i}";
                if (obstacles.Find(name) != null) continue;
                // 道を横切る向き（丸太の長い辺は x）。1 本目は少し西、2 本目は少し東に寄せる。
                var at = new Vector3(i % 2 == 0 ? -0.4f : 0.4f, 0f, LogZ[i]);
                if (Place(Log, obstacles, name, at, i % 2 == 0 ? 3f : -4f, -LogSink) != null) added++;
            }
            if (added > 0) log.Add($"丸太 {added} 本を置いた");
        }

        private static void AddDummies(Transform dummies, List<string> log)
        {
            int added = 0;
            for (int i = 0; i < DummyAt.Length; i++)
            {
                string name = $"Dummy_{i}";
                if (dummies.Find(name) != null) continue;

                var go = new GameObject(name);
                go.transform.SetParent(dummies, false);
                // 道（西）の方を向く。
                go.transform.SetPositionAndRotation(OnGround(DummyAt[i], dummies), Quaternion.Euler(0f, 270f, 0f));
                go.AddComponent<TutorialDummySpot>();
                Undo.RegisterCreatedObjectUndo(go, "チュートリアルの道");
                added++;
            }
            if (added > 0) log.Add($"かかしの場所 {added} つを置いた");
        }

        private static void AddZones(Transform zones, List<string> log)
        {
            int added = 0;
            foreach (Zone z in Zones)
            {
                if (zones.Find(z.Name) != null) continue;

                var go = new GameObject(z.Name);
                go.transform.SetParent(zones, false);
                go.transform.position = OnGround(z.Center, zones);
                var zone = go.AddComponent<TutorialZone>();
                zone.TextId = z.TextId;
                zone.Size = z.Size;
                Undo.RegisterCreatedObjectUndo(go, "チュートリアルの道");
                added++;
            }
            if (added > 0) log.Add($"案内の区間 {added} つを置いた");
        }

        /// <summary>プレハブを置く。足元を地面（道の物は除く）から lift 上げた高さにする。</summary>
        private static GameObject Place(string prefabPath, Transform parent, string name, Vector3 at, float yaw, float lift)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null)
            {
                Debug.LogError($"{prefabPath} が無いので {name} を置けない");
                return null;
            }

            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            go.name = name;
            go.transform.SetPositionAndRotation(OnGround(at, parent) + Vector3.up * lift, Quaternion.Euler(0f, yaw, 0f));
            Undo.RegisterCreatedObjectUndo(go, "チュートリアルの道");
            return go;
        }

        /// <summary>at の真下の地面（チュートリアルの物は除く）の高さにする。当たらなければそのまま。</summary>
        private static Vector3 OnGround(Vector3 at, Transform inside)
        {
            Transform holder = inside;
            while (holder != null && holder.name != HolderName) holder = holder.parent;

            RaycastHit[] hits = Physics.RaycastAll(new Vector3(at.x, 30f, at.z), Vector3.down, 60f, ~0, QueryTriggerInteraction.Ignore);
            float best = float.NegativeInfinity;
            foreach (RaycastHit hit in hits)
            {
                if (holder != null && hit.collider.transform.IsChildOf(holder)) continue;
                if (hit.point.y > best) best = hit.point.y;
            }
            if (!float.IsNegativeInfinity(best)) at.y = best;
            return at;
        }

        /// <summary>
        /// 森（[Scenery]/Forest）の物のうち、道の帯と攻撃の広場にかかる物を、帯・広場のすぐ外へずらす（消さない）。ずらした数を返す。
        /// もう外にある物は動かさないので、何度回しても同じ。
        /// </summary>
        private static int ClearForest(Scene scene)
        {
            Transform forest = null;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (root.name == "[Scenery]") forest = root.transform.Find("Forest");
            }
            if (forest == null) return 0;

            int moved = 0;
            foreach (Transform item in forest)
            {
                Vector3 p = item.position;
                var flat = new Vector2(p.x, p.z);
                bool onRoad = Mathf.Abs(p.x) < RoadHalfWidth && p.z > RoadSouth && p.z < RoadNorth;
                bool onPlaza = PlazaClear.Contains(flat);
                if (!onRoad && !onPlaza) continue;

                // 置き場所ごとに決まった揺らぎ（何度回しても同じ所へ）。
                float jitter = Mathf.Repeat(Mathf.Abs(p.z * 7.31f + p.x * 3.17f), 1.5f);
                bool plazaSide = p.x >= 0f && p.z > PlazaClear.yMin && p.z < PlazaClear.yMax;
                float x = plazaSide ? PlazaClear.xMax + 0.8f + jitter
                    : p.x >= 0f ? RoadHalfWidth + 0.8f + jitter
                    : -(RoadHalfWidth + 0.8f + jitter);

                Undo.RecordObject(item, "チュートリアルの道");
                item.position = new Vector3(x, p.y, p.z);
                moved++;
            }
            return moved;
        }
    }
}

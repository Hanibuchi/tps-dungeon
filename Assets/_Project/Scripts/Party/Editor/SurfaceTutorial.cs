using System.Collections.Generic;
using TpsDungeon.Items;
using TpsDungeon.Map.Runtime;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TpsDungeon.Party.Editor
{
    /// <summary>
    /// 地上の南（村のスポーンの背後の森）に、チュートリアルの道（[Surface]/Tutorial）を足す。
    /// 南西の端（<see cref="PlayerSpawnPoint.TutorialStart"/>）から村の道まで、森の中を曲がりくねって進む。
    /// 道に沿って区間（<see cref="TutorialZone"/>）を並べ、入ると操作の案内が出る（文言は InteractionTexts.csv の tutorial_* の行）。
    /// 途中で剣を拾い（<see cref="TutorialItemSpot"/>）、その先の広場で魔物と戦い（<see cref="TutorialEnemySpot"/>）、広場を出て北へ折れると城（ダンジョン）が見える。
    /// 見る所が 1 つになるよう、広場を出るまでは城が見えないように、道の城の側に松を並べる。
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
        private const string Pine = "Assets/ThirdParty/3D Model/RPGPP_LT/Prefabs/Nature/Vegetation/Trees/rpgpp_lt_tree_pine_01.prefab";
        private const string Sword = "Assets/_Project/Items/Weapons/Weapon_OneHanded_0E_RustySword.asset";
        private const string Tree01 = "Assets/ThirdParty/3D Model/RPGPP_LT/Prefabs/Nature/Vegetation/Trees/rpgpp_lt_tree_01.prefab";
        private const string Tree02 = "Assets/ThirdParty/3D Model/RPGPP_LT/Prefabs/Nature/Vegetation/Trees/rpgpp_lt_tree_02.prefab";
        // 敵は第 0 層（Enemies.csv の layers が 0）から選ぶ。野鳩 2 体と、遠くから撃つ針蜂 1 体。
        private const string Pigeon = "Assets/_Project/Prefabs/Enemies/WildPigeon.prefab";
        private const string Bee = "Assets/_Project/Prefabs/Enemies/NeedleBee.prefab";

        /// <summary>
        /// 道の中心を通る点（歩く順）。剣を拾い、広場で魔物を倒すまでは城（ダンジョン）が見えないよう森の中を通し、
        /// 広場を出て東から北へ折れたところで正面に城が見える。最後は西へ向かって村の道の南端（z ≈ −30）につなぐ。
        /// z ≈ −76 より南は遠景の丘（[Scenery]/Land、当たり無し）の裾が地面を覆うので、その手前に収める。
        /// </summary>
        private static readonly Vector2[] Route =
        {
            new Vector2(-24f, -73f), new Vector2(-16f, -70f), new Vector2(-10f, -63f), new Vector2(-13f, -55f),
            new Vector2(-21f, -49f), new Vector2(-19f, -41f), new Vector2(-9f, -39f), new Vector2(0f, -45f),
            new Vector2(10f, -48f), new Vector2(16f, -42f), new Vector2(20f, -37f), new Vector2(17f, -32.5f),
            new Vector2(9f, -31f), new Vector2(0f, -30f),
        };

        /// <summary>広場の出口（<see cref="Route"/> の番号）。ここまでの道からは城が見えないよう、城の側に松を並べる。</summary>
        private const int PlazaExit = 9;

        /// <summary>城（ダンジョン）の方向を測る点。城の正面の少し手前。</summary>
        private static readonly Vector2 CastleAt = new Vector2(2f, 45f);

        // 道の部品（長さ約 11 m・幅約 4.4 m）を曲線に沿って置く間隔。曲がり目で途切れないよう詰める。
        private const float TileStep = 6.5f;
        private const float RoadHalfWidth = 3f;

        // 戦う広場（道の東）。
        private static readonly Vector2 PlazaCenter = new Vector2(11f, -46f);
        private const float PlazaRadius = 6.5f;

        private static readonly Vector2 SwordAt = new Vector2(-20.5f, -45.5f);

        private static readonly (string Name, string Prefab, Vector2 At)[] EnemyAt =
        {
            ("Enemy_Pigeon_0", Pigeon, new Vector2(12f, -44f)),
            ("Enemy_Pigeon_1", Pigeon, new Vector2(13.5f, -48f)),
            ("Enemy_Bee", Bee, new Vector2(15f, -45f)),
        };

        // 道を置く前に当たりを付けておく地面の範囲（道と広場を含む）。
        private static readonly Rect GroundArea = Rect.MinMaxRect(-32f, -80f, 27f, -29f);

        private readonly struct Zone
        {
            public readonly string Name;
            public readonly string TextId;
            public readonly Vector2 Center;
            public readonly Vector2 Size;
            public readonly string[] Inputs;
            public readonly string After;

            public Zone(string name, string textId, Vector2 center, Vector2 size, params string[] inputs)
                : this(name, textId, null, center, size, inputs)
            {
            }

            public Zone(string name, string textId, string after, Vector2 center, Vector2 size, params string[] inputs)
            {
                Name = name;
                TextId = textId;
                After = after;
                Center = center;
                Size = size;
                Inputs = inputs;
            }
        }

        // 最後の区間（城が見えてから村へ向かう所）。落とす → 持ち物 → 地図 の案内を同じ所に重ね、1 つずつ順に出す。
        private static readonly Vector2 LastCenter = new Vector2(9f, -31.5f);
        private static readonly Vector2 LastSize = new Vector2(16f, 6f);

        /// <summary>
        /// 前に置いていた区間の位置・広さ。今のシーンの区間がこのままなら（手で動かしていなければ）、今の位置・広さへ移す。
        /// </summary>
        private static readonly (string Name, Vector2 Center, Vector2 Size)[] OldLayout =
        {
            ("Zone_Sprint", new Vector2(-11.5f, -60f), new Vector2(12f, 14f)),
            ("Zone_Pickup", new Vector2(-20f, -46f), new Vector2(12f, 12f)),
            ("Zone_Drop", new Vector2(3f, -34.5f), new Vector2(14f, 9f)),
            ("Zone_Inventory", new Vector2(3f, -34.5f), new Vector2(14f, 9f)),
            ("Zone_Map", new Vector2(3f, -34.5f), new Vector2(14f, 9f)),
        };

        // 前は 1 つの区間（Zone_Items・tutorial_items）にまとめて出していた。足すときにこれを落とすの区間へ変える。
        private const string OldItemsZone = "Zone_Items";
        private static readonly Vector2 OldItemsCenter = new Vector2(4f, -35f);
        private static readonly Vector2 OldItemsSize = new Vector2(14f, 6f);

        private static readonly Zone[] Zones =
        {
            new Zone("Zone_Move", "tutorial_move", new Vector2(-20f, -71.5f), new Vector2(14f, 10f),
                "Move:up", "Move:left", "Move:down", "Move:right"),
            new Zone("Zone_Sprint", "tutorial_sprint", new Vector2(-11.5f, -62f), new Vector2(12f, 10f), "Sprint"),
            new Zone("Zone_Jump", "tutorial_jump", new Vector2(-13f, -54f), new Vector2(12f, 6f), "Jump"),
            new Zone("Zone_Pickup", "tutorial_pickup", new Vector2(-20f, -45.5f), new Vector2(12f, 11f), "Interact"),
            new Zone("Zone_Attack", "tutorial_attack", new Vector2(9f, -46f), new Vector2(18f, 14f), "Attack"),
            new Zone("Zone_Drop", "tutorial_drop", LastCenter, LastSize, "Drop", "Interact"),
            new Zone("Zone_Inventory", "tutorial_inventory", "tutorial_drop", LastCenter, LastSize, "Inventory"),
            new Zone("Zone_Map", "tutorial_map", "tutorial_inventory", LastCenter, LastSize, "Map"),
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

            List<Vector3> curve = Curve();
            Transform holder = Child(surface.transform, HolderName, log);
            AddStart(holder, curve, log);
            Transform road = Child(holder, "Road", log);
            RelayRoad(road, curve, log);
            AddRoad(road, curve, log);
            SolidifyRoad(road, log);
            Transform screen = Child(holder, "Screen", log);
            AddScreen(screen, curve, log);
            AddCastleScreen(screen, curve, scene, log);
            AddSword(holder, log);
            Transform enemies = Child(holder, "Enemies", log);
            AddEnemies(enemies, log);
            Transform zones = Child(holder, "Zones", log);
            SplitItemsZone(zones, log);
            MoveOldZones(zones, log);
            AddZones(zones, log);
            int moved = ClearForest(scene, curve);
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

        // ---- 道の形 ----------------------------------------------------------

        /// <summary><see cref="Route"/> を通る滑らかな曲線（Catmull-Rom）を 0.5 m 刻みの点にする（y は 0）。</summary>
        private static List<Vector3> Curve()
        {
            var points = new List<Vector3>();
            for (int i = 0; i < Route.Length - 1; i++)
            {
                Vector2 p0 = Route[Mathf.Max(i - 1, 0)];
                Vector2 p1 = Route[i];
                Vector2 p2 = Route[i + 1];
                Vector2 p3 = Route[Mathf.Min(i + 2, Route.Length - 1)];
                int steps = Mathf.Max(2, Mathf.CeilToInt(Vector2.Distance(p1, p2) / 0.5f));
                for (int s = 0; s < steps; s++)
                {
                    float t = s / (float)steps;
                    Vector2 p = 0.5f * (2f * p1 + (-p0 + p2) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t * t
                        + (-p0 + 3f * p1 - 3f * p2 + p3) * t * t * t);
                    points.Add(new Vector3(p.x, 0f, p.y));
                }
            }
            Vector2 last = Route[Route.Length - 1];
            points.Add(new Vector3(last.x, 0f, last.y));
            return points;
        }

        /// <summary>曲線の index 番目の点での進む向き（水平・正規化）。</summary>
        private static Vector3 Tangent(List<Vector3> curve, int index)
        {
            Vector3 a = curve[Mathf.Max(index - 1, 0)];
            Vector3 b = curve[Mathf.Min(index + 1, curve.Count - 1)];
            Vector3 d = b - a;
            d.y = 0f;
            return d.sqrMagnitude > 1e-6f ? d.normalized : Vector3.forward;
        }

        /// <summary>水平の点 p から曲線までの距離と、いちばん近い点。</summary>
        private static float DistanceToCurve(List<Vector3> curve, Vector2 p, out Vector2 nearest)
        {
            float best = float.PositiveInfinity;
            nearest = p;
            for (int i = 0; i < curve.Count - 1; i++)
            {
                var a = new Vector2(curve[i].x, curve[i].z);
                var b = new Vector2(curve[i + 1].x, curve[i + 1].z);
                Vector2 ab = b - a;
                float t = ab.sqrMagnitude > 1e-6f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
                Vector2 q = a + ab * t;
                float d = Vector2.Distance(p, q);
                if (d < best)
                {
                    best = d;
                    nearest = q;
                }
            }
            return best;
        }

        // ---- 置く物 ----------------------------------------------------------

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

        /// <summary>開始地点は道の端から少し入った所（曲線の 4 番目の点、約 2 m）。</summary>
        private static int StartIndex(List<Vector3> curve) => Mathf.Min(4, curve.Count - 1);

        private static void AddStart(Transform holder, List<Vector3> curve, List<string> log)
        {
            foreach (PlayerSpawnPoint p in holder.GetComponentsInChildren<PlayerSpawnPoint>(true))
            {
                if (p.PointId == PlayerSpawnPoint.TutorialStart) return;
            }

            var go = new GameObject("TutorialStart");
            go.transform.SetParent(holder, false);
            // 道の進む向きを向いて立つ。
            int index = StartIndex(curve);
            go.transform.SetPositionAndRotation(OnGround(curve[index], holder) + Vector3.up * 0.05f,
                Quaternion.LookRotation(Tangent(curve, index), Vector3.up));
            go.AddComponent<PlayerSpawnPoint>().PointId = PlayerSpawnPoint.TutorialStart;
            Undo.RegisterCreatedObjectUndo(go, "チュートリアルの道");
            log.Add("道の端に開始地点を置いた");
        }

        /// <summary>道の部品を置く所（名前・位置・向き）。曲線に沿って <see cref="TileStep"/> おき。</summary>
        private static List<(string Name, Vector3 At, float Yaw, string Prefab)> RoadTiles(List<Vector3> curve)
        {
            var tiles = new List<(string, Vector3, float, string)>();
            float travelled = 0f;
            float next = 2.5f;
            for (int i = 1; i < curve.Count; i++)
            {
                travelled += Vector3.Distance(curve[i - 1], curve[i]);
                if (travelled < next) continue;
                next += TileStep;

                // 部品は長い辺がローカルの x。進む向きに長い辺を合わせる。
                Vector3 t = Tangent(curve, i);
                float yaw = Mathf.Atan2(-t.z, t.x) * Mathf.Rad2Deg;
                int n = tiles.Count;
                tiles.Add(($"Path_{n}", curve[i], yaw, n % 2 == 0 ? PathA : PathB));
            }
            return tiles;
        }

        /// <summary>
        /// 道の形を変えたあと、もう道の上に無い部品（置くはずの所から 1.5 m より離れた Path_n）を消す。<see cref="AddRoad"/> が今の形で置き直す。
        /// 今の形のまま置いてある部品は触らない。
        /// </summary>
        private static void RelayRoad(Transform road, List<Vector3> curve, List<string> log)
        {
            var expected = new Dictionary<string, Vector3>();
            foreach (var tile in RoadTiles(curve)) expected[tile.Name] = tile.At;

            var stale = new List<GameObject>();
            foreach (Transform piece in road)
            {
                if (!piece.name.StartsWith("Path_")) continue;
                Vector3 p = piece.position;
                bool fits = expected.TryGetValue(piece.name, out Vector3 at)
                    && Vector2.Distance(new Vector2(p.x, p.z), new Vector2(at.x, at.z)) < 1.5f;
                if (!fits) stale.Add(piece.gameObject);
            }
            foreach (GameObject go in stale) Undo.DestroyObjectImmediate(go);
            if (stale.Count > 0) log.Add($"道の形が変わったので、外れた部品 {stale.Count} 枚を置き直す");
        }

        private static void AddRoad(Transform road, List<Vector3> curve, List<string> log)
        {
            int added = 0;
            foreach (var tile in RoadTiles(curve))
            {
                if (road.Find(tile.Name) != null) continue;
                if (Place(tile.Prefab, road, tile.Name, tile.At, tile.Yaw, 0.2f) != null) added++;
            }

            if (road.Find("Plaza") == null)
            {
                GameObject sand = Place(Sand, road, "Plaza", new Vector3(PlazaCenter.x, 0f, PlazaCenter.y), 20f, 0.05f);
                if (sand != null)
                {
                    sand.transform.localScale = new Vector3(0.85f, 1f, 0.85f);
                    added++;
                }
            }
            if (added > 0) log.Add($"道の部品 {added} 枚を置いた");
        }

        /// <summary>
        /// 道の部品と広場のうち当たりの無い物に、見た目どおりの当たりを付ける。
        /// 部品は地面から少し上げて置いてあるので、当たりが無いと足も落とした物も下の地面まで沈んで、道に埋もれる。
        /// </summary>
        private static void SolidifyRoad(Transform road, List<string> log)
        {
            int count = 0;
            foreach (Transform piece in road)
            {
                if (piece.GetComponentInChildren<Collider>(true) != null) continue;
                bool added = false;
                foreach (MeshFilter filter in piece.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (filter.sharedMesh == null) continue;
                    Undo.AddComponent<MeshCollider>(filter.gameObject).sharedMesh = filter.sharedMesh;
                    added = true;
                }
                if (added) count++;
            }
            if (count > 0)
            {
                Physics.SyncTransforms();
                log.Add($"道の部品と広場 {count} 枚に当たりを付けた");
            }
        }

        /// <summary>開始地点から城（ダンジョン）が見えないよう、城の方向に松を並べる。幹には当たりを付ける。</summary>
        private static void AddScreen(Transform screen, List<Vector3> curve, List<string> log)
        {
            Vector3 start = curve[StartIndex(curve)];
            Vector3 toCastle = new Vector3(0f, 0f, 30f) - start;
            toCastle.y = 0f;
            toCastle.Normalize();
            Vector3 side = Vector3.Cross(Vector3.up, toCastle);

            int added = 0;
            int n = 0;
            float[] distances = { 5f, 8f, 11.5f };
            float[] offsets = { -4f, -1.3f, 1.3f, 4f };
            foreach (float d in distances)
            {
                foreach (float o in offsets)
                {
                    string name = $"Pine_{n++}";
                    if (screen.Find(name) != null) continue;

                    // 段ごとに横へずらして隙間を埋める。道の上には置かない。
                    float shift = d > 6f && d < 10f ? 1.3f : 0f;
                    Vector3 at = start + toCastle * d + side * (o + shift);
                    if (DistanceToCurve(curve, new Vector2(at.x, at.z), out _) < RoadHalfWidth + 0.5f) continue;

                    float yaw = Mathf.Repeat(at.x * 37f + at.z * 11f, 360f);
                    GameObject pine = Place(Pine, screen, name, at, yaw, 0f);
                    if (pine == null) continue;
                    float scale = 1.05f + Mathf.Repeat(at.x * 0.37f + at.z * 0.53f, 0.35f);
                    pine.transform.localScale = Vector3.one * scale;
                    var trunk = pine.AddComponent<CapsuleCollider>();
                    trunk.center = new Vector3(0f, 2f, 0f);
                    trunk.height = 4f;
                    trunk.radius = 0.35f;
                    added++;
                }
            }
            if (added > 0) log.Add($"開始地点から城を隠す松 {added} 本を置いた");
        }

        /// <summary>曲線のうち、<see cref="Route"/> の routeIndex 番目の点に当たる番号。</summary>
        private static int CurveIndexOf(int routeIndex)
        {
            int index = 0;
            for (int i = 0; i < routeIndex && i < Route.Length - 1; i++)
            {
                index += Mathf.Max(2, Mathf.CeilToInt(Vector2.Distance(Route[i], Route[i + 1]) / 0.5f));
            }
            return index;
        }

        /// <summary>
        /// 道の城の側に木を植える（[Tutorial]/Screen）。
        /// - 広場の出口まで（Block_x_z、松）: 剣を拾って広場で魔物を倒すまで城（ダンジョン）が見えないよう、道から 4〜11 m に並べる。
        /// - 広場の出口から先（Tail_x_z、森と同じ広葉樹と松を混ぜる）: 森を抜ける最後の区間も城の側が森に見えるよう、道から 4〜8.5 m に植える。
        ///   村の道・小物・スポーン地点など当たりのある物には掛けない。
        /// 道と広場には掛けず、森の木や岩・ほかの植えた木とは重ねない。幹には当たりを付ける。
        /// 置き場所は格子で決まるので、何度回しても同じ所（もうある物は足さない）。
        /// </summary>
        private static void AddCastleScreen(Transform screen, List<Vector3> curve, Scene scene, List<string> log)
        {
            int exit = Mathf.Min(CurveIndexOf(PlazaExit), curve.Count - 1);

            // 重ねない相手: 森の木と岩、もう植えてある木。
            var taken = new List<Vector2>();
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (root.name != "[Scenery]") continue;
                Transform forest = root.transform.Find("Forest");
                if (forest == null) continue;
                foreach (Transform item in forest)
                {
                    if (item.name.Contains("_tree_") || item.name.Contains("_rock_")) taken.Add(new Vector2(item.position.x, item.position.z));
                }
            }
            foreach (Transform tree in screen) taken.Add(new Vector2(tree.position.x, tree.position.z));

            int blocks = Plant(screen, curve, curve.GetRange(0, exit + 1), taken, "Block", 11f, mixed: false, avoidSolids: false);
            if (blocks > 0) log.Add($"広場を出るまで城を隠す松 {blocks} 本を置いた");
            int tail = Plant(screen, curve, curve.GetRange(exit, curve.Count - exit), taken, "Tail", 8.5f, mixed: true, avoidSolids: true);
            if (tail > 0) log.Add($"道の最後の区間の城の側に木 {tail} 本を植えた");
        }

        /// <summary>segment（曲線の一部）の城の側、道から near〜far m に木を植える。植えた数を返す。</summary>
        /// <param name="mixed">森と同じ広葉樹 2 種と松を混ぜる。false なら松だけ。</param>
        /// <param name="avoidSolids">当たりのある物（村の道・小物・スポーン地点のキャラなど。地面と道は除く）の近くには植えない。</param>
        private static int Plant(Transform screen, List<Vector3> curve, List<Vector3> segment, List<Vector2> taken,
            string prefix, float far, bool mixed, bool avoidSolids)
        {
            const float spacing = 2.6f;
            const float near = RoadHalfWidth + 1.2f;
            float xMin = float.PositiveInfinity, xMax = float.NegativeInfinity, zMin = float.PositiveInfinity, zMax = float.NegativeInfinity;
            foreach (Vector3 p in segment)
            {
                xMin = Mathf.Min(xMin, p.x);
                xMax = Mathf.Max(xMax, p.x);
                zMin = Mathf.Min(zMin, p.z);
                zMax = Mathf.Max(zMax, p.z);
            }

            int added = 0;
            for (int ix = Mathf.FloorToInt((xMin - far) / spacing); ix <= Mathf.CeilToInt((xMax + far) / spacing); ix++)
            {
                for (int iz = Mathf.FloorToInt((zMin - far) / spacing); iz <= Mathf.CeilToInt((zMax + far) / spacing); iz++)
                {
                    string name = $"{prefix}_{ix}_{iz}";
                    if (screen.Find(name) != null) continue;

                    // 格子の点を少し揺らして、並木に見えないようにする（何度回しても同じ揺れ）。
                    float jx = Mathf.Repeat(ix * 12.9898f + iz * 78.233f, 1f) - 0.5f;
                    float jz = Mathf.Repeat(ix * 39.346f + iz * 11.135f, 1f) - 0.5f;
                    var at = new Vector2(ix * spacing + jx * spacing * 0.6f, iz * spacing + jz * spacing * 0.6f);

                    float d = DistanceToCurve(segment, at, out Vector2 nearest);
                    if (d < near || d > far) continue;
                    if (DistanceToCurve(curve, at, out _) < near) continue;
                    if (Vector2.Distance(at, PlazaCenter) < PlazaRadius + 1f) continue;
                    // 城の側だけ（道のいちばん近い所から見て、城の方へ 70° 以内）。
                    Vector2 toCastle = (CastleAt - nearest).normalized;
                    if (Vector2.Dot((at - nearest).normalized, toCastle) < 0.35f) continue;
                    bool crowded = false;
                    foreach (Vector2 other in taken)
                    {
                        if ((other - at).sqrMagnitude < 1.7f * 1.7f)
                        {
                            crowded = true;
                            break;
                        }
                    }
                    if (crowded) continue;
                    if (avoidSolids && NearSolid(screen, at)) continue;

                    float yaw = Mathf.Repeat(at.x * 37f + at.y * 11f, 360f);
                    float pick = Mathf.Repeat(at.x * 0.731f + at.y * 0.417f, 1f);
                    string prefab = !mixed || pick < 0.34f ? Pine : pick < 0.67f ? Tree01 : Tree02;
                    GameObject tree = Place(prefab, screen, name, new Vector3(at.x, 0f, at.y), yaw, 0f);
                    if (tree == null) continue;
                    tree.transform.localScale = Vector3.one * (1.15f + Mathf.Repeat(at.x * 0.37f + at.y * 0.53f, 0.45f));
                    var trunk = tree.AddComponent<CapsuleCollider>();
                    trunk.center = new Vector3(0f, 2f, 0f);
                    trunk.height = 4f;
                    trunk.radius = 0.35f;
                    taken.Add(at);
                    added++;
                }
            }
            return added;
        }

        /// <summary>
        /// at のまわりに、当たりのある物があるか。地面のタイルとチュートリアルの物は数えない。
        /// 村の道（[Scenery]/Roads）は広め（3.5 m）に避け、入口をふさがない。
        /// </summary>
        private static bool NearSolid(Transform inside, Vector2 at)
        {
            Transform holder = inside;
            while (holder != null && holder.name != HolderName) holder = holder.parent;

            Vector3 center = OnGround(new Vector3(at.x, 0f, at.y), inside) + Vector3.up * 1.2f;
            foreach (Collider c in Physics.OverlapSphere(center, 3.5f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (c.transform.parent != null && c.transform.parent.name == "Roads") return true;
            }
            foreach (Collider c in Physics.OverlapSphere(center, 1.6f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (holder != null && c.transform.IsChildOf(holder)) continue;
                if (c.name.Contains("terrain_grass") || (c.transform.parent != null && c.transform.parent.name == "Roads")) continue;
                return true;
            }
            return false;
        }

        /// <summary>区間が前の位置・広さ（<see cref="OldLayout"/>）のままなら、今の位置・広さへ移す。手で動かしていれば触らない。</summary>
        private static void MoveOldZones(Transform zones, List<string> log)
        {
            int moved = 0;
            foreach (var (name, oldCenter, oldSize) in OldLayout)
            {
                Transform t = zones.Find(name);
                if (t == null || !t.TryGetComponent(out TutorialZone zone)) continue;
                Vector3 p = t.position;
                if (Vector2.Distance(new Vector2(p.x, p.z), oldCenter) > 0.01f || Vector2.Distance(zone.Size, oldSize) > 0.01f) continue;

                foreach (Zone z in Zones)
                {
                    if (z.Name != name) continue;
                    Undo.RecordObject(t, "チュートリアルの道");
                    Undo.RecordObject(zone, "チュートリアルの道");
                    t.position = OnGround(new Vector3(z.Center.x, 0f, z.Center.y), zones);
                    zone.Size = z.Size;
                    EditorUtility.SetDirty(zone);
                    moved++;
                }
            }
            if (moved > 0) log.Add($"区間 {moved} つを今の位置・広さへ移した");
        }

        private static void AddSword(Transform holder, List<string> log)
        {
            if (holder.GetComponentInChildren<TutorialItemSpot>(true) != null) return;

            var sword = AssetDatabase.LoadAssetAtPath<ItemDefinition>(Sword);
            if (sword == null)
            {
                Debug.LogError($"{Sword} が無いので、拾う剣の場所を置けない");
                return;
            }

            var go = new GameObject("Sword");
            go.transform.SetParent(holder, false);
            go.transform.position = OnGround(new Vector3(SwordAt.x, 0f, SwordAt.y), holder);
            var spot = go.AddComponent<TutorialItemSpot>();
            spot.Item = sword;
            spot.Id = "tutorial_sword";
            Undo.RegisterCreatedObjectUndo(go, "チュートリアルの道");
            log.Add("拾う剣の場所を置いた");
        }

        private static void AddEnemies(Transform enemies, List<string> log)
        {
            int added = 0;
            foreach (var (name, prefabPath, at) in EnemyAt)
            {
                if (enemies.Find(name) != null) continue;

                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                if (prefab == null)
                {
                    Debug.LogError($"{prefabPath} が無いので {name} を置けない");
                    continue;
                }

                var go = new GameObject(name);
                go.transform.SetParent(enemies, false);
                // 道（西）の方を向く。
                go.transform.SetPositionAndRotation(OnGround(new Vector3(at.x, 0f, at.y), enemies) + Vector3.up * 0.1f,
                    Quaternion.Euler(0f, 270f, 0f));
                go.AddComponent<TutorialEnemySpot>().Enemy = prefab;
                Undo.RegisterCreatedObjectUndo(go, "チュートリアルの道");
                added++;
            }
            if (added > 0) log.Add($"魔物の場所 {added} つを置いた");
        }

        /// <summary>
        /// 前の「持ち物と地図」の区間（<see cref="OldItemsZone"/>）を、落とすの区間に変える。後の 2 つは <see cref="AddZones"/> が同じ所に足す。
        /// 置いたままの位置・広さなら新しい位置・広さにし、手で動かしていればそれを保つ（後の 2 つもそこへ揃える）。
        /// </summary>
        private static void SplitItemsZone(Transform zones, List<string> log)
        {
            Transform old = zones.Find(OldItemsZone);
            if (old == null || !old.TryGetComponent(out TutorialZone zone)) return;

            Vector3 p = old.position;
            bool untouched = Vector2.Distance(new Vector2(p.x, p.z), OldItemsCenter) < 0.01f
                && Vector2.Distance(zone.Size, OldItemsSize) < 0.01f && old.rotation == Quaternion.identity;

            Zone drop = Zones[0];
            foreach (Zone z in Zones)
            {
                if (z.TextId == "tutorial_drop") drop = z;
            }

            Undo.RecordObject(old.gameObject, "チュートリアルの道");
            Undo.RecordObject(old, "チュートリアルの道");
            Undo.RecordObject(zone, "チュートリアルの道");
            old.name = drop.Name;
            zone.TextId = drop.TextId;
            zone.RequiredInputs = drop.Inputs;
            zone.After = drop.After;
            if (untouched)
            {
                old.position = OnGround(new Vector3(drop.Center.x, 0f, drop.Center.y), zones);
                zone.Size = drop.Size;
            }
            EditorUtility.SetDirty(zone);
            splitFrom = untouched ? null : old;
            log.Add($"{OldItemsZone} を {drop.Name} に変えた（落とす・持ち物・地図を順に出す）");
        }

        // 手で動かした前の区間。後の区間をそこへ揃えるため（AddZones で使う）。
        private static Transform splitFrom;

        private static void AddZones(Transform zones, List<string> log)
        {
            Transform alignTo = splitFrom;
            splitFrom = null;
            int added = 0;
            foreach (Zone z in Zones)
            {
                if (zones.Find(z.Name) != null) continue;

                var go = new GameObject(z.Name);
                go.transform.SetParent(zones, false);
                go.transform.position = OnGround(new Vector3(z.Center.x, 0f, z.Center.y), zones);
                var zone = go.AddComponent<TutorialZone>();
                zone.TextId = z.TextId;
                zone.Size = z.Size;
                zone.RequiredInputs = z.Inputs;
                zone.After = z.After;
                // 最後の区間を手で動かしていたら、後に続く区間もそこへ重ねる。
                if (alignTo != null && z.After != null && z.Center == LastCenter)
                {
                    go.transform.SetPositionAndRotation(alignTo.position, alignTo.rotation);
                    zone.Size = alignTo.GetComponent<TutorialZone>().Size;
                }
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

        /// <summary>at の真下の地面のタイル（チュートリアルの物・森の木や岩は除く）の高さにする。当たらなければそのまま。</summary>
        private static Vector3 OnGround(Vector3 at, Transform inside)
        {
            Transform holder = inside;
            while (holder != null && holder.name != HolderName) holder = holder.parent;

            RaycastHit[] hits = Physics.RaycastAll(new Vector3(at.x, 30f, at.z), Vector3.down, 60f, ~0, QueryTriggerInteraction.Ignore);
            float best = float.NegativeInfinity;
            foreach (RaycastHit hit in hits)
            {
                if (holder != null && hit.collider.transform.IsChildOf(holder)) continue;
                if (!hit.collider.name.Contains("terrain_grass")) continue;
                if (hit.point.y > best) best = hit.point.y;
            }
            if (!float.IsNegativeInfinity(best)) at.y = best;
            return at;
        }

        // ---- 森をよける ------------------------------------------------------

        private static bool InClearing(List<Vector3> curve, Vector2 p)
        {
            if (Vector2.Distance(p, PlazaCenter) < PlazaRadius) return true;
            return DistanceToCurve(curve, p, out _) < RoadHalfWidth;
        }

        /// <summary>
        /// 森（[Scenery]/Forest）の物のうち、道の帯と戦う広場にかかる物を、すぐ外へずらす（消さない）。ずらした数を返す。
        /// ずらした先がまた道にかかるなら、さらに遠くへ。もう外にある物は動かさないので、何度回しても同じ。
        /// </summary>
        private static int ClearForest(Scene scene, List<Vector3> curve)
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
                if (!InClearing(curve, flat)) continue;

                // 道（または広場の真ん中）から離れる向きへ押し出す。置き場所ごとに決まった揺らぎ（何度回しても同じ所へ）。
                bool inPlaza = Vector2.Distance(flat, PlazaCenter) < PlazaRadius;
                Vector2 from;
                if (inPlaza) from = PlazaCenter;
                else DistanceToCurve(curve, flat, out from);
                Vector2 away = flat - from;
                if (away.sqrMagnitude < 1e-4f) away = new Vector2(1f, 0f);
                away.Normalize();
                float jitter = Mathf.Repeat(Mathf.Abs(p.z * 7.31f + p.x * 3.17f), 1.5f);
                float edge = inPlaza ? PlazaRadius : RoadHalfWidth;

                Vector2 to = flat;
                for (float push = 0.8f + jitter; push < 20f; push += 1.5f)
                {
                    to = from + away * (edge + push);
                    if (!InClearing(curve, to)) break;
                }

                Undo.RecordObject(item, "チュートリアルの道");
                item.position = new Vector3(to.x, p.y, to.y);
                moved++;
            }
            return moved;
        }
    }
}

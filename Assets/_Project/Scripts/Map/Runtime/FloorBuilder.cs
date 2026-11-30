using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using TpsDungeon.Map.Authoring;
using TpsDungeon.Map.Data;
using TpsDungeon.Map.Generation;

namespace TpsDungeon.Map.Runtime
{
    /// <summary>
    /// FloorLayout をシーン上の実体に変換する。
    /// 部屋は Prefab をそのまま置き、壁とドアはセル境界の判定から組み立てる。
    /// 生成物はすべて 1 つのルート配下に入れるので、作り直すときはルートごと捨てればよい。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("TPS Dungeon/Floor Builder")]
    public sealed class FloorBuilder : MonoBehaviour
    {
        private const string GeneratedRootName = "[Generated Floor]";

        /// <summary>NavMesh のベイクなど、具現化が終わってから走らせたい処理のためのフック。</summary>
        public event Action<FloorLayout> Built;

        public FloorLayout CurrentLayout { get; private set; }
        public FloorOccupancy CurrentOccupancy { get; private set; }
        public Transform GeneratedRoot { get; private set; }
        /// <summary>天井をまとめた子。NavMesh を焼くとき、天井の上を歩ける所にしないよう外すのに使う。</summary>
        public Transform CeilingRoot { get; private set; }
        /// <summary>入口の部屋に置いた下り階段。行き先は FloorBootstrap が入れる。</summary>
        public GameObject EntranceStair { get; private set; }

        /// <summary>置いた店と、その正面の客の立つ所（CustomerSpot。店を向いている）。デバッグで店の前へ跳ぶのに使う。</summary>
        public IReadOnlyList<(DungeonShopKind Kind, GameObject Shop, Transform CustomerSpot)> Shops => shops;

        private readonly List<(DungeonShopKind Kind, GameObject Shop, Transform CustomerSpot)> shops = new List<(DungeonShopKind, GameObject, Transform)>();

        /// <summary>店の正面から客の立つ所までの距離（m）。部屋は 5 m 四方なので、ドアの手前に収まる。</summary>
        private const float CustomerDistance = 1.9f;
        /// <summary>出口の部屋に置いた上り階段。</summary>
        public GameObject ExitStair { get; private set; }

        /// <summary>木箱の数・宝箱の確率に掛ける倍率（魂の強化。SoulUpgradeWorld が入れる）。次の Build から効く。</summary>
        public static float BoxSpawnMultiplier { get; set; } = 1f;

        /// <summary>パーティーを出口（上り階段の脇）に立たせるか。上の階から降りてきたとき。次の Build から効く。</summary>
        public bool SpawnAtExit { get; set; }
        /// <summary>閉ざされた扉（ボスを倒すまで開かない出口の扉など）。Unlock で開けられるようになる。</summary>
        public IReadOnlyList<Door> LockedDoors => lockedDoors;
        private readonly List<Door> lockedDoors = new List<Door>();

        /// <summary>閉ざされた扉をすべて開けられるようにする。ボスを倒したときに呼ぶ。</summary>
        public void UnlockDoors()
        {
            foreach (var door in lockedDoors)
            {
                if (door != null) door.Unlock();
            }
            DoorsUnlocked?.Invoke();
        }

        /// <summary>閉ざされた扉を開けられるようにした（UnlockDoors）。出口の階段もこれで開く（FloorBootstrap）。</summary>
        public event Action DoorsUnlocked;

        /// <summary>まだ閉ざされている扉があるか。あれば出口の階段は閉じておく（扉の隙間から奥の階段を調べて抜けられないように）。</summary>
        public bool HasLockedDoors
        {
            get
            {
                foreach (var door in lockedDoors)
                {
                    if (door != null && door.IsLocked) return true;
                }
                return false;
            }
        }

        // 置いたドアと、それが結ぶ辺（どの 2 部屋の間か）。
        private readonly Dictionary<Door, RoomEdge> doorEdges = new Dictionary<Door, RoomEdge>();

        /// <summary>このフロアのドアが調べて開けられた。辺から両側の部屋が分かる（部屋の敵を出す・モンスターハウスに閉じ込める）。</summary>
        public event Action<Door, RoomEdge> DoorOpened;

        /// <summary>ドアが結ぶ辺。このフロアのドアでなければ false。</summary>
        public bool TryGetEdge(Door door, out RoomEdge edge)
        {
            edge = null;
            return door != null && doorEdges.TryGetValue(door, out edge);
        }

        /// <summary>その部屋に面したドアを全部。</summary>
        public IEnumerable<Door> DoorsOf(int room)
        {
            foreach (var pair in doorEdges)
            {
                if (pair.Key != null && (pair.Value.RoomA == room || pair.Value.RoomB == room)) yield return pair.Key;
            }
        }

        private void OnDoorOpened(Door door)
        {
            if (doorEdges.TryGetValue(door, out var edge)) DoorOpened?.Invoke(door, edge);
        }

        /// <summary>ショートカットの部屋に置いた井戸。その階に無ければ null。</summary>
        public GameObject ShortcutMarker { get; private set; }

        /// <summary>井戸の調べる所（地上へ降りる）。層と開き閉めは FloorBootstrap が入れる。その階に無ければ null。</summary>
        public ShortcutPoint ShortcutWell { get; private set; }

        /// <summary>ショートカットの部屋の扉。その層を解放するまで閉ざしておく（LockedDoors には入れない。ボスを倒しても開かない）。</summary>
        public Door ShortcutDoor { get; private set; }

        private float cellSize = 3f;
        private float wallHeight = 5f;

        // 窓にした境界（両側から引けるよう、セルと向きの組を 2 通り入れる）。置き物の松明を窓に掛けないため。
        private readonly HashSet<(GridPos cell, Direction dir)> windowEdges = new HashSet<(GridPos, Direction)>();

        // FeatureCell に置いた物のうち、床・天井・土台の組み方を頼んできたもの（FloorFeature）。
        private readonly Dictionary<GridPos, FloorFeature> featureAt = new Dictionary<GridPos, FloorFeature>();

        public FloorLayout Build(FloorConfig config, int seed) => Build(config, seed, false);

        /// <param name="shortcutUnlocked">この層のショートカットを解放してあるか。解放してあれば、ランダムな階にも確率でショートカットの部屋（井戸）を置く。</param>
        /// <param name="bankUnlocked">倉庫を開放してあるか。開放してあれば、ランダムな階にも確率で倉庫兼銀行の部屋を置く。</param>
        public FloorLayout Build(FloorConfig config, int seed, bool shortcutUnlocked, bool bankUnlocked = false)
        {
            if (config == null) throw new ArgumentNullException(nameof(config));

            Clear();

            cellSize = config.cellSize;
            wallHeight = config.wallHeight;
            var layout = config.layoutShape == FloorLayoutShape.Boss
                ? config.GenerateBossLayout(seed)
                : FloorLayoutGenerator.Generate(DungeonShops.ApplyDebug(config.BuildParams(shortcutUnlocked, bankUnlocked)), seed);
            var occupancy = new FloorOccupancy(layout);

            var root = new GameObject(GeneratedRootName).transform;
            root.SetParent(transform, false);

            var rooms = NewGroup(root, "Rooms");
            var boundaries = NewGroup(root, "Walls");
            var features = NewGroup(root, "Features");
            var props = NewGroup(root, "Props");
            var ceiling = NewGroup(root, "Ceiling");
            var foundation = NewGroup(root, "Foundation");

            var roomObjects = BuildRooms(layout, config, rooms);
            BuildBoundaries(layout, occupancy, config, boundaries, new System.Random(seed));
            BuildFeatures(layout, config, features, roomObjects);
            BuildProps(layout, occupancy, config, props);
            BuildCeiling(occupancy, config, ceiling);
            BuildFoundation(occupancy, config, foundation);
            BuildVolume(config, root);
            ApplyAmbient(config);

            GeneratedRoot = root;
            CeilingRoot = ceiling;
            CurrentLayout = layout;
            CurrentOccupancy = occupancy;

            Built?.Invoke(layout);
            return layout;
        }

        public void Clear()
        {
            CurrentLayout = null;
            CurrentOccupancy = null;
            GeneratedRoot = null;
            CeilingRoot = null;
            EntranceStair = null;
            ExitStair = null;
            shops.Clear();
            ShortcutMarker = null;
            ShortcutWell = null;
            ShortcutDoor = null;
            lockedDoors.Clear();
            foreach (var door in doorEdges.Keys)
            {
                if (door != null) door.Opened -= OnDoorOpened;
            }
            doorEdges.Clear();
            featureAt.Clear();
            windowEdges.Clear();
            if (moodProfile != null)
            {
                if (Application.isPlaying) Destroy(moodProfile);
                else DestroyImmediate(moodProfile);
                moodProfile = null;
            }

            // 生成物は毎回同じ名前のルートにまとめているので、名前で探して消す。
            // エディタから作り直したときに前回分が残らないよう、子を全部見る。
            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                var child = transform.GetChild(i);
                if (child.name != GeneratedRootName) continue;
                if (Application.isPlaying) Destroy(child.gameObject);
                else DestroyImmediate(child.gameObject);
            }
        }

        private static Transform NewGroup(Transform parent, string name)
        {
            var group = new GameObject(name).transform;
            group.SetParent(parent, false);
            return group;
        }

        /// <returns>部屋の番号から置いた実体へ。</returns>
        private Dictionary<int, GameObject> BuildRooms(FloorLayout layout, FloorConfig config, Transform parent)
        {
            var placed = new Dictionary<int, GameObject>();
            foreach (var room in layout.Rooms)
            {
                var prefab = config.RoomPrefabFor(room.Template.Id);
                if (prefab == null)
                {
                    Debug.LogWarning($"テンプレート '{room.Template.Id}' の Prefab がカタログに無いので部屋 {room.Index} を飛ばした", this);
                    continue;
                }

                var instance = Instantiate(prefab, parent);
                instance.name = $"Room{room.Index}_{room.Template.Id}_{room.Role}";
                instance.transform.SetLocalPositionAndRotation(
                    RoomLocalPosition(room), Quaternion.Euler(0f, 90f * room.Rotation, 0f));
                placed[room.Index] = instance;
            }
            return placed;
        }

        /// <summary>
        /// 回転は Prefab のローカル原点（セル (0,0) の角）まわりに掛かるので、
        /// 回した後の footprint の最小角が Bounds の最小角に来るよう位置をずらす。
        /// </summary>
        private Vector3 RoomLocalPosition(RoomInstance room)
        {
            float unrotatedWidth = room.Template.Width * cellSize;
            float unrotatedHeight = room.Template.Height * cellSize;

            Vector3 offset;
            switch (room.Rotation)
            {
                case 1: offset = new Vector3(0f, 0f, unrotatedWidth); break;
                case 2: offset = new Vector3(unrotatedWidth, 0f, unrotatedHeight); break;
                case 3: offset = new Vector3(unrotatedHeight, 0f, 0f); break;
                default: offset = Vector3.zero; break;
            }

            return new Vector3(room.Bounds.X * cellSize, 0f, room.Bounds.Y * cellSize) + offset;
        }

        /// <summary>
        /// セル境界を 1 つずつ見て壁かドアを建てる。
        /// 各境界を 1 回だけ処理するため、North と East 方向だけを見る。
        /// グリッド外側の境界も拾えるよう、走査は -1 から始める。
        /// 片側が空（外に面した壁）なら、windowChance の確率で窓付きの壁にする。左右対称の階では窓も左右で揃える。
        /// 大扉の辺（RoomEdge.IsGrandDoor）には、grandDoorPrefab があれば普通のドアの代わりにそれを置く。
        /// 閉ざされた辺（RoomEdge.IsLocked）のドアは閉ざしておき、LockedDoors に控える。
        /// ショートカットの部屋の辺（RoomEdge.IsShortcutDoor）のドアも閉ざしておき、ShortcutDoor に控える（開けるのは FloorBootstrap）。
        /// ドアはどれも辺と一緒に控え、開けられたら DoorOpened で知らせる。
        /// </summary>
        private void BuildBoundaries(FloorLayout layout, FloorOccupancy occupancy, FloorConfig config, Transform parent, System.Random random)
        {
            if (config.wallPrefab == null)
            {
                Debug.LogWarning("wallPrefab が未設定なので壁を省略した", this);
                return;
            }

            var outward = new[] { Direction.North, Direction.East };

            for (int y = -1; y < occupancy.Height; y++)
            {
                for (int x = -1; x < occupancy.Width; x++)
                {
                    var cell = new GridPos(x, y);
                    foreach (var dir in outward)
                    {
                        var neighbor = cell + dir.Offset();

                        bool cellFilled = occupancy.KindAt(cell) != CellKind.Empty;
                        bool neighborFilled = occupancy.KindAt(neighbor) != CellKind.Empty;

                        BoundaryKind kind;
                        if (cellFilled) kind = occupancy.BoundaryAt(cell, dir);
                        else if (neighborFilled) kind = occupancy.BoundaryAt(neighbor, dir.Opposite());
                        else continue;

                        if (kind == BoundaryKind.None) continue;

                        bool window = kind == BoundaryKind.Wall && cellFilled != neighborFilled
                            && config.windowWallPrefab != null && RollWindow(layout, cell, dir, random) < config.windowChance;
                        var edge = kind == BoundaryKind.Door ? EdgeAt(layout, occupancy, cell, dir, neighbor) : null;
                        bool grand = edge != null && edge.IsGrandDoor && config.grandDoorPrefab != null;

                        var prefab = grand ? config.grandDoorPrefab
                            : kind == BoundaryKind.Door && config.doorPrefab != null ? config.doorPrefab
                            : window ? config.windowWallPrefab
                            : config.wallPrefab;

                        if (window)
                        {
                            windowEdges.Add((cell, dir));
                            windowEdges.Add((neighbor, dir.Opposite()));
                        }

                        var piece = Instantiate(prefab, parent);
                        piece.name = window ? $"Window_{x}_{y}_{dir}" : grand ? $"GrandDoor_{x}_{y}_{dir}" : $"{kind}_{x}_{y}_{dir}";
                        if (edge != null && piece.TryGetComponent(out Door door))
                        {
                            doorEdges[door] = edge;
                            door.Opened += OnDoorOpened;
                            if (edge.IsLocked)
                            {
                                door.IsLocked = true;
                                lockedDoors.Add(door);
                            }
                            if (edge.IsShortcutDoor)
                            {
                                door.IsLocked = true;
                                ShortcutDoor = door;
                            }
                        }
                        piece.transform.SetLocalPositionAndRotation(
                            BoundaryCenter(cell, dir), Quaternion.Euler(0f, 90f * (int)dir, 0f));
                        // 壁・窓・ドアは実寸で作ってあるのでスケールしない（伸ばすと素材の模様の密度が崩れる）。
                    }
                }
            }
        }

        /// <summary>
        /// 外に面した壁を窓にするかの値（0〜1）。ランダムの階は乱数をそのまま引く。
        /// 左右対称の階では、境界とその鏡像で同じ値になるよう、左右のうち決まった側の境界をシードと混ぜて決める。
        /// </summary>
        private static double RollWindow(FloorLayout layout, GridPos cell, Direction dir, System.Random random)
        {
            if (!layout.MirrorColumn.HasValue) return random.NextDouble();

            var (keyCell, keyDir) = MirrorCanonical(cell, dir, layout.MirrorColumn.Value);
            unchecked
            {
                uint h = (uint)layout.Seed * 0x9E3779B1u;
                h ^= (uint)keyCell.X * 0x85EBCA77u;
                h = (h << 13 | h >> 19) * 0xC2B2AE3Du;
                h ^= (uint)keyCell.Y * 0x27D4EB2Fu;
                h ^= (uint)keyDir * 0x165667B1u;
                h ^= h >> 15;
                h *= 0x2C1B3C6Du;
                h ^= h >> 12;
                return (h & 0xFFFFFF) / (double)0x1000000;
            }
        }

        /// <summary>
        /// 境界（cell の dir 側）と、それを列 axis で左右に映した境界のうち、決まった方を返す。
        /// 東西の向きは映すと入れ替わる（cell の東の境界 = 映したセルの西の境界）。
        /// </summary>
        public static (GridPos cell, Direction dir) MirrorCanonical(GridPos cell, Direction dir, int axis)
        {
            var mirrored = new GridPos(2 * axis - cell.X, cell.Y);
            var mirroredDir = dir == Direction.East ? Direction.West : dir == Direction.West ? Direction.East : dir;
            // 同じ境界でも表し方が 2 通り（cell の東 = 東隣の西）あるので、北と東の側で表してから比べる。
            var a = Normalize(cell, dir);
            var b = Normalize(mirrored, mirroredDir);
            return a.cell.X < b.cell.X || (a.cell.X == b.cell.X && (int)a.dir <= (int)b.dir) ? a : b;

            static (GridPos cell, Direction dir) Normalize(GridPos c, Direction d) =>
                d == Direction.South || d == Direction.West ? (c + d.Offset(), d.Opposite()) : (c, d);
        }

        /// <summary>cell の dir 側の境界のドアの辺。</summary>
        private static RoomEdge EdgeAt(FloorLayout layout, FloorOccupancy occupancy, GridPos cell, Direction dir, GridPos neighbor)
        {
            var socket = occupancy.DoorAt(cell, dir) ?? occupancy.DoorAt(neighbor, dir.Opposite());
            return socket != null && socket.UsedByEdge >= 0 && socket.UsedByEdge < layout.Edges.Count
                ? layout.Edges[socket.UsedByEdge]
                : null;
        }

        /// <summary>部屋のセルごとに、壁の上端の高さへ天井を 1 枚ずつ張る。</summary>
        private void BuildCeiling(FloorOccupancy occupancy, FloorConfig config, Transform parent)
        {
            if (config.ceilingPrefab == null) return;

            for (int y = 0; y < occupancy.Height; y++)
            {
                for (int x = 0; x < occupancy.Width; x++)
                {
                    var cell = new GridPos(x, y);
                    if (occupancy.KindAt(cell) == CellKind.Empty) continue;
                    if (featureAt.TryGetValue(cell, out var feature) && feature.replacesCeiling) continue;

                    var piece = Instantiate(config.ceilingPrefab, parent);
                    piece.name = $"Ceiling_{x}_{y}";
                    piece.transform.SetLocalPositionAndRotation(CellCenter(cell) + Vector3.up * wallHeight, Quaternion.identity);
                }
            }
        }

        /// <summary>
        /// 部屋のセルごとに、床の下から地面まで土台を伸ばす。この階は高い建物の上にある体なので、
        /// 窓から隣の棟を見たときに宙に浮いて見えないように。見せるだけなので当たりは持たせない。
        /// </summary>
        private void BuildFoundation(FloorOccupancy occupancy, FloorConfig config, Transform parent)
        {
            if (config.foundationPrefab == null || config.elevation <= 0f) return;

            for (int y = 0; y < occupancy.Height; y++)
            {
                for (int x = 0; x < occupancy.Width; x++)
                {
                    var cell = new GridPos(x, y);
                    if (occupancy.KindAt(cell) == CellKind.Empty) continue;

                    var piece = Instantiate(config.foundationPrefab, parent);
                    piece.name = $"Foundation_{x}_{y}";
                    // 部屋の床の板（厚み 0.1）の下から。竪穴を掘っているセルはその底から。
                    float depth = featureAt.TryGetValue(cell, out var feature) ? feature.depthBelowFloor : 0f;
                    piece.transform.SetLocalPositionAndRotation(CellCenter(cell) + Vector3.down * Mathf.Max(0.1f, depth), Quaternion.identity);
                }
            }
        }

        /// <summary>
        /// 階の Global Volume を生成ルートの下に置く。どのシーンで階を作っても（L1_Random でも確認用シーンでも）同じ見た目になるよう、シーンには置かない。
        /// カメラの post-processing は FloorPostProcessing が Play 中だけ有効にし、作り直しや片付けで消えるときに戻す。
        /// </summary>
        private void BuildVolume(FloorConfig config, Transform parent)
        {
            if (config.volumeProfile == null) return;

            var holder = new GameObject("Global Volume");
            holder.transform.SetParent(parent, false);
            var volume = holder.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.sharedProfile = config.volumeProfile;
            holder.AddComponent<FloorPostProcessing>();

            BuildMoodVolume(config.mood.IsUnset ? FloorMood.Default : config.mood, parent);
        }

        /// <summary>
        /// 層の色味（FloorMood）を、共通の Global Volume の上に重ねる（priority 1）。共通の Volume のアセットは手で調節してあるので触らず、
        /// 上書きするのは色（colorFilter）・彩度・周りの暗さ（Vignette）だけ。露出などは共通の Volume の値がそのまま効く。
        /// プロファイルは実行のたびに作る（アセットにしない）。
        /// </summary>
        private void BuildMoodVolume(FloorMood mood, Transform parent)
        {
            var holder = new GameObject("Mood Volume");
            holder.transform.SetParent(parent, false);
            var volume = holder.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 1f;

            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            profile.name = "Mood (generated)";
            profile.hideFlags = HideFlags.DontSave;
            var color = profile.Add<UnityEngine.Rendering.Universal.ColorAdjustments>();
            color.colorFilter.Override(mood.filter);
            color.saturation.Override(mood.saturation);
            var vignette = profile.Add<UnityEngine.Rendering.Universal.Vignette>();
            vignette.intensity.Override(mood.vignette);
            vignette.smoothness.Override(0.45f);
            volume.sharedProfile = profile;
            moodProfile = profile;
        }

        // 重ねる Volume のために作ったプロファイル。アセットではないので、作り直すとき（Clear）と消えるときに捨てる。
        private VolumeProfile moodProfile;

        private void OnDestroy()
        {
            if (moodProfile == null) return;
            if (Application.isPlaying) Destroy(moodProfile);
            else DestroyImmediate(moodProfile);
            moodProfile = null;
        }

        /// <summary>
        /// Play 中だけ、層の環境光（FloorMood.ambient）を入れる。天井で日の光が届かない室内の明るさの元になる。
        /// 環境光はシーンの設定なので、エディタで階を組んだときに変えるとシーンが変わってしまう。だから Play 中に限る（地上へ戻れば地上のシーンの値になる）。
        /// </summary>
        private static void ApplyAmbient(FloorConfig config)
        {
            if (!Application.isPlaying) return;
            var mood = config.mood.IsUnset ? FloorMood.Default : config.mood;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = mood.ambient;
            RenderSettings.ambientEquatorColor = mood.ambient * 0.85f;
            RenderSettings.ambientGroundColor = mood.ambient * 0.55f;
        }

        /// <summary>
        /// 入口には下の階への下り階段、出口には上の階への上り階段を部屋の FeatureCell に、店の部屋にはその種類の店（武器屋・倉庫兼銀行・ガチャ）を部屋の真ん中に置く。
        /// 店は階段と同じく、正面（ローカル -Z）を開いているドアの方へ向ける。
        /// ショートカットの部屋があれば、そのセルに井戸を置き、地上から登ってきたパーティーのスポーン地点（PlayerSpawnPoint.Shortcut）も置く。
        /// 置いた物が FloorFeature を持っていれば、そのセルの床・天井・土台をそれに合わせる。
        /// </summary>
        private void BuildFeatures(FloorLayout layout, FloorConfig config, Transform parent, Dictionary<int, GameObject> roomObjects)
        {
            EntranceStair = Spawn(layout.EntranceRoom, config.stairDownPrefab, "StairDown", true);
            ExitStair = Spawn(layout.ExitRoom, config.stairUpPrefab, "StairUp", true);
            foreach (var shop in layout.Shops)
            {
                var placed = Spawn(shop.Room, ShopPrefab(config, shop.Kind), $"Shop{shop.Kind}", false, faceDoor: true);
                if (placed == null) continue;
                var spot = new GameObject("CustomerSpot").transform;
                spot.SetParent(placed.transform, false);
                spot.SetLocalPositionAndRotation(new Vector3(0f, 0.05f, -CustomerDistance), Quaternion.identity);
                shops.Add((shop.Kind, placed, spot));
            }
            if (layout.ShortcutCell.HasValue && config.shortcutMarkerPrefab != null)
            {
                var cell = layout.ShortcutCell.Value;
                var room = RoomAtCell(layout, cell);
                var shortcut = Instantiate(config.shortcutMarkerPrefab, parent);
                shortcut.name = "Shortcut";
                // 部屋と同じだけ回す。井戸は部屋の Prefab のドアの向き（西）を前提に作ってある（地上から登ってきたパーティーはドアの側に立つ）。
                shortcut.transform.SetLocalPositionAndRotation(CellCenter(cell), Quaternion.Euler(0f, 90f * (room != null ? room.Rotation : 0), 0f));
                ShortcutMarker = shortcut;
                ShortcutWell = shortcut.GetComponentInChildren<ShortcutPoint>(true);

                if (shortcut.TryGetComponent(out FloorFeature feature))
                {
                    featureAt[cell] = feature;
                    if (feature.replacesRoomFloor && room != null) RemoveRoomFloor(room, roomObjects);
                }

                var spawn = new GameObject("ShortcutSpawn");
                spawn.transform.SetParent(parent, false);
                var at = shortcut.transform.Find("SpawnPoint");
                if (at != null) spawn.transform.SetPositionAndRotation(at.position, at.rotation);
                else spawn.transform.localPosition = CellCenter(cell) + new Vector3(-cellSize * 0.35f, 0.05f, 0f);
                spawn.AddComponent<PlayerSpawnPoint>().PointId = PlayerSpawnPoint.Shortcut;
            }
            PlaceSpawnPoint(layout, parent);

            // faceDoor: 正面（回転 0 で -Z、南）を開いているドアの方へ向ける（店。ドアの多い部屋なので食い違っても知らせない）。
            GameObject Spawn(int roomIndex, GameObject prefab, string label, bool isStair, bool faceDoor = false)
            {
                if (roomIndex < 0 || prefab == null) return null;

                var room = layout.RoomAt(roomIndex);
                if (room == null) return null;

                var marker = Instantiate(prefab, parent);
                marker.name = $"{label}_Room{roomIndex}";
                // 階段は回転 0 で南のドアから登る（下りる）形に作ってあるので、実際に開いているドアの方へ登り口を向ける。
                // 階段の部屋（南にドア 1 枚）なら部屋の回転と同じ。食い違うのは普通の部屋で代用したときで、そのときは後で追えるよう知らせる。
                int rotation = faceDoor ? room.StairRotation() : room.Rotation;
                if (isStair)
                {
                    rotation = room.StairRotation();
                    if (rotation != room.Rotation)
                    {
                        Debug.LogWarning($"{label}: {room} の階段を部屋の回転 {room.Rotation} でなくドアの向き {rotation} に合わせた（seed {layout.Seed}）", this);
                    }
                }
                // 店は部屋（2x2 など）の真ん中に置く。階段・目印は FeatureCell の真ん中。
                Vector3 at = faceDoor ? RoomCenter(room) : CellCenter(room.FeatureCell);
                marker.transform.SetLocalPositionAndRotation(at, Quaternion.Euler(0f, 90f * rotation, 0f));

                if (marker.TryGetComponent(out FloorFeature feature))
                {
                    featureAt[room.FeatureCell] = feature;
                    if (feature.replacesRoomFloor) RemoveRoomFloor(room, roomObjects);
                }
                return marker;
            }
        }

        private static GameObject ShopPrefab(FloorConfig config, DungeonShopKind kind)
        {
            switch (kind)
            {
                case DungeonShopKind.WeaponShop: return config.weaponShopPrefab;
                case DungeonShopKind.Bank: return config.bankPrefab;
                default: return config.gachaPrefab;
            }
        }

        /// <summary>
        /// 部屋ごとに置き物（松明・柱・机と椅子・小物・木箱・宝箱）を置く。どこに何を置くかは RoomPropPlanner が決め、
        /// 部屋ごとの乱数（階のシードと部屋の番号）を使うので、同じシードなら同じになる。プレハブは config.propSet から選ぶ。
        /// NavMesh を焼く前（Built の前）に置くので、机や柱の当たりは焼き込まれる。壊せる箱は自分で焼き込みから外れ、道を NavMeshObstacle で切る。
        /// </summary>
        private void BuildProps(FloorLayout layout, FloorOccupancy occupancy, FloorConfig config, Transform parent)
        {
            var set = config.propSet;
            if (set == null) return;

            var mood = config.mood.IsUnset ? FloorMood.Default : config.mood;
            var settings = new RoomPropSettings
            {
                CellSize = cellSize,
                CratesPerCell = config.cratesPerCell * Mathf.Max(0f, BoxSpawnMultiplier),
                ChestChance = Mathf.Min(1f, config.chestChance * Mathf.Max(0f, BoxSpawnMultiplier)),
                BossFloor = config.layoutShape == FloorLayoutShape.Boss,
                BossArenaId = BossFloorLayout.ArenaId,
            };
            set.FillSizes(settings);

            RoomEdgeKind EdgeAt(GridPos cell, Direction dir)
            {
                var kind = occupancy.BoundaryAt(cell, dir);
                if (kind == BoundaryKind.Door) return RoomEdgeKind.Door;
                return windowEdges.Contains((cell, dir)) ? RoomEdgeKind.Window : RoomEdgeKind.Wall;
            }

            foreach (var room in layout.Rooms)
            {
                var random = new System.Random(RoomEnemyRoller.RoomSeed(layout.Seed, room.Index, RoomPropPlanner.PropSalt));
                var group = NewGroup(parent, $"Room{room.Index}");
                foreach (var placement in RoomPropPlanner.PlanRoom(room, EdgeAt, settings, random))
                {
                    var prefab = set.Pick(placement.Kind, placement.Variant);
                    if (prefab == null) continue;
                    var prop = Instantiate(prefab, group);
                    prop.name = $"{prefab.name}_Room{room.Index}";
                    prop.transform.SetLocalPositionAndRotation(
                        new Vector3(placement.X, placement.Y, placement.Z), Quaternion.Euler(0f, placement.Yaw, 0f));
                    // 松明・ろうそくの光に、層の光の色・強さ・揺れを入れる。
                    foreach (var flame in prop.GetComponentsInChildren<FlickerLight>(true))
                        flame.Apply(mood.torchColor, mood.torchIntensity, mood.torchRange, mood.flicker);
                    // 柱は天井まで届くよう、階の壁の高さに合わせて縦に伸ばす。
                    if (placement.Kind == RoomPropKind.Pillar && set.pillarHeight > 0f)
                        prop.transform.localScale = Vector3.Scale(prop.transform.localScale, new Vector3(1f, wallHeight / set.pillarHeight, 1f));
                }
            }
        }

        private static RoomInstance RoomAtCell(FloorLayout layout, GridPos cell)
        {
            foreach (var room in layout.Rooms)
            {
                if (room.Bounds.Contains(cell)) return room;
            }
            return null;
        }

        /// <summary>
        /// 部屋の Prefab の床（子の Floor）を消す。床は部屋全体で 1 枚なので、消してよいのは 1 セルの部屋だけ。
        /// それより大きい部屋では床を残す（穴は開かないが、階段は使える）。
        /// </summary>
        private void RemoveRoomFloor(RoomInstance room, Dictionary<int, GameObject> roomObjects)
        {
            if (!roomObjects.TryGetValue(room.Index, out var instance)) return;
            if (room.Bounds.Width != 1 || room.Bounds.Height != 1)
            {
                Debug.LogWarning($"部屋 {room.Index} は 1 セルでないので、床を階段の床に置き換えなかった", this);
                return;
            }

            var floor = instance.transform.Find("Floor");
            if (floor == null) return;
            // Destroy はフレームの終わりまで残るので、同じフレームの NavMesh の焼きに拾われないよう先に止める。
            floor.gameObject.SetActive(false);
            if (Application.isPlaying) Destroy(floor.gameObject);
            else DestroyImmediate(floor.gameObject);
        }

        /// <summary>
        /// 階の入口（入口の部屋。割り当たらなければ先頭の部屋）にパーティーのスポーン地点を置く。SpawnAtExit なら出口の部屋に。
        /// その部屋の階段が子に SpawnPoint を持っていれば、その位置と向き（階段の途中で、上り下りしてきた向き）。
        /// 無ければ、壁の真ん中のドアに掛からないセルの隅。
        /// </summary>
        private void PlaceSpawnPoint(FloorLayout layout, Transform parent)
        {
            bool atExit = SpawnAtExit && layout.ExitRoom >= 0;
            var room = layout.RoomAt(atExit ? layout.ExitRoom : layout.EntranceRoom >= 0 ? layout.EntranceRoom : 0);
            if (room == null) return;

            var spawn = new GameObject("PlayerSpawn");
            spawn.transform.SetParent(parent, false);
            var stair = atExit ? ExitStair : EntranceStair;
            var at = stair != null ? stair.transform.Find("SpawnPoint") : null;
            if (at != null) spawn.transform.SetPositionAndRotation(at.position, at.rotation);
            else spawn.transform.localPosition = CellCenter(room.FeatureCell) + new Vector3(cellSize * 0.38f, 0.05f, cellSize * 0.38f);
            spawn.AddComponent<PlayerSpawnPoint>();
        }

        /// <summary>1 セルの一辺（メートル）。最後に Build したときの FloorConfig の値。</summary>
        public float CellSize => cellSize;

        /// <summary>ワールド座標が乗っているセル。生成物はこの GameObject のローカル空間に並べているので、そこへ戻して割る。</summary>
        public GridPos WorldToCell(Vector3 worldPosition)
        {
            var local = transform.InverseTransformPoint(worldPosition);
            return new GridPos(Mathf.FloorToInt(local.x / cellSize), Mathf.FloorToInt(local.z / cellSize));
        }

        public Vector3 CellCenter(GridPos cell) =>
            new Vector3((cell.X + 0.5f) * cellSize, 0f, (cell.Y + 0.5f) * cellSize);

        /// <summary>部屋の床の真ん中（幅・奥行きが偶数のセル数ならセルの角）。</summary>
        public Vector3 RoomCenter(RoomInstance room) =>
            new Vector3((room.Bounds.X + room.Bounds.Width * 0.5f) * cellSize, 0f, (room.Bounds.Y + room.Bounds.Height * 0.5f) * cellSize);

        /// <summary>cell と dir 側の隣セルが接する境界の中点。</summary>
        public Vector3 BoundaryCenter(GridPos cell, Direction dir)
        {
            var center = CellCenter(cell);
            var step = dir.Offset();
            return center + new Vector3(step.X, 0f, step.Y) * (cellSize * 0.5f);
        }

        /// <summary>Enter Play Mode でドメインを読み直さない設定でも、前の再生の倍率を持ち越さない。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => BoxSpawnMultiplier = 1f;
    }
}

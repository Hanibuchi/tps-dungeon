using System;
using System.Collections.Generic;
using TpsDungeon.Map.Authoring;
using TpsDungeon.Map.Data;
using TpsDungeon.Map.Generation;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Random = System.Random;

namespace TpsDungeon.Party.Editor
{
    /// <summary>
    /// 地上のダンジョン（[Surface]/Castle）の、上へ行くほど太くそびえる塔。塔のオブジェクト（土台・大門・門構え・旗・段の Tower_L{n}）はシーンに置いてあるものが正で、ここでは置き直さない。
    /// - 段のメッシュ（<see cref="MeshFolder"/>/Tower_L{n}.asset）は、ダンジョンの道順（DungeonRoute）の層の階を 1 階ずつ重ねた形で、各階の高さは FloorConfig.elevation から決まる。
    ///   階の高さを変えたら、メッシュの中身だけを差し替える（<see cref="UpdateStoreyMeshes"/>。Floors.csv の取り込みから呼ぶ）。シーンのオブジェクトと素材には触らない。
    ///   各階は中と同じ生成器（FloorLayoutGenerator・BossFloorLayout）で部屋の並びを作り、部屋の四角をその階の足元へ縮めて押し出す。部屋の外向きの面に窓、てっぺんに小塔と尖り屋根。
    /// - 塔のまわりのもや（<see cref="MistBuilder"/>）と地上の地図（<see cref="SurfaceMapCapture"/>）が、塔の足元の大きさ（<see cref="FootAtHeight"/>）を使う。
    /// </summary>
    public static class SurfaceTower
    {
        private const string MaterialsFolder = "Assets/_Project/Materials/Placeholder";
        private const string MeshFolder = "Assets/_Project/Scenes/Surface";
        private const string RoutePath = "Assets/_Project/Settings/Map/DungeonRoute.asset";
        private const string RoofMaterialPath = "Assets/ThirdParty/Material/YughuesFreePavementsMaterials/Materials/M_YFPM_OrientalFan.mat";
        private const string StoneMaterialPath = "Assets/ThirdParty/Material/YughuesFreePavementsMaterials/Materials/M_YFPM_JaggedSquare.mat";
        private const int Seed = 20261018;

        // 土台（広場の北の端に正面が来る）。シーンの [Surface]/Castle/Base の寸法と同じ。
        private const float Front = 30f;
        private const float BaseWidth = 62f;
        private const float BaseDepth = 30f;
        private const float BaseHeight = 14f;

        // 一番上の階の足元。土台からここへ向かって広げる。
        private const float TopWidth = 136f;
        private const float TopDepth = 82f;
        private const float TopOverhang = 14f; // 広場の側へのせり出し
        // 広がり方。1 より大きいと上の方で急に広がる（ラッパの形）。
        private const float Flare = 1.35f;
        // 窓。中の階の窓付きの壁（幅 5 m・高さ 5 m に、幅 25 %・高さ 60〜80 % の穴）と同じ寸法で、壁 1 枚分（5 m）ごとに 1 つ。
        private const float WindowCell = 5f;
        private const float WindowWidth = 1.25f;
        private const float WindowSill = 3f;
        private const float WindowTop = 4f;
        // 窓の枠の太さと、面からの出っ張り（窓台はこの倍出す）。中の階の窓の枠と同じ。
        private const float FrameWidth = 0.14f;
        private const float FrameDepth = 0.1f;

        // 一番上の層の上にどれだけ積むか（elevation の差が取れないので）。
        private const float TopLayerHeight = 30f;

        /// <summary>
        /// 段のメッシュ（Tower_L{n}.asset）の中身を、今の道順と各層の高さで作り直す（GUID は保つので、シーンと死後の場所の逆さの塔にそのまま効く）。
        /// まだ無い層のメッシュは作らず、素材の数が変わる層は書かない（シーンの段の素材とずれるので）。何をしたかを返す。
        /// </summary>
        internal static string UpdateStoreyMeshes()
        {
            var route = AssetDatabase.LoadAssetAtPath<DungeonRoute>(RoutePath);
            if (route == null || route.Layers.Count == 0) return $"{RoutePath} が無いので、塔のメッシュは差し替えなかった。";

            var materials = new Materials();
            var random = new Random(Seed);
            List<Storey> storeys = PlanStoreys(route, materials);
            int total = storeys.Count;
            if (total == 0) return "塔の階が 1 つも作れなかったので、塔のメッシュは差し替えなかった。";

            int done = 0;
            var updated = new List<string>();
            var skipped = new List<string>();
            for (int layer = 0; layer < route.Layers.Count; layer++)
            {
                var builder = new MeshBuilder();
                Rect previous = done == 0 ? BaseFoot() : Foot(done - 1, total);
                if (done < total) Corbel(builder, materials.Foundation, previous, Foot(done, total), storeys[done].Bottom);
                foreach (Storey storey in storeys)
                {
                    if (storey.Layer != layer) continue;
                    BuildStorey(builder, materials, storey, Foot(done, total), random);
                    done++;
                }
                if (layer == route.Layers.Count - 1)
                {
                    Storey last = storeys[total - 1];
                    BuildCrown(builder, materials, Foot(total - 1, total), last.Bottom + last.Height, random);
                }

                string name = $"Tower_L{layer + 1}";
                string problem = builder.WriteInto($"{MeshFolder}/{name}.asset", name);
                if (problem == null) updated.Add(name);
                else skipped.Add($"{name}（{problem}）");
            }
            AssetDatabase.SaveAssets();

            Storey top = storeys[total - 1];
            string result = updated.Count > 0
                ? $"塔の段のメッシュを差し替えた（{string.Join("・", updated)}、高さ {top.Bottom + top.Height:0} m）。"
                : "塔の段のメッシュは 1 つも差し替えなかった。";
            if (skipped.Count > 0) result += $" 差し替えなかった: {string.Join("・", skipped)}。";
            return result;
        }

        // --- 段の割り付け ---

        /// <summary>塔の 1 階分。どの層か、下端の高さと高さ、部屋の並び、壁の素材。</summary>
        private sealed class Storey
        {
            public int Layer;
            public float Bottom;
            public float Height;
            public FloorLayout Layout;
            public Material Wall;
        }

        /// <summary>
        /// 層ごとに、ランダムな階 × randomFloorCount とボス階を下から並べる。層の段の下端は elevation の少し下（1 層目は土台の上）、
        /// 上端は次の層の段の下端で、層の中の階は高さを等分する。
        /// </summary>
        private static List<Storey> PlanStoreys(DungeonRoute route, Materials m)
        {
            var result = new List<Storey>();
            int count = route.Layers.Count;
            var bottoms = new float[count + 1];
            for (int i = 0; i < count; i++)
            {
                FloorConfig config = route.Layers[i].randomConfig;
                float elevation = config != null ? config.elevation : 20f + 30f * i;
                bottoms[i] = i == 0 ? BaseHeight : Mathf.Max(bottoms[i - 1] + 12f, elevation - 6f);
            }
            bottoms[count] = bottoms[count - 1] + TopLayerHeight;

            for (int i = 0; i < count; i++)
            {
                DungeonRoute.Layer layer = route.Layers[i];
                var layouts = new List<FloorLayout>();
                for (int f = 0; f < Mathf.Max(0, layer.randomFloorCount); f++)
                {
                    FloorLayout layout = TryLayout(layer.randomConfig, false, Seed + i * 101 + f);
                    if (layout != null) layouts.Add(layout);
                }
                if (layer.HasBoss)
                {
                    FloorLayout layout = TryLayout(layer.bossConfig, true, Seed + i * 101 + 50);
                    if (layout != null) layouts.Add(layout);
                }
                if (layouts.Count == 0) continue;

                Material wall = layer.randomConfig != null && layer.randomConfig.theme != null && layer.randomConfig.theme.wall != null
                    ? layer.randomConfig.theme.wall
                    : m.Foundation;
                float height = (bottoms[i + 1] - bottoms[i]) / layouts.Count;
                for (int f = 0; f < layouts.Count; f++)
                {
                    result.Add(new Storey { Layer = i, Bottom = bottoms[i] + height * f, Height = height, Layout = layouts[f], Wall = wall });
                }
            }
            return result;
        }

        private static FloorLayout TryLayout(FloorConfig config, bool boss, int seed)
        {
            if (config == null) return null;
            try
            {
                return boss
                    ? config.GenerateBossLayout(seed)
                    : FloorLayoutGenerator.Generate(config.BuildParams(), seed);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"{config.name} の部屋の並びを作れなかったので、その階は飛ばした: {e.Message}");
                return null;
            }
        }

        /// <summary>土台の上面の四角（x と z）。</summary>
        internal static Rect BaseFoot() => Rect.MinMaxRect(-BaseWidth * 0.5f, Front, BaseWidth * 0.5f, Front + BaseDepth);

        /// <summary>index 階目（全 total 階のうち）の足元の四角。土台から一番上へ、上ほど急に広げる。</summary>
        private static Rect Foot(int index, int total) => FootAt((index + 1f) / total);

        /// <summary>高さ height（メートル）の塔の足元のだいたいの四角。塔のまわりのもや（MistBuilder）が塔の面に沿わせるのに使う。</summary>
        internal static Rect FootAtHeight(float height)
        {
            float top = TopHeight();
            return height <= BaseHeight ? BaseFoot() : FootAt(Mathf.Clamp01((height - BaseHeight) / (top - BaseHeight)));
        }

        /// <summary>塔の屋上のだいたいの高さ（一番上の層の段の上端）。道順が無ければ今の高さ。</summary>
        internal static float TopHeight()
        {
            var route = AssetDatabase.LoadAssetAtPath<DungeonRoute>(RoutePath);
            FloorConfig last = route != null && route.Layers.Count > 0 ? route.Layers[route.Layers.Count - 1].randomConfig : null;
            return last != null ? last.elevation - 6f + TopLayerHeight : 174f;
        }

        /// <summary>土台の上から屋上まで 0〜1 の fraction の所の足元の四角。上ほど急に広げる。</summary>
        private static Rect FootAt(float fraction)
        {
            float t = Mathf.Pow(fraction, Flare);
            float width = Mathf.Lerp(BaseWidth + 4f, TopWidth, t);
            float depth = Mathf.Lerp(BaseDepth + 4f, TopDepth, t);
            float front = Front - Mathf.Lerp(1.5f, TopOverhang, t);
            return Rect.MinMaxRect(-width * 0.5f, front, width * 0.5f, front + depth);
        }

        // --- 1 階分 ---

        /// <summary>
        /// 1 階分。床の板と中の芯の箱を置き、部屋の並びを足元の四角へ縮めて部屋ごとに押し出す。
        /// 並びは階ごとに裏返して向きを散らす。外周に接する部屋の辺は外へ出したり引っ込めたりして輪郭をギザギザにする。
        /// </summary>
        private static void BuildStorey(MeshBuilder b, Materials m, Storey storey, Rect foot, Random random)
        {
            float y = storey.Bottom;
            float h = storey.Height;

            // 床の板（階の境目の横の線）と、部屋の隙間から見える芯。
            b.Box(m.Trim, Center(foot, y + 0.3f), new Vector3(foot.width * 0.8f, 0.6f, foot.height * 0.8f));
            b.Box(storey.Wall, Center(foot, y + h * 0.5f), new Vector3(foot.width * 0.7f, h, foot.height * 0.7f));

            FloorLayout layout = storey.Layout;
            GridRect all = layout.RoomsBounds;
            bool flipX = random.NextDouble() < 0.5;
            bool flipZ = random.NextDouble() < 0.5;
            foreach (RoomInstance room in layout.Rooms)
            {
                GridRect r = room.Bounds;
                float u0 = (float)(r.X - all.X) / all.Width;
                float u1 = (float)(r.X + r.Width - all.X) / all.Width;
                float v0 = (float)(r.Y - all.Y) / all.Height;
                float v1 = (float)(r.Y + r.Height - all.Y) / all.Height;
                if (flipX) (u0, u1) = (1f - u1, 1f - u0);
                if (flipZ) (v0, v1) = (1f - v1, 1f - v0);

                float xMin = Mathf.Lerp(foot.xMin, foot.xMax, u0);
                float xMax = Mathf.Lerp(foot.xMin, foot.xMax, u1);
                float zMin = Mathf.Lerp(foot.yMin, foot.yMax, v0);
                float zMax = Mathf.Lerp(foot.yMin, foot.yMax, v1);

                // 中の部屋の並びは隙間が多いので、部屋を真ん中から少し膨らませて埋める。
                float grow = 0.12f * Mathf.Max(xMax - xMin, zMax - zMin);
                xMin -= grow; xMax += grow; zMin -= grow; zMax += grow;

                // 外周の辺は出し入れして輪郭をギザギザにする。
                xMin = u0 <= 0.001f ? xMin - Range(random, -1.5f, 3f) : xMin;
                xMax = u1 >= 0.999f ? xMax + Range(random, -1.5f, 3f) : xMax;
                zMin = v0 <= 0.001f ? zMin - Range(random, -1.5f, 2f) : zMin;
                zMax = v1 >= 0.999f ? zMax + Range(random, -1.5f, 3f) : zMax;
                if (xMax - xMin < 2f || zMax - zMin < 2f) continue;

                // たまに 1 階分より高く（上の階を突き抜ける）、たまに低くする。
                double roll = random.NextDouble();
                float roomHeight = roll < 0.12 ? h * 1.6f : roll < 0.3 ? h * 0.75f : h - 0.5f;
                var rect = Rect.MinMaxRect(xMin, zMin, xMax, zMax);
                float bottom = y + 0.6f;
                b.Box(storey.Wall, Center(rect, bottom + roomHeight * 0.5f), new Vector3(rect.width, roomHeight, rect.height));
                // 部屋の上の縁。
                b.Box(m.Trim, Center(rect, bottom + roomHeight - 0.2f), new Vector3(rect.width + 0.5f, 0.4f, rect.height + 0.5f));
                if (roomHeight < h && random.NextDouble() < 0.4) Battlements(b, m, rect, bottom + roomHeight);

                RoomWindows(b, m, rect, bottom, roomHeight, foot, random);
            }
        }

        /// <summary>部屋の 4 面のうち、芯の外に出ている面に窓を並べる。</summary>
        private static void RoomWindows(MeshBuilder b, Materials m, Rect rect, float bottom, float height, Rect foot, Random random)
        {
            Rect core = Shrink(foot, 0.15f);
            var faces = new (Vector3 normal, Vector3 along, float plane, float from, float to, bool outside)[]
            {
                (Vector3.back, Vector3.right, rect.yMin, rect.xMin, rect.xMax, rect.yMin < core.yMin),
                (Vector3.forward, Vector3.left, rect.yMax, rect.xMin, rect.xMax, rect.yMax > core.yMax),
                (Vector3.left, Vector3.forward, rect.xMin, rect.yMin, rect.yMax, rect.xMin < core.xMin),
                (Vector3.right, Vector3.back, rect.xMax, rect.yMin, rect.yMax, rect.xMax > core.xMax),
            };
            foreach (var face in faces)
            {
                if (!face.outside) continue;
                float span = face.to - face.from;
                int columns = Mathf.FloorToInt(span / WindowCell);
                if (columns <= 0) continue;
                float step = span / columns;
                for (int row = 0; ; row++)
                {
                    float y = bottom + row * WindowCell + (WindowSill + WindowTop) * 0.5f;
                    if (y + (WindowTop - WindowSill) * 0.5f + 0.4f > bottom + height) break;
                    for (int c = 0; c < columns; c++)
                    {
                        if (random.NextDouble() > 0.6) continue;
                        float along = face.from + step * (c + 0.5f);
                        Vector3 at = face.normal.x != 0f ? new Vector3(face.plane, y, along) : new Vector3(along, y, face.plane);
                        Window(b, m, at, face.normal, face.along);
                    }
                }
            }
        }

        /// <summary>
        /// 面の上の点 at（窓の真ん中）に、外向き normal の窓を付ける。
        /// 形は中の階の窓（PlaceholderMapAssetGenerator の窓付きの壁）に揃え、幅 5 m・高さ 5 m の壁の真ん中の上寄りに開いた横長の穴に、扉と同じ木の枠と窓台を付ける。
        /// </summary>
        private static void Window(MeshBuilder b, Materials m, Vector3 at, Vector3 normal, Vector3 along)
        {
            Vector3 x = Abs(along);
            Vector3 z = Abs(normal);
            float w = WindowWidth;
            float h = WindowTop - WindowSill;
            // 穴は面のすぐ前の薄い板。枠のほうが出ているので奥まって見える。
            b.Box(m.Dark, at + normal * 0.025f, x * w + Vector3.up * h + z * 0.05f);

            // 枠は穴のまわりに、面から FrameDepth だけ出す。穴の板の縁と面が重なってチラつかないよう、少し内側へ寄せて縁を枠の中に隠す。
            const float f = FrameWidth;
            const float inset = 0.02f;
            Vector3 face = at + normal * (FrameDepth * 0.5f);
            Vector3 jamb = x * f + Vector3.up * (h + f * 2f) + z * FrameDepth;
            b.Box(m.DoorLeaf, face + along * ((w + f) * 0.5f - inset), jamb);
            b.Box(m.DoorLeaf, face - along * ((w + f) * 0.5f - inset), jamb);
            // 上の横木は左右と前の面が重ならないよう少し薄く。
            b.Box(m.DoorLeaf, face + Vector3.up * ((h + f) * 0.5f - inset) - normal * 0.005f, x * (w + f * 2f) + Vector3.up * f + z * (FrameDepth - 0.01f));
            b.Box(m.DoorLeaf, at + normal * FrameDepth + Vector3.down * ((h + f) * 0.5f - inset), x * (w + f * 2f + 0.2f) + Vector3.up * f + z * (FrameDepth * 2f));
        }

        /// <summary>屋上の縁に胸壁（間をあけた小さな箱）を並べる。</summary>
        private static void Battlements(MeshBuilder b, Materials m, Rect rect, float top)
        {
            const float merlon = 1.1f;
            const float gap = 1.1f;
            for (float x = rect.xMin + merlon * 0.5f; x <= rect.xMax - merlon * 0.5f; x += merlon + gap)
            {
                b.Box(m.Trim, new Vector3(x, top + 0.5f, rect.yMin + 0.3f), new Vector3(merlon, 1f, 0.6f));
                b.Box(m.Trim, new Vector3(x, top + 0.5f, rect.yMax - 0.3f), new Vector3(merlon, 1f, 0.6f));
            }
            for (float z = rect.yMin + merlon * 1.5f; z <= rect.yMax - merlon * 1.5f; z += merlon + gap)
            {
                b.Box(m.Trim, new Vector3(rect.xMin + 0.3f, top + 0.5f, z), new Vector3(0.6f, 1f, merlon));
                b.Box(m.Trim, new Vector3(rect.xMax - 0.3f, top + 0.5f, z), new Vector3(0.6f, 1f, merlon));
            }
        }

        /// <summary>層の境目の持ち送り。下の階の足元 below から上の階の足元 above へ、下が細い段々を 4 段重ねる。</summary>
        private static void Corbel(MeshBuilder b, Material trim, Rect below, Rect above, float top)
        {
            const int steps = 4;
            const float stepHeight = 1.1f;
            for (int i = 0; i < steps; i++)
            {
                float t = 1f - (float)i / steps;
                var rect = Rect.MinMaxRect(
                    Mathf.Lerp(below.xMin, above.xMin, t) - 0.4f, Mathf.Lerp(below.yMin, above.yMin, t) - 0.4f,
                    Mathf.Lerp(below.xMax, above.xMax, t) + 0.4f, Mathf.Lerp(below.yMax, above.yMax, t) + 0.4f);
                b.Box(trim, Center(rect, top - stepHeight * (i + 0.5f)), new Vector3(rect.width, stepHeight, rect.height));
            }
        }

        // --- てっぺん ---

        /// <summary>一番上の屋上。屋根の板、真ん中の天守と尖り屋根、四隅と散らばった小塔。</summary>
        private static void BuildCrown(MeshBuilder b, Materials m, Rect foot, float top, Random random)
        {
            b.Box(m.Trim, Center(foot, top + 0.4f), new Vector3(foot.width * 0.95f, 0.8f, foot.height * 0.95f));
            float roof = top + 0.8f;

            // 天守。
            var keep = Rect.MinMaxRect(-14f, foot.center.y - 12f, 14f, foot.center.y + 12f);
            Turret(b, m, keep, roof, 26f, 30f, random);
            var upper = Shrink(keep, 0.25f);
            Turret(b, m, upper, roof + 26f, 12f, 22f, random);

            // 四隅の小塔は下の階まで垂らし、下を段々に細くして壁から生えているように見せる。
            const float corner = 11f;
            foreach (var (x, z) in new[] { (foot.xMin + 2f, foot.yMin + 2f), (foot.xMax - 2f, foot.yMin + 2f), (foot.xMin + 2f, foot.yMax - 2f), (foot.xMax - 2f, foot.yMax - 2f) })
            {
                var rect = Rect.MinMaxRect(x - corner * 0.5f, z - corner * 0.5f, x + corner * 0.5f, z + corner * 0.5f);
                float bottom = roof - 22f;
                Turret(b, m, rect, bottom, 22f + Range(random, 0f, 10f), corner * 1.4f, random);
                for (int i = 1; i <= 4; i++)
                {
                    Rect step = Shrink(rect, 0.1f * i);
                    b.Box(m.Foundation, Center(step, bottom - 1.2f * (i - 0.5f)), new Vector3(step.width, 1.2f, step.height));
                }
            }

            // 屋上に散らばる小塔。
            int placed = 0;
            for (int tries = 0; tries < 200 && placed < 9; tries++)
            {
                float size = Range(random, 5f, 9f);
                float x = Range(random, foot.xMin + size, foot.xMax - size);
                float z = Range(random, foot.yMin + size, foot.yMax - size);
                if (Mathf.Abs(x) < 20f && Mathf.Abs(z - foot.center.y) < 18f) continue; // 天守のまわり
                if (Mathf.Abs(x) > foot.width * 0.5f - corner && (z < foot.yMin + corner * 1.5f || z > foot.yMax - corner * 1.5f)) continue;
                var rect = Rect.MinMaxRect(x - size * 0.5f, z - size * 0.5f, x + size * 0.5f, z + size * 0.5f);
                Turret(b, m, rect, roof, Range(random, 6f, 18f), size * Range(random, 1.1f, 1.8f), random);
                placed++;
            }
        }

        /// <summary>四角い塔（壁・窓・上の縁）と、その上の四角錐の屋根。</summary>
        private static void Turret(MeshBuilder b, Materials m, Rect rect, float bottom, float height, float roofHeight, Random random)
        {
            b.Box(m.Foundation, Center(rect, bottom + height * 0.5f), new Vector3(rect.width, height, rect.height));
            b.Box(m.Trim, Center(rect, bottom + height - 0.3f), new Vector3(rect.width + 1f, 0.6f, rect.height + 1f));
            RoomWindows(b, m, rect, bottom, height, Rect.MinMaxRect(rect.center.x, rect.center.y, rect.center.x, rect.center.y), random);
            b.Pyramid(m.Roof, Center(rect, bottom + height), rect.width + 1.2f, rect.height + 1.2f, roofHeight);
        }

        // --- 補助 ---

        private static Vector3 Center(Rect rect, float y) => new Vector3(rect.center.x, y, rect.center.y);

        private static Rect Shrink(Rect rect, float fraction)
        {
            float dx = rect.width * fraction;
            float dz = rect.height * fraction;
            return Rect.MinMaxRect(rect.xMin + dx, rect.yMin + dz, rect.xMax - dx, rect.yMax - dz);
        }

        private static Vector3 Abs(Vector3 v) => new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));

        private static float Range(Random random, float min, float max) => min + (float)random.NextDouble() * (max - min);

        /// <summary>塔に使う素材。</summary>
        private sealed class Materials
        {
            public readonly Material Foundation = Load(StoneMaterialPath) ?? Load($"{MaterialsFolder}/Placeholder_Wall.mat");
            public readonly Material Trim = Load($"{MaterialsFolder}/Placeholder_Wall.mat");
            public readonly Material Door = Load($"{MaterialsFolder}/Placeholder_Door.mat");
            public readonly Material DoorLeaf = Load($"{MaterialsFolder}/Placeholder_DoorLeaf.mat");
            public readonly Material Dark = Load($"{MaterialsFolder}/Placeholder_Void.mat") ?? Load($"{MaterialsFolder}/Placeholder_Ceiling.mat");
            public readonly Material Roof = Load(RoofMaterialPath) ?? Load($"{MaterialsFolder}/Placeholder_Door.mat");

            private static Material Load(string path) => AssetDatabase.LoadAssetAtPath<Material>(path);
        }

        /// <summary>箱と四角錐を素材ごとのサブメッシュへ溜めて、1 つのメッシュにする。UV は面ごとの平面投影で 1 m = 1（中の壁と同じ）。</summary>
        private sealed class MeshBuilder
        {
            private readonly List<Vector3> vertices = new List<Vector3>();
            private readonly List<Vector3> normals = new List<Vector3>();
            private readonly List<Vector2> uvs = new List<Vector2>();
            private readonly List<Material> materials = new List<Material>();
            private readonly List<List<int>> triangles = new List<List<int>>();

            public int Boxes { get; private set; }

            public void Box(Material material, Vector3 center, Vector3 size)
            {
                if (material == null) return;
                Vector3 e = size * 0.5f;
                List<int> list = Triangles(material);
                Quad(list, center, Vector3.right, e.x, Vector3.up, e.y, Vector3.back, e.z);
                Quad(list, center, Vector3.left, e.x, Vector3.up, e.y, Vector3.forward, e.z);
                Quad(list, center, Vector3.forward, e.z, Vector3.up, e.y, Vector3.right, e.x);
                Quad(list, center, Vector3.back, e.z, Vector3.up, e.y, Vector3.left, e.x);
                Quad(list, center, Vector3.right, e.x, Vector3.forward, e.z, Vector3.up, e.y);
                Quad(list, center, Vector3.right, e.x, Vector3.back, e.z, Vector3.down, e.y);
                Boxes++;
            }

            /// <summary>底面の中心 baseCenter・底の幅 width × 奥行き depth・高さ height の四角錐（底は塞がない）。</summary>
            public void Pyramid(Material material, Vector3 baseCenter, float width, float depth, float height)
            {
                if (material == null) return;
                List<int> list = Triangles(material);
                Vector3 apex = baseCenter + Vector3.up * height;
                float x = width * 0.5f, z = depth * 0.5f;
                var corners = new[]
                {
                    baseCenter + new Vector3(-x, 0f, -z), baseCenter + new Vector3(x, 0f, -z),
                    baseCenter + new Vector3(x, 0f, z), baseCenter + new Vector3(-x, 0f, z),
                };
                for (int i = 0; i < 4; i++)
                {
                    Vector3 a = corners[i];
                    Vector3 c = corners[(i + 1) % 4];
                    Vector3 normal = Vector3.Cross(apex - a, c - a).normalized;
                    // 面の傾きに沿って UV を取る（屋根の模様が斜面に沿って並ぶ）。
                    Vector3 across = (c - a).normalized;
                    Vector3 up = Vector3.Cross(normal, across);
                    int s = vertices.Count;
                    foreach (Vector3 p in new[] { a, apex, c })
                    {
                        vertices.Add(p);
                        normals.Add(normal);
                        uvs.Add(new Vector2(Vector3.Dot(p, across), Vector3.Dot(p, up)));
                    }
                    list.Add(s);
                    list.Add(s + 1);
                    list.Add(s + 2);
                }
                Boxes++;
            }

            /// <summary>
            /// xy の面の凸な多角形 outline を、z = front から back（front &lt; back）まで押し出す。前の面は -Z、後ろの面は +Z を向く。
            /// UV は前後の面が (x, y)、側面が (辺に沿った長さ, z)。
            /// </summary>
            public void Extrude(Material material, IList<Vector2> outline, float front, float back)
            {
                if (material == null || outline.Count < 3) return;
                List<int> list = Triangles(material);
                var points = new List<Vector2>(outline);
                float area = 0f;
                for (int i = 0; i < points.Count; i++)
                {
                    Vector2 a = points[i], c = points[(i + 1) % points.Count];
                    area += a.x * c.y - c.x * a.y;
                }
                if (area < 0f) points.Reverse();

                // 前後の面（扇に割る）。反時計回りの (0, i, i+1) は +Z を向く。
                foreach (bool isFront in new[] { true, false })
                {
                    float z = isFront ? front : back;
                    Vector3 normal = isFront ? Vector3.back : Vector3.forward;
                    int s = vertices.Count;
                    foreach (Vector2 p in points)
                    {
                        vertices.Add(new Vector3(p.x, p.y, z));
                        normals.Add(normal);
                        uvs.Add(new Vector2(p.x, p.y));
                    }
                    for (int i = 1; i + 1 < points.Count; i++)
                    {
                        list.Add(s);
                        list.Add(s + (isFront ? i + 1 : i));
                        list.Add(s + (isFront ? i : i + 1));
                    }
                }

                // 側面。反時計回りの辺 a → b の外向きは (dy, -dx)。
                for (int i = 0; i < points.Count; i++)
                {
                    Vector2 a = points[i], c = points[(i + 1) % points.Count];
                    Vector2 edge = c - a;
                    if (edge.sqrMagnitude < 1e-8f) continue;
                    Vector3 normal = new Vector3(edge.y, -edge.x, 0f).normalized;
                    Vector2 dir = edge.normalized;
                    int s = vertices.Count;
                    foreach (Vector3 p in new[] { new Vector3(a.x, a.y, front), new Vector3(c.x, c.y, front), new Vector3(c.x, c.y, back), new Vector3(a.x, a.y, back) })
                    {
                        vertices.Add(p);
                        normals.Add(normal);
                        uvs.Add(new Vector2(p.x * dir.x + p.y * dir.y, p.z));
                    }
                    list.Add(s);
                    list.Add(s + 1);
                    list.Add(s + 2);
                    list.Add(s);
                    list.Add(s + 2);
                    list.Add(s + 3);
                }
                Boxes++;
            }

            /// <summary>中心から normal の向きに distance 離れた面。u・v は面の上の向き（v × u が表の向きになるよう渡す）。</summary>
            private void Quad(List<int> list, Vector3 center, Vector3 u, float uExtent, Vector3 v, float vExtent, Vector3 normal, float distance)
            {
                Vector3 c = center + normal * distance;
                int s = vertices.Count;
                Vector3 du = u * uExtent;
                Vector3 dv = v * vExtent;
                foreach (Vector3 p in new[] { c - du - dv, c - du + dv, c + du + dv, c + du - dv })
                {
                    vertices.Add(p);
                    normals.Add(normal);
                    uvs.Add(new Vector2(Vector3.Dot(p, u), Vector3.Dot(p, v)));
                }
                list.Add(s);
                list.Add(s + 1);
                list.Add(s + 2);
                list.Add(s);
                list.Add(s + 2);
                list.Add(s + 3);
            }

            private List<int> Triangles(Material material)
            {
                int index = materials.IndexOf(material);
                if (index >= 0) return triangles[index];
                materials.Add(material);
                triangles.Add(new List<int>());
                return triangles[triangles.Count - 1];
            }

            /// <summary>
            /// path のメッシュの中身を差し替える（GUID は保つ）。差し替えたら null、できなければわけを返す。
            /// サブメッシュの並びは素材の並びで、シーンの段のレンダラの素材と 1 つずつ対応している。数が変わるとシーンの素材とずれるので書かない
            /// （素材が読めない環境（ThirdParty の無いワークツリーなど）で同じ素材に落ちたときや、層のテーマの素材を変えたとき）。
            /// </summary>
            public string WriteInto(string path, string name)
            {
                var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
                if (mesh == null) return "メッシュもシーンの段も無い。層を足したら塔に段を手で足すこと";
                if (mesh.subMeshCount != triangles.Count)
                    return $"素材の数が {mesh.subMeshCount} から {triangles.Count} に変わり、シーンの段の素材とずれるので書かなかった。素材が読めるか確かめること";
                mesh.Clear();
                mesh.name = name;
                mesh.indexFormat = IndexFormat.UInt32;
                mesh.SetVertices(vertices);
                mesh.SetNormals(normals);
                mesh.SetUVs(0, uvs);
                mesh.subMeshCount = triangles.Count;
                for (int i = 0; i < triangles.Count; i++) mesh.SetTriangles(triangles[i], i);
                mesh.RecalculateBounds();
                mesh.RecalculateTangents();
                // 圧縮しないとテキストのアセットが層ごとに数 MB になる。
                MeshUtility.SetMeshCompression(mesh, ModelImporterMeshCompression.Medium);
                EditorUtility.SetDirty(mesh);
                return null;
            }
        }
    }
}

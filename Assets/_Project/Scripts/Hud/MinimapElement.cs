using System.Collections.Generic;
using TpsDungeon.Map.Data;
using TpsDungeon.Map.Generation;
using TpsDungeon.Map.Runtime;
using UnityEngine;
using UnityEngine.UIElements;

namespace TpsDungeon.Hud
{
    /// <summary>
    /// 入った部屋だけを俯瞰で描く小さな地図。ふだんは北（ワールド +Z）が上で、プレイヤーを中心に据える。<see cref="SetViewRotation"/> でカメラの向きを上にできる。
    /// 部屋・ドア・プレイヤーの向きを Painter2D で描く。階の印（上り・下り階段・ショップ・ボス部屋・ショートカットの井戸）は、地上の印と同じ金縁の丸い札に記号を描く（井戸は層のローマ数字）。
    /// 地上では、真上から撮った地上の絵（<see cref="SurfaceMapSource"/>）を下に敷き、城の土台と、ダンジョンの入口・武器屋・銀行・解放したショートカット（層のローマ数字）の印を重ねる。
    /// 色と縮尺は USS のカスタムプロパティ（--map-*）で変えられる。--map-fit-surface を 1 にすると、地上では地上全体を収めて描く。--map-show-names を 1 にすると、建物・入口の印の下に名前を出す（どちらも大きな地図）。
    /// 描くのは子の要素（下から 絵・図形・番号）。この要素自身は何も描かない。
    /// </summary>
    [UxmlElement]
    public partial class MinimapElement : VisualElement
    {
        private static readonly CustomStyleProperty<Color> RoomColorProperty = new CustomStyleProperty<Color>("--map-room");
        private static readonly CustomStyleProperty<Color> CurrentRoomColorProperty = new CustomStyleProperty<Color>("--map-room-current");
        private static readonly CustomStyleProperty<Color> RoomEdgeColorProperty = new CustomStyleProperty<Color>("--map-room-edge");
        private static readonly CustomStyleProperty<Color> DoorColorProperty = new CustomStyleProperty<Color>("--map-door");
        private static readonly CustomStyleProperty<Color> FeatureColorProperty = new CustomStyleProperty<Color>("--map-feature");
        private static readonly CustomStyleProperty<Color> PlayerColorProperty = new CustomStyleProperty<Color>("--map-player");
        private static readonly CustomStyleProperty<float> PixelsPerCellProperty = new CustomStyleProperty<float>("--map-pixels-per-cell");
        private static readonly CustomStyleProperty<Color> CastleColorProperty = new CustomStyleProperty<Color>("--map-castle");
        private static readonly CustomStyleProperty<Color> ShortcutColorProperty = new CustomStyleProperty<Color>("--map-shortcut");
        private static readonly CustomStyleProperty<float> FitSurfaceProperty = new CustomStyleProperty<float>("--map-fit-surface");
        private static readonly CustomStyleProperty<float> ShowNamesProperty = new CustomStyleProperty<float>("--map-show-names");
        private static readonly CustomStyleProperty<Color> MarkerRimColorProperty = new CustomStyleProperty<Color>("--map-marker-rim");
        private static readonly CustomStyleProperty<Color> MarkerGlyphColorProperty = new CustomStyleProperty<Color>("--map-marker-glyph");

        /// <summary>地上の地図の 1 セルの大きさ（m）。階のセルと同じにして、縮尺を揃える。</summary>
        public const float SurfaceMetersPerCell = 5f;

        private Color roomColor = new Color32(74, 68, 60, 255);
        private Color currentRoomColor = new Color32(112, 102, 88, 255);
        private Color roomEdgeColor = new Color32(150, 141, 127, 255);
        private Color doorColor = new Color32(214, 158, 74, 255);
        private Color featureColor = new Color32(236, 228, 214, 255);
        private Color playerColor = new Color32(214, 158, 74, 255);
        private float pixelsPerCell = 32f;
        private Color castleColor = new Color32(52, 46, 40, 255);
        private Color shortcutColor = new Color32(120, 210, 230, 255);
        private bool fitSurface;
        private bool showNames;
        private Color markerRimColor = new Color32(212, 172, 96, 255);
        private Color markerGlyphColor = new Color32(240, 226, 196, 255);

        private readonly VisualElement rotor;
        private readonly VisualElement backdrop;
        private readonly VisualElement canvas;
        private readonly VisualElement marks;
        private readonly VisualElement labels;
        private readonly List<Label> labelPool = new List<Label>();

        private SurfaceMapSource surface;
        private readonly List<SurfaceMapSource.Marker> markers = new List<SurfaceMapSource.Marker>();

        private FloorExploration exploration;
        private int? layer;
        private Vector2 playerCell;
        private float playerYaw;
        private bool hasPlayer;
        private float viewRotation;

        public MinimapElement()
        {
            pickingMode = PickingMode.Ignore;
            // 絵と図形（部屋・扉・城・プレイヤーの三角）をまとめて回す入れ物（地図をカメラの向きに合わせるとき）。真ん中を軸に回す。
            // 印（丸い札と記号）と文字は回さず、置き場所だけ回して、いつも立てて描く（marks・labels）。
            rotor = new VisualElement { pickingMode = PickingMode.Ignore };
            rotor.AddToClassList("minimap__rotor");
            rotor.style.position = Position.Absolute;
            rotor.style.left = 0;
            rotor.style.top = 0;
            rotor.style.right = 0;
            rotor.style.bottom = 0;
            Add(rotor);
            backdrop = Layer(rotor, "minimap__backdrop");
            backdrop.style.display = DisplayStyle.None;
            canvas = Layer(rotor, "minimap__shapes");
            canvas.style.left = 0;
            canvas.style.top = 0;
            canvas.style.right = 0;
            canvas.style.bottom = 0;
            canvas.generateVisualContent += Draw;
            marks = Layer(this, "minimap__marks");
            marks.style.left = 0;
            marks.style.top = 0;
            marks.style.right = 0;
            marks.style.bottom = 0;
            marks.generateVisualContent += DrawMarks;
            labels = Layer(this, "minimap__labels");
            labels.style.left = 0;
            labels.style.top = 0;
            labels.style.right = 0;
            labels.style.bottom = 0;
            RegisterCallback<CustomStyleResolvedEvent>(OnCustomStyleResolved);
            RegisterCallback<GeometryChangedEvent>(_ => Repaint());
        }

        private static VisualElement Layer(VisualElement parent, string className)
        {
            var layer = new VisualElement { pickingMode = PickingMode.Ignore };
            layer.AddToClassList(className);
            layer.style.position = Position.Absolute;
            parent.Add(layer);
            return layer;
        }

        /// <summary>描き直す（図形も、地上の絵の位置と印の番号も）。</summary>
        public void Repaint()
        {
            canvas.MarkDirtyRepaint();
            marks.MarkDirtyRepaint();
            LayoutLabels();
        }

        /// <summary>地上の地図の元。null なら地上の絵を敷かない（階では null）。</summary>
        public void SetSurface(SurfaceMapSource value)
        {
            if (surface == value) return;
            surface = value;
            backdrop.style.backgroundImage = surface != null && surface.Image != null ? new StyleBackground(surface.Image) : new StyleBackground();
            backdrop.style.display = surface != null && surface.Image != null ? DisplayStyle.Flex : DisplayStyle.None;
            if (surface == null) markers.Clear();
            Repaint();
        }

        /// <summary>地上の地図に重ねる印（城の門・解放したショートカット）。</summary>
        public void SetMarkers(List<SurfaceMapSource.Marker> value)
        {
            markers.Clear();
            if (value != null) markers.AddRange(value);
            Repaint();
        }

        /// <summary>描くフロアと探索状況。null ならプレイヤーの印だけ描く。</summary>
        public void SetExploration(FloorExploration value)
        {
            if (exploration == value) return;
            exploration = value;
            Repaint();
        }

        /// <summary>今いる階の層（0 始まり）。階のショートカットの井戸の印に、層のローマ数字を出すのに使う。</summary>
        public void SetLayer(int? value)
        {
            if (layer == value) return;
            layer = value;
            Repaint();
        }

        /// <summary>
        /// プレイヤーの位置（セル単位の実数。セル (x,y) の中心は (x+0.5, y+0.5)）と向き（ワールドの Y 回転、度）。
        /// 見た目が変わらないほど小さな動きでは描き直さない。
        /// </summary>
        public void SetPlayer(Vector2 cell, float yawDegrees)
        {
            bool moved = !hasPlayer
                || (cell - playerCell).sqrMagnitude * pixelsPerCell * pixelsPerCell > 0.25f
                || Mathf.Abs(Mathf.DeltaAngle(yawDegrees, playerYaw)) > 1f;
            if (!moved) return;

            playerCell = cell;
            playerYaw = yawDegrees;
            hasPlayer = true;
            Repaint();
        }

        /// <summary>
        /// 画面の上に向ける向き（ワールドの Y 回転、度）。0 なら北（+Z）が上。カメラの向きを渡すと、カメラの前が常に上になる。
        /// 地図は表示の真ん中を軸に回す。印（札と記号）と文字（番号・名前）は、置き場所だけ回して立てたまま描く。
        /// </summary>
        public void SetViewRotation(float yawDegrees)
        {
            if (Mathf.Abs(Mathf.DeltaAngle(yawDegrees, viewRotation)) < 0.25f) return;
            viewRotation = yawDegrees;
            rotor.style.rotate = new Rotate(-viewRotation);
            marks.MarkDirtyRepaint();
            LayoutLabels();
        }

        /// <summary>回す入れ物（rotor）の中の点 p が、回したあと画面のどこに来るか。回す軸は入れ物の真ん中。</summary>
        private Vector2 Turned(Vector2 p)
        {
            if (Mathf.Approximately(viewRotation, 0f)) return p;
            return TurnAround(p, new Vector2(rotor.layout.width * 0.5f, rotor.layout.height * 0.5f), -viewRotation);
        }

        /// <summary>画面（y は下向き）で、点 p を pivot のまわりに degrees だけ時計回りに回す（style.rotate と同じ向き）。</summary>
        public static Vector2 TurnAround(Vector2 p, Vector2 pivot, float degrees)
        {
            float rad = degrees * Mathf.Deg2Rad;
            float cos = Mathf.Cos(rad), sin = Mathf.Sin(rad);
            var d = p - pivot;
            return pivot + new Vector2(d.x * cos - d.y * sin, d.x * sin + d.y * cos);
        }

        /// <summary>セル座標の印を、回したあとの画面の点にする。</summary>
        private Vector2 MarkAt(Vector2 center, Vector2 cell) => Turned(ToScreen(center, cell));

        public void ClearPlayer()
        {
            if (!hasPlayer) return;
            hasPlayer = false;
            Repaint();
        }

        private void OnCustomStyleResolved(CustomStyleResolvedEvent evt)
        {
            var custom = evt.customStyle;
            if (custom.TryGetValue(RoomColorProperty, out var c)) roomColor = c;
            if (custom.TryGetValue(CurrentRoomColorProperty, out c)) currentRoomColor = c;
            if (custom.TryGetValue(RoomEdgeColorProperty, out c)) roomEdgeColor = c;
            if (custom.TryGetValue(DoorColorProperty, out c)) doorColor = c;
            if (custom.TryGetValue(FeatureColorProperty, out c)) featureColor = c;
            if (custom.TryGetValue(PlayerColorProperty, out c)) playerColor = c;
            if (custom.TryGetValue(PixelsPerCellProperty, out var ppc) && ppc > 0f) pixelsPerCell = ppc;
            if (custom.TryGetValue(CastleColorProperty, out c)) castleColor = c;
            if (custom.TryGetValue(ShortcutColorProperty, out c)) shortcutColor = c;
            if (custom.TryGetValue(FitSurfaceProperty, out var fit)) fitSurface = fit > 0.5f;
            if (custom.TryGetValue(ShowNamesProperty, out var names)) showNames = names > 0.5f;
            if (custom.TryGetValue(MarkerRimColorProperty, out c)) markerRimColor = c;
            if (custom.TryGetValue(MarkerGlyphColorProperty, out c)) markerGlyphColor = c;
            Repaint();
        }

        private void Draw(MeshGenerationContext mgc)
        {
            var rect = contentRect;
            if (rect.width <= 0f || rect.height <= 0f) return;

            var painter = mgc.painter2D;
            var center = rect.center;

            if (exploration != null) DrawRooms(painter, center);
            if (surface != null) DrawSurface(painter, center);
            if (hasPlayer) DrawPlayer(painter, center);
        }

        /// <summary>印（階段・店・ボス・井戸、地上の建物と入口）。回さない層に、回したあとの場所へ立てて描く。</summary>
        private void DrawMarks(MeshGenerationContext mgc)
        {
            var rect = contentRect;
            if (rect.width <= 0f || rect.height <= 0f) return;

            var painter = mgc.painter2D;
            var center = rect.center;

            if (exploration != null) DrawFloorMarks(painter, center);
            if (surface != null) DrawSurfaceMarks(painter, center);
        }

        // ---- 地上 ----

        private static Vector2 WorldToCell(Vector2 world) => world / SurfaceMetersPerCell;

        private static Rect WorldToCell(Rect world) =>
            Rect.MinMaxRect(world.xMin / SurfaceMetersPerCell, world.yMin / SurfaceMetersPerCell, world.xMax / SurfaceMetersPerCell, world.yMax / SurfaceMetersPerCell);

        /// <summary>セルの矩形を画面の矩形にする（セルの Y は上向き、画面の y は下向き）。</summary>
        private Rect ToScreenRect(Vector2 center, Rect cells)
        {
            var min = ToScreen(center, new Vector2(cells.xMin, cells.yMin));
            var max = ToScreen(center, new Vector2(cells.xMax, cells.yMax));
            return Rect.MinMaxRect(min.x, max.y, max.x, min.y);
        }

        /// <summary>
        /// 地上の絵を写す範囲に合わせて置き、ショートカットの印にローマ数字、建物・入口の印の下に名前を並べる。
        /// 階では、入ったショートカットの部屋の井戸の印にローマ数字を出す。
        /// </summary>
        private void LayoutLabels()
        {
            var rect = contentRect;
            bool show = surface != null && surface.Image != null && rect.width > 0f;
            backdrop.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;

            int used = 0;
            if (exploration != null && layer.HasValue && rect.width > 0f && TryVisibleShortcut(out var well))
            {
                var p = MarkAt(rect.center, well);
                float r = BadgeRadius();
                var numeral = NextLabel(ref used, "minimap__marker-numeral");
                numeral.text = Roman(layer.Value + 1);
                Place(numeral, new Rect(p.x - r, p.y - r, r * 2f, r * 2f));
            }
            if (show)
            {
                var screen = ToScreenRect(rect.center, WorldToCell(surface.Area));
                backdrop.style.left = screen.xMin;
                backdrop.style.top = screen.yMin;
                backdrop.style.width = screen.width;
                backdrop.style.height = screen.height;

                foreach (var marker in markers)
                {
                    var p = MarkAt(rect.center, WorldToCell(marker.Position));
                    float r = BadgeRadius(marker.Kind);
                    if (marker.Kind == SurfaceMapSource.MarkerKind.Shortcut)
                    {
                        // 印の真ん中に層のローマ数字。
                        var numeral = NextLabel(ref used, "minimap__marker-numeral");
                        numeral.text = Roman(marker.Layer + 1);
                        Place(numeral, new Rect(p.x - r, p.y - r, r * 2f, r * 2f));
                    }
                    else if (showNames && !string.IsNullOrEmpty(marker.Label))
                    {
                        // 印のすぐ下に名前（大きな地図だけ）。
                        var name = NextLabel(ref used, "minimap__marker-name");
                        name.text = marker.Label;
                        Place(name, new Rect(p.x - 40f, p.y + r + 2f, 80f, 14f));
                    }
                }
            }
            for (int i = used; i < labelPool.Count; i++) labelPool[i].style.display = DisplayStyle.None;
        }

        private Label NextLabel(ref int used, string className)
        {
            if (used == labelPool.Count)
            {
                var created = new Label { pickingMode = PickingMode.Ignore };
                created.style.position = Position.Absolute;
                labels.Add(created);
                labelPool.Add(created);
            }
            var label = labelPool[used++];
            label.ClearClassList();
            label.AddToClassList(className);
            return label;
        }

        private static void Place(Label label, Rect at)
        {
            label.style.left = at.x;
            label.style.top = at.y;
            label.style.width = at.width;
            label.style.height = at.height;
            label.style.display = DisplayStyle.Flex;
        }

        /// <summary>1〜10 のローマ数字（石板に刻んだ番号と同じ）。</summary>
        private static string Roman(int value) => value switch
        {
            1 => "I", 2 => "II", 3 => "III", 4 => "IV", 5 => "V", 6 => "VI", 7 => "VII", 8 => "VIII", 9 => "IX", 10 => "X",
            _ => value.ToString(),
        };

        /// <summary>印の丸い札の半径（画面の画素）。縮尺で変えすぎず、記号と番号が読める大きさにする。</summary>
        private float BadgeRadius() => Mathf.Clamp(Scale() * 0.32f, 8.5f, 11f);

        /// <summary>地上の印の半径。ダンジョンの入口は一回り大きい。</summary>
        private float BadgeRadius(SurfaceMapSource.MarkerKind kind)
        {
            float r = BadgeRadius();
            return kind == SurfaceMapSource.MarkerKind.DungeonEntrance ? r * 1.25f : r;
        }

        /// <summary>城の土台。印は <see cref="DrawSurfaceMarks"/>。</summary>
        private void DrawSurface(Painter2D painter, Vector2 center)
        {
            // 城の土台。石の色の四角に、内側の縁取り。死後の場所には無い（大きさ 0）。
            if (surface.Castle.width > 0f && surface.Castle.height > 0f)
            {
                var castle = ToScreenRect(center, WorldToCell(surface.Castle));
                painter.fillColor = castleColor;
                painter.strokeColor = markerRimColor;
                painter.lineWidth = 2f;
                RectPath(painter, castle);
                painter.Fill();
                painter.Stroke();
                painter.strokeColor = new Color(markerRimColor.r, markerRimColor.g, markerRimColor.b, 0.35f);
                painter.lineWidth = 1f;
                RectPath(painter, Inset(castle, 4f));
                painter.Stroke();
            }
        }

        /// <summary>地上の印（ダンジョンの入口・武器屋・銀行・ショートカット・強化の台・転生の渦）。</summary>
        private void DrawSurfaceMarks(Painter2D painter, Vector2 center)
        {
            foreach (var marker in markers)
            {
                var p = MarkAt(center, WorldToCell(marker.Position));
                float r = BadgeRadius(marker.Kind);
                DrawBadge(painter, p, r, BadgeFill(marker.Kind));
                switch (marker.Kind)
                {
                    case SurfaceMapSource.MarkerKind.DungeonEntrance: DrawArch(painter, p, r); break;
                    case SurfaceMapSource.MarkerKind.WeaponShop: DrawSwords(painter, p, r); break;
                    case SurfaceMapSource.MarkerKind.Bank: DrawStorehouse(painter, p, r); break;
                    case SurfaceMapSource.MarkerKind.Gacha: DrawGachaChest(painter, p, r); break;
                    case SurfaceMapSource.MarkerKind.Upgrade: DrawFlame(painter, p, r); break;
                    case SurfaceMapSource.MarkerKind.Rebirth: DrawVortex(painter, p, r); break;
                    // ショートカットは番号（labels）だけ。
                }
            }
        }

        private Color BadgeFill(SurfaceMapSource.MarkerKind kind) => kind switch
        {
            SurfaceMapSource.MarkerKind.DungeonEntrance => new Color32(92, 34, 28, 255),
            SurfaceMapSource.MarkerKind.WeaponShop => new Color32(44, 50, 62, 255),
            SurfaceMapSource.MarkerKind.Bank => new Color32(38, 62, 42, 255),
            SurfaceMapSource.MarkerKind.Gacha => new Color32(70, 38, 64, 255),
            SurfaceMapSource.MarkerKind.Upgrade => new Color32(30, 52, 66, 255),
            SurfaceMapSource.MarkerKind.Rebirth => new Color32(26, 64, 80, 255),
            _ => shortcutColor,
        };

        /// <summary>丸い札。影・金の縁・中の色。</summary>
        private void DrawBadge(Painter2D painter, Vector2 p, float r, Color fill)
        {
            painter.fillColor = new Color(0f, 0f, 0f, 0.45f);
            Circle(painter, p + new Vector2(1f, 1.5f), r + 2f);
            painter.Fill();
            painter.fillColor = markerRimColor;
            Circle(painter, p, r + 2f);
            painter.Fill();
            painter.fillColor = fill;
            Circle(painter, p, r);
            painter.Fill();
        }

        /// <summary>ダンジョンの入口。上が丸いアーチの扉。</summary>
        private void DrawArch(Painter2D painter, Vector2 p, float r)
        {
            float w = r * 0.5f, top = -r * 0.15f, bottom = r * 0.6f;
            painter.fillColor = markerGlyphColor;
            painter.BeginPath();
            painter.MoveTo(p + new Vector2(-w, bottom));
            painter.LineTo(p + new Vector2(-w, top));
            painter.Arc(p + new Vector2(0f, top), w, 180f, 360f);
            painter.LineTo(p + new Vector2(w, bottom));
            painter.ClosePath();
            painter.Fill();
            // 扉の合わせ目。
            painter.strokeColor = BadgeFill(SurfaceMapSource.MarkerKind.DungeonEntrance);
            painter.lineWidth = Mathf.Max(1f, r * 0.12f);
            painter.BeginPath();
            painter.MoveTo(p + new Vector2(0f, top - w * 0.6f));
            painter.LineTo(p + new Vector2(0f, bottom));
            painter.Stroke();
        }

        /// <summary>武器屋。交差した 2 本の剣（刃・鍔）。</summary>
        private void DrawSwords(Painter2D painter, Vector2 p, float r)
        {
            painter.strokeColor = markerGlyphColor;
            painter.lineCap = LineCap.Round;
            foreach (float side in new[] { -1f, 1f })
            {
                var tip = p + new Vector2(-side * r * 0.55f, -r * 0.55f);
                var hilt = p + new Vector2(side * r * 0.5f, r * 0.5f);
                var dir = (hilt - tip).normalized;
                var across = new Vector2(-dir.y, dir.x);
                painter.lineWidth = Mathf.Max(1.5f, r * 0.16f);
                painter.BeginPath();
                painter.MoveTo(tip);
                painter.LineTo(hilt);
                painter.Stroke();
                // 鍔。
                var guard = hilt - dir * r * 0.22f;
                painter.lineWidth = Mathf.Max(1.2f, r * 0.12f);
                painter.BeginPath();
                painter.MoveTo(guard - across * r * 0.22f);
                painter.LineTo(guard + across * r * 0.22f);
                painter.Stroke();
            }
            painter.lineCap = LineCap.Butt;
        }

        /// <summary>倉庫兼銀行。横に広い切妻屋根の倉庫（筋交いの入った扉）と、右下に重ねた金貨。</summary>
        private void DrawStorehouse(Painter2D painter, Vector2 p, float r)
        {
            var fill = BadgeFill(SurfaceMapSource.MarkerKind.Bank);
            Vector2 At(float x, float y) => p + new Vector2(x * r, y * r);

            // 屋根（軒を少し張り出す）と壁。少し左上に寄せ、右下を金貨に空ける。
            painter.fillColor = markerGlyphColor;
            painter.BeginPath();
            painter.MoveTo(At(-0.1f, -0.62f));
            painter.LineTo(At(0.62f, -0.18f));
            painter.LineTo(At(0.48f, -0.18f));
            painter.LineTo(At(0.48f, 0.46f));
            painter.LineTo(At(-0.68f, 0.46f));
            painter.LineTo(At(-0.68f, -0.18f));
            painter.LineTo(At(-0.82f, -0.18f));
            painter.ClosePath();
            painter.Fill();

            // 扉（札の色で抜く）と、倉庫の扉らしい X の筋交い。
            var door = Rect.MinMaxRect(p.x - r * 0.42f, p.y - r * 0.04f, p.x + r * 0.22f, p.y + r * 0.46f);
            painter.fillColor = fill;
            RectPath(painter, door);
            painter.Fill();
            painter.strokeColor = markerGlyphColor;
            painter.lineWidth = Mathf.Max(0.8f, r * 0.08f);
            painter.BeginPath();
            painter.MoveTo(new Vector2(door.xMin, door.yMin));
            painter.LineTo(new Vector2(door.xMax, door.yMax));
            painter.MoveTo(new Vector2(door.xMax, door.yMin));
            painter.LineTo(new Vector2(door.xMin, door.yMax));
            painter.Stroke();

            // 右下に重ねた金貨。札の色の縁で倉庫と切り分け、中に刻みの輪。
            var coin = At(0.42f, 0.4f);
            painter.fillColor = fill;
            Circle(painter, coin, r * 0.34f);
            painter.Fill();
            painter.fillColor = markerGlyphColor;
            Circle(painter, coin, r * 0.26f);
            painter.Fill();
            painter.strokeColor = fill;
            painter.lineWidth = Mathf.Max(0.8f, r * 0.06f);
            Circle(painter, coin, r * 0.15f);
            painter.Stroke();
        }

        /// <summary>ガチャ屋。ふたの開いた宝箱と、中から出る光。</summary>
        private void DrawGachaChest(Painter2D painter, Vector2 p, float r)
        {
            var fill = BadgeFill(SurfaceMapSource.MarkerKind.Gacha);
            Vector2 At(float x, float y) => p + new Vector2(x * r, y * r);

            // 箱。
            painter.fillColor = markerGlyphColor;
            RectPath(painter, Rect.MinMaxRect(p.x - r * 0.52f, p.y + r * 0.02f, p.x + r * 0.52f, p.y + r * 0.56f));
            painter.Fill();
            // 後ろへ開いたふた（奥へ倒れた台形）。
            painter.BeginPath();
            painter.MoveTo(At(-0.52f, -0.04f));
            painter.LineTo(At(-0.4f, -0.3f));
            painter.LineTo(At(0.4f, -0.3f));
            painter.LineTo(At(0.52f, -0.04f));
            painter.ClosePath();
            painter.Fill();

            // 箱の帯と錠（札の色で抜く）。
            painter.strokeColor = fill;
            painter.lineWidth = Mathf.Max(0.8f, r * 0.07f);
            painter.BeginPath();
            painter.MoveTo(At(-0.52f, 0.2f));
            painter.LineTo(At(0.52f, 0.2f));
            painter.Stroke();
            painter.fillColor = fill;
            RectPath(painter, Rect.MinMaxRect(p.x - r * 0.08f, p.y + r * 0.12f, p.x + r * 0.08f, p.y + r * 0.34f));
            painter.Fill();

            // ふたの上に、中から出る光（真ん中の長い 1 本と左右の短い 2 本）。
            painter.strokeColor = markerGlyphColor;
            painter.lineCap = LineCap.Round;
            painter.lineWidth = Mathf.Max(1f, r * 0.1f);
            foreach (var (from, to) in new[]
                     {
                         (At(0f, -0.42f), At(0f, -0.72f)),
                         (At(-0.26f, -0.4f), At(-0.44f, -0.62f)),
                         (At(0.26f, -0.4f), At(0.44f, -0.62f)),
                     })
            {
                painter.BeginPath();
                painter.MoveTo(from);
                painter.LineTo(to);
                painter.Stroke();
            }
            painter.lineCap = LineCap.Butt;
        }

        /// <summary>強化の台。燭台の火（下が丸く上がとがった炎）。</summary>
        private void DrawFlame(Painter2D painter, Vector2 p, float r)
        {
            var bottom = p + new Vector2(0f, r * 0.2f);
            float w = r * 0.36f;
            painter.fillColor = markerGlyphColor;
            painter.BeginPath();
            painter.MoveTo(p + new Vector2(0f, -r * 0.65f));
            painter.BezierCurveTo(p + new Vector2(w * 0.4f, -r * 0.3f), bottom + new Vector2(w * 1.3f, -w * 0.6f), bottom + new Vector2(w, 0f));
            painter.Arc(bottom, w, 0f, 180f);
            painter.BezierCurveTo(bottom + new Vector2(-w * 1.3f, -w * 0.6f), p + new Vector2(-w * 0.4f, -r * 0.3f), p + new Vector2(0f, -r * 0.65f));
            painter.ClosePath();
            painter.Fill();
            // 燭台の皿。
            painter.strokeColor = markerGlyphColor;
            painter.lineWidth = Mathf.Max(1.2f, r * 0.12f);
            painter.BeginPath();
            painter.MoveTo(p + new Vector2(-r * 0.45f, r * 0.68f));
            painter.LineTo(p + new Vector2(r * 0.45f, r * 0.68f));
            painter.Stroke();
        }

        /// <summary>転生の渦。外の輪と、中の点。</summary>
        private void DrawVortex(Painter2D painter, Vector2 p, float r)
        {
            painter.strokeColor = markerGlyphColor;
            painter.lineWidth = Mathf.Max(1.2f, r * 0.12f);
            painter.lineCap = LineCap.Round;
            painter.BeginPath();
            painter.Arc(p, r * 0.55f, 200f, 470f);
            painter.Stroke();
            painter.BeginPath();
            painter.Arc(p, r * 0.3f, 20f, 290f);
            painter.Stroke();
            painter.lineCap = LineCap.Butt;
            painter.fillColor = markerGlyphColor;
            Circle(painter, p, r * 0.1f);
            painter.Fill();
        }

        private static void Circle(Painter2D painter, Vector2 center, float radius)
        {
            painter.BeginPath();
            painter.Arc(center, radius, 0f, 360f);
            painter.ClosePath();
        }

        private void DrawRooms(Painter2D painter, Vector2 center)
        {
            var layout = exploration.Layout;

            foreach (var room in layout.Rooms)
            {
                if (!exploration.IsVisited(room.Index)) continue;

                var b = room.Bounds;
                var min = ToScreen(center, new Vector2(b.X, b.Y));
                var max = ToScreen(center, new Vector2(b.X + b.Width, b.Y + b.Height));
                // セルの Y は上向き、画面の y は下向きなので、min/max の y は入れ替わる。
                var screenRect = Rect.MinMaxRect(min.x, max.y, max.x, min.y);

                painter.fillColor = room.Index == exploration.CurrentRoom ? currentRoomColor : roomColor;
                painter.strokeColor = roomEdgeColor;
                painter.lineWidth = 1.5f;
                // 隣の部屋と辺を共有するので、少し内側に縮めて境目を見せる。
                RectPath(painter, Inset(screenRect, 1.5f));
                painter.Fill();
                painter.Stroke();
            }

            foreach (var room in layout.Rooms)
            {
                if (!exploration.IsVisited(room.Index)) continue;

                foreach (var socket in room.UsedSockets()) DrawDoor(painter, center, socket);
            }
        }

        /// <summary>入った部屋の階段・店・ボスの印と、ショートカットの井戸。</summary>
        private void DrawFloorMarks(Painter2D painter, Vector2 center)
        {
            foreach (var room in exploration.Layout.Rooms)
            {
                if (exploration.IsVisited(room.Index)) DrawFeature(painter, center, room);
            }

            // ショートカットの井戸。地上の地図と同じ水色の札に、層のローマ数字（labels）。
            if (TryVisibleShortcut(out var well)) DrawBadge(painter, MarkAt(center, well), BadgeRadius(), shortcutColor);
        }

        /// <summary>ドアは部屋の境目を跨ぐ短い太線で描く。先の部屋が未探索でも、そこに扉があることは分かる。</summary>
        private void DrawDoor(Painter2D painter, Vector2 center, PlacedSocket socket)
        {
            var step = socket.Facing.Offset();
            var mid = new Vector2(socket.Cell.X + 0.5f + step.X * 0.5f, socket.Cell.Y + 0.5f + step.Y * 0.5f);
            // 境目に沿う向き（Facing と直交）。
            var along = new Vector2(step.Y, step.X) * 0.2f;

            painter.strokeColor = doorColor;
            painter.lineWidth = Mathf.Max(2f, pixelsPerCell * 0.18f);
            painter.lineCap = LineCap.Butt;
            painter.BeginPath();
            painter.MoveTo(ToScreen(center, mid - along));
            painter.LineTo(ToScreen(center, mid + along));
            painter.Stroke();
        }

        /// <summary>階の印の種類。</summary>
        private enum FloorMark
        {
            StairUp,
            StairDown,
            WeaponShop,
            Bank,
            Gacha,
            Boss,
        }

        private Color FloorMarkFill(FloorMark mark) => mark switch
        {
            FloorMark.StairUp => new Color32(104, 74, 24, 255),
            FloorMark.StairDown => new Color32(58, 54, 50, 255),
            // 店は地上の地図の同じ店と同じ色。
            FloorMark.WeaponShop => BadgeFill(SurfaceMapSource.MarkerKind.WeaponShop),
            FloorMark.Bank => BadgeFill(SurfaceMapSource.MarkerKind.Bank),
            FloorMark.Gacha => BadgeFill(SurfaceMapSource.MarkerKind.Gacha),
            _ => new Color32(92, 34, 28, 255),
        };

        /// <summary>
        /// 階段・店・ボス部屋の印。地上の印と同じ丸い札に記号。
        /// 店は種類ごとに地上の地図の同じ店と同じ記号（武器屋は剣、倉庫兼銀行は硬貨、ガチャはカプセル）で、部屋（2x2）の真ん中に出す。
        /// </summary>
        private void DrawFeature(Painter2D painter, Vector2 center, RoomInstance room)
        {
            FloorMark mark;
            switch (room.Role)
            {
                // 出口は上の階への上り階段、入口は下の階への下り階段。
                case RoomRole.Exit: mark = FloorMark.StairUp; break;
                case RoomRole.Entrance: mark = FloorMark.StairDown; break;
                case RoomRole.Shop:
                    if (!TryShopMark(room.Index, out mark)) return;
                    DrawFloorMark(painter, MarkAt(center, RoomCenter(room)), mark);
                    return;
                default:
                    // ボス階の大部屋。部屋の真ん中に出す。
                    if (room.Template == null || room.Template.Id != BossFloorLayout.ArenaId) return;
                    DrawFloorMark(painter, MarkAt(center, RoomCenter(room)), FloorMark.Boss);
                    return;
            }
            var cell = new Vector2(room.FeatureCell.X + 0.5f, room.FeatureCell.Y + 0.5f);
            DrawFloorMark(painter, MarkAt(center, cell), mark);
        }

        /// <summary>部屋の真ん中（セル座標）。</summary>
        private static Vector2 RoomCenter(RoomInstance room)
        {
            var b = room.Bounds;
            return new Vector2(b.X + b.Width * 0.5f, b.Y + b.Height * 0.5f);
        }

        /// <summary>その部屋に置いた店の種類の印。</summary>
        private bool TryShopMark(int roomIndex, out FloorMark mark)
        {
            foreach (var shop in exploration.Layout.Shops)
            {
                if (shop.Room != roomIndex) continue;
                mark = shop.Kind switch
                {
                    DungeonShopKind.WeaponShop => FloorMark.WeaponShop,
                    DungeonShopKind.Bank => FloorMark.Bank,
                    _ => FloorMark.Gacha,
                };
                return true;
            }
            mark = default;
            return false;
        }

        private void DrawFloorMark(Painter2D painter, Vector2 p, FloorMark mark)
        {
            float r = BadgeRadius();
            var fill = FloorMarkFill(mark);
            DrawBadge(painter, p, r, fill);
            switch (mark)
            {
                case FloorMark.StairUp: DrawStairs(painter, p, r, fill, up: true); break;
                case FloorMark.StairDown: DrawStairs(painter, p, r, fill, up: false); break;
                case FloorMark.WeaponShop: DrawSwords(painter, p, r); break;
                case FloorMark.Bank: DrawStorehouse(painter, p, r); break;
                case FloorMark.Gacha: DrawGachaChest(painter, p, r); break;
                case FloorMark.Boss: DrawSkull(painter, p, r, fill); break;
            }
        }

        /// <summary>
        /// ショートカットの井戸のセル（の中心）。その部屋に入っていれば true。
        /// ランダム階は井戸の部屋の FeatureCell、ボス階はショートカットの部屋の真ん中（FloorLayout.ShortcutCell）。
        /// </summary>
        private bool TryVisibleShortcut(out Vector2 cell)
        {
            cell = default;
            var at = exploration.Layout.ShortcutCell;
            if (!at.HasValue || !exploration.IsVisited(exploration.RoomAt(at.Value))) return false;
            cell = new Vector2(at.Value.X + 0.5f, at.Value.Y + 0.5f);
            return true;
        }

        /// <summary>
        /// 3 段の階段と矢印。上りは右へ上がる段の左上に上向きの矢印、下りは左右を返して、低い側に下向きの矢印。
        /// </summary>
        private void DrawStairs(Painter2D painter, Vector2 p, float r, Color fill, bool up)
        {
            float u = r * 0.85f;
            // 上りの形で組み、下りは x を返す。
            float flip = up ? 1f : -1f;
            Vector2 At(float x, float y) => p + new Vector2(x * flip * u, y * u);

            painter.fillColor = markerGlyphColor;
            painter.BeginPath();
            painter.MoveTo(At(-0.62f, 0.56f));
            painter.LineTo(At(-0.62f, 0.24f));
            painter.LineTo(At(-0.2f, 0.24f));
            painter.LineTo(At(-0.2f, -0.1f));
            painter.LineTo(At(0.2f, -0.1f));
            painter.LineTo(At(0.2f, -0.44f));
            painter.LineTo(At(0.62f, -0.44f));
            painter.LineTo(At(0.62f, 0.56f));
            painter.ClosePath();
            painter.Fill();

            // 矢印は低い側の段の上の空き。上りは先が上、下りは先が下。
            float tipY = up ? -0.7f : 0.1f;
            float baseY = up ? -0.38f : -0.22f;
            float tailY = up ? 0.08f : -0.7f;
            painter.BeginPath();
            painter.MoveTo(At(-0.41f, tipY));
            painter.LineTo(At(-0.66f, baseY));
            painter.LineTo(At(-0.16f, baseY));
            painter.ClosePath();
            painter.Fill();
            painter.strokeColor = markerGlyphColor;
            painter.lineWidth = Mathf.Max(1.2f, u * 0.14f);
            painter.BeginPath();
            painter.MoveTo(At(-0.41f, baseY));
            painter.LineTo(At(-0.41f, tailY));
            painter.Stroke();
        }

        /// <summary>ボス部屋。髑髏。</summary>
        private void DrawSkull(Painter2D painter, Vector2 p, float r, Color fill)
        {
            painter.fillColor = markerGlyphColor;
            Circle(painter, p + new Vector2(0f, -r * 0.12f), r * 0.48f);
            painter.Fill();
            RectPath(painter, Rect.MinMaxRect(p.x - r * 0.26f, p.y + r * 0.16f, p.x + r * 0.26f, p.y + r * 0.56f));
            painter.Fill();
            // 目と鼻。
            painter.fillColor = fill;
            Circle(painter, p + new Vector2(-r * 0.2f, -r * 0.08f), r * 0.14f);
            painter.Fill();
            Circle(painter, p + new Vector2(r * 0.2f, -r * 0.08f), r * 0.14f);
            painter.Fill();
            painter.BeginPath();
            painter.MoveTo(p + new Vector2(0f, r * 0.08f));
            painter.LineTo(p + new Vector2(r * 0.08f, r * 0.22f));
            painter.LineTo(p + new Vector2(-r * 0.08f, r * 0.22f));
            painter.ClosePath();
            painter.Fill();
            // 歯の隙間。
            painter.strokeColor = fill;
            painter.lineWidth = Mathf.Max(1f, r * 0.07f);
            foreach (float x in new[] { -0.09f, 0.09f })
            {
                painter.BeginPath();
                painter.MoveTo(p + new Vector2(r * x, r * 0.36f));
                painter.LineTo(p + new Vector2(r * x, r * 0.56f));
                painter.Stroke();
            }
        }

        /// <summary>向きの分かる三角形。ワールドの Y 回転は上から見て時計回りなので、画面でもそのまま時計回りに回す。</summary>
        private void DrawPlayer(Painter2D painter, Vector2 screenCenter)
        {
            // ふだんはプレイヤーが真ん中。地上全体を収めて描くときは、プレイヤーのいる所。
            var center = ToScreen(screenCenter, playerCell);
            float rad = playerYaw * Mathf.Deg2Rad;
            var forward = new Vector2(Mathf.Sin(rad), -Mathf.Cos(rad));
            var right = new Vector2(-forward.y, forward.x);
            float size = Mathf.Max(6f, pixelsPerCell * 0.35f);

            painter.fillColor = playerColor;
            painter.strokeColor = new Color(0f, 0f, 0f, 0.6f);
            painter.lineWidth = 1f;
            painter.lineJoin = LineJoin.Round;
            painter.BeginPath();
            painter.MoveTo(center + forward * size);
            painter.LineTo(center - forward * (size * 0.6f) + right * (size * 0.7f));
            painter.LineTo(center - forward * (size * 0.3f));
            painter.LineTo(center - forward * (size * 0.6f) - right * (size * 0.7f));
            painter.ClosePath();
            painter.Fill();
            painter.Stroke();
        }

        /// <summary>地上全体を収めて描くか（--map-fit-surface が 1 で、地上の地図の元があるとき）。</summary>
        private bool FittingSurface => fitSurface && surface != null && surface.Area.width > 0f && surface.Area.height > 0f;

        /// <summary>1 セルあたりの画面の大きさ。地上全体を収めるときは、地上の範囲が枠に収まる大きさ。</summary>
        private float Scale()
        {
            if (!FittingSurface) return pixelsPerCell;
            var cells = WorldToCell(surface.Area);
            var rect = contentRect;
            return Mathf.Min(rect.width / cells.width, rect.height / cells.height);
        }

        /// <summary>セル座標を画面座標にする。ふだんはプレイヤーを真ん中に、地上全体を収めるときは地上の範囲の真ん中を真ん中に据える。</summary>
        private Vector2 ToScreen(Vector2 center, Vector2 cell)
        {
            var origin = FittingSurface ? WorldToCell(surface.Area).center : hasPlayer ? playerCell : Vector2.zero;
            var d = (cell - origin) * Scale();
            return new Vector2(center.x + d.x, center.y - d.y);
        }

        private static Rect Inset(Rect r, float amount) =>
            Rect.MinMaxRect(r.xMin + amount, r.yMin + amount, r.xMax - amount, r.yMax - amount);

        private static void RectPath(Painter2D painter, Rect r)
        {
            painter.BeginPath();
            painter.MoveTo(new Vector2(r.xMin, r.yMin));
            painter.LineTo(new Vector2(r.xMax, r.yMin));
            painter.LineTo(new Vector2(r.xMax, r.yMax));
            painter.LineTo(new Vector2(r.xMin, r.yMax));
            painter.ClosePath();
        }
    }
}

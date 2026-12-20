using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Civ2.Core;

namespace Civ2.App;

/// <summary>Draws the world with plain vector shapes. Also embedded in the city screen via <see cref="FocusCity"/>.</summary>
public class MapView : FrameworkElement
{
    public Game? Game { get; set; }
    public Unit? Selected { get; set; }
    public City? FocusCity { get; set; }            // city screen mode: fixed camera, yields and citizens
    public bool ShowYields { get; set; }
    public bool ShowGrid { get; set; } = true;
    public bool RevealAll { get; set; }
    public double Zoom { get; private set; } = 64;
    Point _offset;                                  // world pixel at the top left corner
    bool[] _visible = [];
    Tile? _hover;
    List<Tile>? _path;
    Point? _drag; bool _dragged;

    public event Action<Tile>? TileClicked, TileDoubleClicked, TileRightClicked;
    public event Action<Tile?>? TileHovered;
    public event Action? CameraMoved;

    public MapView() { ClipToBounds = true; }

    public void RefreshVision() => _visible = Game == null ? [] : Game.VisibleTo(Game.Human);
    public bool Sees(Tile t) => RevealAll || _visible.Length > 0 && _visible[Game!.Map.Index(t)];
    bool IsExplored(Tile t) => RevealAll || Game!.Explored(Game.Human, t.X, t.Y);

    public Rect ViewTiles => new(_offset.X / Zoom, _offset.Y / Zoom, ActualWidth / Zoom, ActualHeight / Zoom);

    public void CenterOn(double x, double y)
    {
        _offset = new((x + 0.5) * Zoom - ActualWidth / 2, (y + 0.5) * Zoom - ActualHeight / 2);
        Clamp();
    }

    void Clamp()
    {
        if (Game == null || FocusCity != null) return;
        double w = Game.Map.Width * Zoom, h = Game.Map.Height * Zoom, m = 80;
        _offset.X = w + 2 * m < ActualWidth ? (w - ActualWidth) / 2 : Math.Clamp(_offset.X, -m, w - ActualWidth + m);
        _offset.Y = h + 2 * m < ActualHeight ? (h - ActualHeight) / 2 : Math.Clamp(_offset.Y, -m, h - ActualHeight + m);
        InvalidateVisual();
        CameraMoved?.Invoke();
    }

    public void ZoomBy(double f) { Zoom = Math.Clamp(Zoom * f, 20, 130); Clamp(); }
    public void ScrollBy(double dx, double dy) { _offset.X += dx; _offset.Y += dy; Clamp(); }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        if (FocusCity != null) FitCity(); else Clamp();
    }

    void FitCity()
    {
        Zoom = Math.Max(20, Math.Min(ActualWidth, ActualHeight) / 5.15);
        _offset = new((FocusCity!.X + 0.5) * Zoom - ActualWidth / 2, (FocusCity.Y + 0.5) * Zoom - ActualHeight / 2);
        InvalidateVisual();
    }

    // ───────────── input ─────────────
    Tile? TileAt(Point p)
    {
        if (Game == null) return null;
        int x = (int)Math.Floor((p.X + _offset.X) / Zoom), y = (int)Math.Floor((p.Y + _offset.Y) / Zoom);
        return Game.Map.In(x, y) ? Game.Map[x, y] : null;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (FocusCity != null) return;
        var p = e.GetPosition(this);
        double old = Zoom;
        Zoom = Math.Clamp(Zoom * (e.Delta > 0 ? 1.15 : 1 / 1.15), 20, 130);
        _offset = new((p.X + _offset.X) * Zoom / old - p.X, (p.Y + _offset.Y) * Zoom / old - p.Y);
        Clamp();
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        if (e.ChangedButton is MouseButton.Left or MouseButton.Middle) { _drag = e.GetPosition(this); _dragged = false; CaptureMouse(); }
        if (e.ChangedButton == MouseButton.Right && TileAt(e.GetPosition(this)) is { } t) TileRightClicked?.Invoke(t);
        if (e.ChangedButton == MouseButton.Left && e.ClickCount == 2 && TileAt(e.GetPosition(this)) is { } d) { _dragged = true; TileDoubleClicked?.Invoke(d); }
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        if (_drag == null) return;
        bool click = !_dragged && e.ChangedButton == MouseButton.Left;
        _drag = null; ReleaseMouseCapture();
        if (click && TileAt(e.GetPosition(this)) is { } t) TileClicked?.Invoke(t);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        if (_drag is { } start && FocusCity == null)
        {
            if (_dragged || (p - start).Length > 5) { _dragged = true; _drag = p; ScrollBy(start.X - p.X, start.Y - p.Y); }
            return;
        }
        var t = TileAt(p);
        if (t == _hover) return;
        SetHover(t);
    }

    protected override void OnMouseLeave(MouseEventArgs e) => SetHover(null);

    public void SetHover(Tile? t)
    {
        _hover = t;
        _path = t != null && Selected is { } u && Game != null && FocusCity == null && (t.X != u.X || t.Y != u.Y) ? Game.FindPath(u, t.X, t.Y, 80) : null;
        TileHovered?.Invoke(t);
        InvalidateVisual();
    }

    // ───────────── drawing ─────────────
    static readonly Typeface EmojiFace = new(Ui.Emoji, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    static readonly Typeface TextFace = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    readonly Dictionary<(string, int, Brush, bool), FormattedText> _texts = [];

    FormattedText Text(string s, double size, Brush b, bool emoji = false)
    {
        var key = (s, (int)(size * 2), b, emoji);
        if (_texts.Count > 4000) _texts.Clear();
        return _texts.TryGetValue(key, out var t) ? t : _texts[key] = new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, emoji ? EmojiFace : TextFace, size, b, VisualTreeHelper.GetDpi(this).PixelsPerDip);
    }
    void Centered(DrawingContext dc, string s, double size, Brush b, Point c, bool emoji = false)
    {
        var t = Text(s, size, b, emoji);
        dc.DrawText(t, new(c.X - t.WidthIncludingTrailingWhitespace / 2, c.Y - t.Height / 2));
    }

    static readonly Dictionary<(Brush, double), Pen> Pens = [];
    static Pen PenOf(Brush b, double w)
    {
        w = Math.Round(w, 1);
        if (Pens.TryGetValue((b, w), out var p)) return p;
        p = new(b, w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }; p.Freeze();
        return Pens[(b, w)] = p;
    }

    static readonly Dictionary<Terrain, Brush[]> Ground = new()
    {
        [Terrain.Ocean] = Shades("#1C3F63"), [Terrain.Coast] = Shades("#3A7CA5"), [Terrain.Grassland] = Shades("#6F9E4C"), [Terrain.Plains] = Shades("#B5A557"),
        [Terrain.Desert] = Shades("#DDC27E"), [Terrain.Tundra] = Shades("#94957D"), [Terrain.Snow] = Shades("#DFE7EA"), [Terrain.Marsh] = Shades("#5F7F5E")
    };
    static Brush[] Shades(string hex)
    {
        var c = (Color)ColorConverter.ConvertFromString(hex);
        return Enumerable.Range(0, 5).Select(i =>
        {
            double k = 0.955 + i * 0.022;
            var b = new SolidColorBrush(Color.FromRgb((byte)Math.Min(255, c.R * k), (byte)Math.Min(255, c.G * k), (byte)Math.Min(255, c.B * k))); b.Freeze();
            return (Brush)b;
        }).ToArray();
    }
    static int Hash(int x, int y, int n) { unchecked { uint h = (uint)(x * 73856093 ^ y * 19349663 ^ n * 83492791); h ^= h >> 13; h *= 0x5bd1e995; return (int)((h ^ h >> 15) & 0x7fffffff); } }
    static double Jit(int x, int y, int n) => Hash(x, y, n) % 1000 / 1000.0;

    static readonly Brush Unknown = Ui.Br("#14100B"), Fog = Ui.Br("#8014100B"), ForestA = Ui.Br("#2F5D34"), ForestB = Ui.Br("#3C7240"), JungleA = Ui.Br("#1F6B3A"), JungleB = Ui.Br("#3A8F3F"),
        HillC = Ui.Br("#50402A20"), HillLine = Ui.Br("#80402A18"), Rock = Ui.Br("#7D7468"), RockDark = Ui.Br("#5B5348"), SnowCap = Ui.Br("#F2F4F5"), RiverC = Ui.Br("#4C93BF"), GridC = Ui.Br("#22000000"),
        RoadC = Ui.Br("#8A6A43"), TrailC = Ui.Br("#B09468"), White = Ui.Br("#FFFFFF"), Black = Ui.Br("#101010"), Shade = Ui.Br("#B0181008"), Select = Ui.Br("#FFE27A"), Reed = Ui.Br("#3F5F45"), Furrow = Ui.Br("#60593A14");

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Unknown, null, new(0, 0, ActualWidth, ActualHeight));
        if (Game == null) return;
        var map = Game.Map;
        int x0 = Math.Max(0, (int)Math.Floor(_offset.X / Zoom)), y0 = Math.Max(0, (int)Math.Floor(_offset.Y / Zoom));
        int x1 = Math.Min(map.Width - 1, (int)((_offset.X + ActualWidth) / Zoom)), y1 = Math.Min(map.Height - 1, (int)((_offset.Y + ActualHeight) / Zoom));
        var tiles = new List<Tile>();
        for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++) if (IsExplored(map[x, y])) tiles.Add(map[x, y]);

        foreach (var t in tiles) DrawGround(dc, t);
        foreach (var t in tiles) DrawRiver(dc, t);
        foreach (var t in tiles) DrawRoutes(dc, t);
        foreach (var t in tiles) DrawFeatures(dc, t);
        foreach (var t in tiles) DrawBorders(dc, t);
        if (!RevealAll) foreach (var t in tiles) if (!Sees(t)) dc.DrawRectangle(Fog, null, RectOf(t, 0.5));
        foreach (var t in tiles) DrawResource(dc, t);
        if (ShowYields || FocusCity != null) foreach (var t in tiles) DrawYield(dc, t);
        foreach (var t in tiles) if (t.CityId >= 0) DrawCity(dc, t);
        if (FocusCity == null) { DrawPath(dc); foreach (var t in tiles) if (Sees(t)) DrawUnits(dc, t); }
        if (_hover != null && IsExplored(_hover)) dc.DrawRectangle(null, PenOf(Ui.Br("#90FFFFFF"), 1.5), RectOf(_hover, -1));
        if (FocusCity == null && Selected is { } s) dc.DrawRectangle(null, PenOf(Select, 2.5), RectOf(map[s.X, s.Y], -1.5));
    }

    Point Origin(Tile t) => new(Math.Round(t.X * Zoom - _offset.X), Math.Round(t.Y * Zoom - _offset.Y));
    Point Center(Tile t) { var o = Origin(t); return new(o.X + Zoom / 2, o.Y + Zoom / 2); }
    Rect RectOf(Tile t, double grow = 0) { var o = Origin(t); return new(o.X - grow, o.Y - grow, Math.Max(1, Zoom + 2 * grow), Math.Max(1, Zoom + 2 * grow)); }

    void DrawGround(DrawingContext dc, Tile t)
    {
        dc.DrawRectangle(Ground[t.Terrain][Hash(t.X, t.Y, 1) % 5], ShowGrid && Zoom > 34 ? PenOf(GridC, 0.6) : null, RectOf(t, 0.4));
        var o = Origin(t); double z = Zoom;
        if (z < 26) return;
        if (t.IsWater && Hash(t.X, t.Y, 2) % 3 == 0)
        {
            double wx = o.X + z * (0.2 + 0.4 * Jit(t.X, t.Y, 3)), wy = o.Y + z * (0.2 + 0.6 * Jit(t.X, t.Y, 4));
            dc.DrawGeometry(null, PenOf(Ui.Br("#30FFFFFF"), z / 40), Curve(new(wx, wy), new(wx + z * 0.06, wy - z * 0.05), new(wx + z * 0.14, wy + z * 0.05), new(wx + z * 0.2, wy)));
        }
        if (t.Terrain == Terrain.Marsh && t.Feature == Feature.None)
            for (int i = 0; i < 5; i++)
            {
                double mx = o.X + z * (0.12 + 0.76 * Jit(t.X, t.Y, 10 + i)), my = o.Y + z * (0.2 + 0.7 * Jit(t.X, t.Y, 20 + i));
                dc.DrawLine(PenOf(Reed, z / 34), new(mx, my), new(mx - z * 0.03, my - z * 0.1)); dc.DrawLine(PenOf(Reed, z / 34), new(mx, my), new(mx + z * 0.03, my - z * 0.1));
            }
    }

    static Geometry Curve(Point a, Point b, Point c, Point d)
    {
        var g = new StreamGeometry();
        using (var x = g.Open()) { x.BeginFigure(a, false, false); x.BezierTo(b, c, d, true, false); }
        g.Freeze(); return g;
    }
    static Geometry Poly(params Point[] p)
    {
        var g = new StreamGeometry();
        using (var x = g.Open()) { x.BeginFigure(p[0], true, true); x.PolyLineTo(p[1..], true, false); }
        g.Freeze(); return g;
    }

    void DrawRiver(DrawingContext dc, Tile t)
    {
        if (!t.River || t.RiverTo < 0) return;
        var (dx, dy) = Map.Dirs[t.RiverTo];
        var a = Center(t); var b = new Point(a.X + dx * Zoom, a.Y + dy * Zoom);
        if (Game!.Map.In(t.X + dx, t.Y + dy) && Game.Map[t.X + dx, t.Y + dy].IsWater) b = new(a.X + dx * Zoom * 0.62, a.Y + dy * Zoom * 0.62);
        double w = (Jit(t.X, t.Y, 7) - 0.5) * 0.5 * Zoom;
        bool hidden = !Game.Map.In(t.X + dx, t.Y + dy) || !IsExplored(Game.Map[t.X + dx, t.Y + dy]);
        if (hidden) dc.PushClip(new RectangleGeometry(RectOf(t)));
        dc.DrawGeometry(null, PenOf(RiverC, Math.Max(1.5, Zoom / 13)), Curve(a, new(a.X + (b.X - a.X) / 3 - dy * w, a.Y + (b.Y - a.Y) / 3 + dx * w), new(a.X + (b.X - a.X) * 2 / 3 + dy * w, a.Y + (b.Y - a.Y) * 2 / 3 - dx * w), b));
        if (hidden) dc.Pop();
    }

    void DrawRoutes(DrawingContext dc, Tile t)
    {
        if (t.Route == Route.None) return;
        var a = Center(t); bool any = false;
        foreach (var n in Game!.Map.Neighbors(t))
        {
            if (n.Route == Route.None || !IsExplored(n)) continue;
            any = true;
            var b = Center(n);
            bool road = n.Route == Route.Road && t.Route == Route.Road;
            dc.DrawLine(PenOf(road ? RoadC : TrailC, Zoom / (road ? 14 : 24)), a, new((a.X + b.X) / 2, (a.Y + b.Y) / 2));
        }
        if (!any) dc.DrawEllipse(t.Route == Route.Road ? RoadC : TrailC, null, a, Zoom / 14, Zoom / 14);
    }

    void DrawFeatures(DrawingContext dc, Tile t)
    {
        var o = Origin(t); double z = Zoom;
        Point P(double x, double y) => new(o.X + x * z, o.Y + y * z);
        if (t.Elevation == Elevation.Mountain)
        {
            dc.DrawGeometry(RockDark, null, Poly(P(0.42, 0.92), P(0.72, 0.28), P(0.99, 0.92)));
            dc.DrawGeometry(Rock, null, Poly(P(0.02, 0.92), P(0.4, 0.1), P(0.78, 0.92)));
            dc.DrawGeometry(SnowCap, null, Poly(P(0.29, 0.33), P(0.4, 0.1), P(0.51, 0.34), P(0.44, 0.29), P(0.39, 0.37), P(0.34, 0.29)));
            return;
        }
        if (t.Elevation == Elevation.Hills)
            foreach (var (hx, hy, w) in new[] { (0.06, 0.52, 0.5), (0.4, 0.8, 0.54) })
            {
                var g = new StreamGeometry();
                using (var c = g.Open()) { c.BeginFigure(P(hx, hy), true, false); c.BezierTo(P(hx + w * 0.25, hy - 0.3), P(hx + w * 0.75, hy - 0.3), P(hx + w, hy), true, true); }
                g.Freeze();
                dc.DrawGeometry(HillC, PenOf(HillLine, z / 45), g);
            }
        if (t.Feature == Feature.Forest)
            for (int i = 0; i < (z < 30 ? 3 : 6); i++)
            {
                double x = 0.16 + 0.34 * (i % 3) + 0.1 * (Jit(t.X, t.Y, 30 + i) - 0.5), y = 0.42 + 0.4 * (i / 3) + 0.1 * (Jit(t.X, t.Y, 40 + i) - 0.5), s = 0.13;
                dc.DrawGeometry(i % 2 == 0 ? ForestA : ForestB, null, Poly(P(x - s, y + 0.1), P(x, y - 0.24), P(x + s, y + 0.1)));
            }
        if (t.Feature == Feature.Jungle)
            for (int i = 0; i < 7; i++)
                dc.DrawEllipse(i % 2 == 0 ? JungleA : JungleB, null, P(0.14 + 0.72 * Jit(t.X, t.Y, 50 + i), 0.16 + 0.7 * Jit(t.X, t.Y, 60 + i)), z * 0.14, z * 0.12);
        if (t.Feature == Feature.Oasis)
        {
            dc.DrawEllipse(RiverC, null, P(0.5, 0.6), z * 0.2, z * 0.12);
            Centered(dc, "🌴", z * 0.36, ForestA, P(0.36, 0.38), true);
        }
        if (t.Feature == Feature.Floodplain)
            for (int i = 0; i < 3; i++) dc.DrawEllipse(Ui.Br("#505E9A3C"), null, P(0.25 + 0.25 * i, 0.35 + 0.3 * Jit(t.X, t.Y, 70 + i)), z * 0.16, z * 0.1);
        if (t.Improvement != null && t.CityId < 0)
        {
            if (t.Improvement == "farm") for (int i = 0; i < 5; i++) dc.DrawLine(PenOf(Furrow, z / 22), P(0.1 + i * 0.18, 0.9), P(0.2 + i * 0.18, 0.12));
            var i2 = Game!.R.Improvements[t.Improvement];
            if (z >= 30) Centered(dc, i2.Icon, z * 0.27, Ui.Br("#E6241A10"), P(0.5, 0.83), true);
        }
        if (t.Project != null && z >= 40 && t.Owner == Game!.Human.Id)
        {
            double share = Math.Clamp(t.ProjectDone / Game.ProjectTurns(t, t.Project), 0, 1);
            dc.DrawRectangle(Shade, null, new(P(0.15, 0.02), P(0.85, 0.08))); dc.DrawRectangle(Ui.Gold, null, new(P(0.15, 0.02), P(0.15 + 0.7 * share, 0.08)));
        }
    }

    void DrawBorders(DrawingContext dc, Tile t)
    {
        if (t.Owner < 0) return;
        var pen = PenOf(ColorOf(t.Owner), Math.Max(2, Zoom / 22)); var r = RectOf(t, -Zoom / 40);
        void Edge(int dx, int dy, Point a, Point b) { if (!Game!.Map.In(t.X + dx, t.Y + dy) || Game.Map[t.X + dx, t.Y + dy].Owner != t.Owner) dc.DrawLine(pen, a, b); }
        Edge(0, -1, r.TopLeft, r.TopRight); Edge(0, 1, r.BottomLeft, r.BottomRight); Edge(-1, 0, r.TopLeft, r.BottomLeft); Edge(1, 0, r.TopRight, r.BottomRight);
    }

    public Brush ColorOf(int player) => Game!.IsWild(player) ? Ui.Br("#4A4A48") : Ui.Br(Game.Civ(Game.P(player)).Color);

    void DrawResource(DrawingContext dc, Tile t)
    {
        if (t.Resource == null || t.CityId >= 0 || !Game!.ResourceVisible(Game.Human, t)) return;
        var r = Game.R.Resources[t.Resource]; var o = Origin(t); double s = Zoom * 0.17;
        var c = new Point(o.X + Zoom * 0.2, o.Y + Zoom * 0.2);
        bool connected = t.Owner >= 0 && Game.IsConnected(Game.P(t.Owner), t);
        dc.DrawEllipse(Ui.Br(r.Color), PenOf(connected ? Select : Black, Math.Max(1, Zoom / 50)), c, s, s);
        if (Zoom >= 34) Centered(dc, r.Icon, s * 1.25, White, c, true);
    }

    void DrawYield(DrawingContext dc, Tile t)
    {
        if (Zoom < 34 || !t.Passable) return;
        if (FocusCity is { } city)
        {
            if (!Game!.Map.CityRadius(city.X, city.Y).Contains(t)) { dc.DrawRectangle(Fog, null, RectOf(t, 0.5)); return; }
            bool worked = city.Worked.Contains(Game.Map.Index(t)) || t.CityId == city.Id, locked = city.Locked.Contains(Game.Map.Index(t));
            if (!worked) dc.DrawRectangle(Ui.Br("#60100C08"), null, RectOf(t, 0.5));
            else dc.DrawRectangle(null, PenOf(locked ? White : Select, locked ? 3 : 1.5), RectOf(t, -3));
        }
        var y = FocusCity is { } f ? Game!.TileYield(f, t) : Game!.TileYield(Game.Human, t); var o = Origin(t);
        var parts = new[] { (y.Food, Ui.FoodC), (y.Production, Ui.ProdC), (y.Commerce, Ui.ComC) }.Where(p => p.Item1 > 0).ToList();
        if (parts.Count == 0) return;
        double w = Zoom * 0.2, x = o.X + (Zoom - parts.Count * w) / 2, cy = o.Y + Zoom * 0.5;
        dc.DrawRoundedRectangle(Shade, null, new(x - 3, cy - w * 0.62, parts.Count * w + 6, w * 1.24), 4, 4);
        foreach (var (n, b) in parts) { Centered(dc, n.ToString(), w * 0.9, b, new(x + w / 2, cy)); x += w; }
    }

    void DrawCity(DrawingContext dc, Tile t)
    {
        var c = Game!.CityAt(t)!; var o = Origin(t); double z = Zoom; var color = ColorOf(c.Owner);
        bool camp = Game.EraOf(Game.P(c.Owner)) == Era.Prehistoric;
        Point P(double x, double y) => new(o.X + x * z, o.Y + y * z);
        int huts = Math.Clamp(1 + c.Pop / 2, 1, 7);
        (double, double)[] spots = [(0.5, 0.5), (0.26, 0.62), (0.74, 0.62), (0.36, 0.36), (0.66, 0.36), (0.5, 0.76), (0.15, 0.42)];
        if (c.Buildings.Contains("walls") || c.Buildings.Contains("palisade"))
            dc.DrawEllipse(null, PenOf(c.Buildings.Contains("walls") ? RockDark : RoadC, z / 16), P(0.5, 0.56), z * 0.46, z * 0.38);
        foreach (var (x, y) in spots.Take(huts).OrderBy(p => p.Item2))
        {
            if (camp) dc.DrawGeometry(Ui.Br("#C9A46B"), PenOf(Black, z / 60), Poly(P(x - 0.13, y + 0.12), P(x, y - 0.14), P(x + 0.13, y + 0.12)));
            else
            {
                dc.DrawRectangle(Ui.Br("#D9C08F"), PenOf(Black, z / 70), new(P(x - 0.1, y - 0.02), P(x + 0.1, y + 0.12)));
                dc.DrawGeometry(Ui.Br(c.Pop >= 10 ? "#9C4F33" : "#8A6238"), PenOf(Black, z / 70), Poly(P(x - 0.13, y - 0.01), P(x, y - 0.13), P(x + 0.13, y - 0.01)));
            }
        }
        if (z < 30 || FocusCity != null) return;
        var name = Text(c.Name, Math.Clamp(z * 0.2, 10, 16), White);
        string pop = c.Pop.ToString(); double fs = Math.Clamp(z * 0.21, 10, 16), h = name.Height + 4, pw = fs * 1.6, w = name.Width + pw + 10;
        var r = new Rect(o.X + z / 2 - w / 2, o.Y + z * 0.9, w, h);
        dc.DrawRoundedRectangle(Shade, PenOf(color, 1.5), r, 4, 4);
        dc.DrawRoundedRectangle(color, null, new(r.X, r.Y, pw, h), 4, 4);
        Centered(dc, pop, fs, Black, new(r.X + pw / 2, r.Y + h / 2));
        dc.DrawText(name, new(r.X + pw + 5, r.Y + 2));
        if (c.Owner == Game.Human.Id)
        {
            var s = Game.Stats(c); double need = Game.GrowthNeeded(c);
            dc.DrawRectangle(Black, null, new(r.X, r.Bottom + 1, w, 3)); dc.DrawRectangle(Ui.FoodC, null, new(r.X, r.Bottom + 1, w * Math.Clamp(c.Food / need, 0, 1), 3));
            if (c.Queue.Count > 0 && !Game.IsProcess(c.Queue[0]))
            { dc.DrawRectangle(Black, null, new(r.X, r.Bottom + 4, w, 3)); dc.DrawRectangle(Ui.ProdC, null, new(r.X, r.Bottom + 4, w * Math.Clamp(c.Production / Game.ItemCost(c.Queue[0]), 0, 1), 3)); }
            if (c.Queue.Count == 0 || s.Angry > 0) Centered(dc, c.Queue.Count == 0 ? "!" : "😡", fs, c.Queue.Count == 0 ? Select : Ui.Bad, new(r.Right + 9, r.Y + h / 2), c.Queue.Count > 0);
        }
        if (c.Id == Game.P(c.Owner).CapitalId) Centered(dc, "★", fs, Select, new(r.X - 8, r.Y + h / 2));
    }

    void DrawUnits(DrawingContext dc, Tile t)
    {
        var units = Game!.UnitsAt(t.X, t.Y);
        if (units.Count == 0) return;
        var top = Selected != null && units.Contains(Selected) ? Selected
            : units.OrderByDescending(u => u.Owner == Game.Human.Id).ThenByDescending(u => Game.D(u).Strength).First();
        var d = Game.D(top); var o = Origin(t); double s = Zoom * 0.235;
        var c = new Point(o.X + Zoom * (t.CityId >= 0 ? 0.82 : 0.6), o.Y + Zoom * (t.CityId >= 0 ? 0.2 : 0.46));
        if (t.CityId >= 0) s *= 0.8;
        bool human = top.Owner == Game.Human.Id, animal = d.Class == UnitClass.Animal;
        var fill = animal ? Ui.Br(d.Aggression > 0.3 ? "#7A2E22" : "#5B5140") : ColorOf(top.Owner);
        var pen = PenOf(top == Selected ? White : Black, top == Selected ? 2.5 : 1.2);
        if (d.IsMilitary) dc.DrawGeometry(fill, pen, Poly(new(c.X - s, c.Y - s), new(c.X + s, c.Y - s), new(c.X + s, c.Y + s * 0.35), new(c.X, c.Y + s * 1.2), new(c.X - s, c.Y + s * 0.35)));
        else dc.DrawEllipse(fill, pen, c, s, s);
        string icon = top.Carries != null && d.Can(Ability.Herd) ? Game.R.Resources[top.Carries].Icon : d.Icon;
        Centered(dc, icon, s * 1.25, animal ? Ui.Ink : Black, c, true);
        if (top.Hp < 100)
        {
            dc.DrawRectangle(Black, null, new(c.X - s, c.Y - s - 5, 2 * s, 4));
            dc.DrawRectangle(top.Hp > 60 ? Ui.Good : top.Hp > 30 ? Ui.ComC : Ui.Bad, null, new(c.X - s, c.Y - s - 5, 2 * s * top.Hp / 100, 4));
        }
        if (units.Count > 1) { var b = new Point(c.X + s, c.Y + s); dc.DrawEllipse(Black, PenOf(White, 0.8), b, s * 0.45, s * 0.45); Centered(dc, units.Count.ToString(), s * 0.62, White, b); }
        if (human && top.Order != Order.None) Centered(dc, top.Order switch { Order.Fortify => "🛡", Order.Sleep => "💤", Order.Heal => "✚", Order.Explore => "👁", Order.AutoWork or Order.Work => "🔨", _ => "➤" }, s * 0.75, White, new(c.X - s, c.Y + s * 0.9), true);
        if (human && Game.CanPromote(top)) Centered(dc, "▲", s * 0.8, Select, new(c.X + s, c.Y - s * 0.8));
    }

    void DrawPath(DrawingContext dc)
    {
        if (_path == null || Selected is not { } u || _path.Count == 0) return;
        var prev = Center(Game!.Map[u.X, u.Y]);
        foreach (var t in _path) { var c = Center(t); dc.DrawLine(PenOf(Ui.Br("#C0FFE27A"), Zoom / 18), prev, c); prev = c; }
        dc.DrawEllipse(Select, PenOf(Black, 1), prev, Zoom * 0.16, Zoom * 0.16);
        Centered(dc, Game.TurnsFor(u, _path).ToString(), Zoom * 0.2, Black, prev);
    }
}

/// <summary>Overview of the explored world; click to jump.</summary>
public class MiniMap : FrameworkElement
{
    public MapView? Map { get; set; }
    double Scale => Map?.Game == null ? 1 : Math.Min(ActualWidth / Map.Game.Map.Width, ActualHeight / Map.Game.Map.Height);

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Ui.Back, null, new(0, 0, ActualWidth, ActualHeight));
        if (Map?.Game is not { } g) return;
        double s = Scale;
        foreach (var t in g.Map.Tiles)
        {
            if (!Map.RevealAll && !g.Explored(g.Human, t.X, t.Y)) continue;
            Brush b = t.CityId >= 0 ? Ui.Ink : t.Owner >= 0 ? Map.ColorOf(t.Owner) : Ui.Br(t.Terrain switch
            {
                Terrain.Ocean => "#1C3F63", Terrain.Coast => "#2F6486", Terrain.Desert => "#B79F66", Terrain.Tundra => "#7B7C69", Terrain.Snow => "#C4CCD0",
                _ => t.Elevation == Elevation.Mountain ? "#6A6258" : t.IsWooded ? "#3B6440" : t.Terrain == Terrain.Plains ? "#978A4A" : "#5C8341"
            });
            dc.DrawRectangle(b, null, new(t.X * s, t.Y * s, s + 0.5, s + 0.5));
        }
        var v = Map.ViewTiles; v.Intersect(new Rect(0, 0, g.Map.Width, g.Map.Height));
        if (!v.IsEmpty) dc.DrawRectangle(null, new Pen(Ui.Gold, 1.2), new(v.X * s, v.Y * s, v.Width * s, v.Height * s));
    }

    void Jump(MouseEventArgs e) { var p = e.GetPosition(this); Map?.CenterOn(p.X / Scale - 0.5, p.Y / Scale - 0.5); }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { Jump(e); CaptureMouse(); }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => ReleaseMouseCapture();
    protected override void OnMouseMove(MouseEventArgs e) { if (e.LeftButton == MouseButtonState.Pressed) Jump(e); }
}

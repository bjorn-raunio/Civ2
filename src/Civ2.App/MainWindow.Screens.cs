
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Civ2.Core;
using static Civ2.App.Ui;

namespace Civ2.App;

/// <summary>All full-screen panels. Each "Show" method draws itself and registers how to redraw.</summary>
public partial class MainWindow
{
    void Open(string title, UIElement body, Action redraw, double width = 1180, double height = 780, bool closable = true)
    {
        _screen = redraw;
        var head = Cols([1, 0], H(title, 22, 0), closable ? B("✕", CloseScreen, tip: "Esc") : null);
        head.Margin = new(0, 0, 0, 8);
        var frame = CardOf(Rows([0, 1], head, body), Br("#FA1E1812"), Gold, 14);
        frame.MaxWidth = width; frame.MaxHeight = height; frame.Margin = new(16);
        _overlay.Children.Clear();
        _overlay.Children.Add(frame);
        _overlay.Visibility = Visibility.Visible;
    }

    void CloseScreen()
    {
        _overlay.Visibility = Visibility.Collapsed;
        _overlay.Children.Clear();
        _screen = null;
        Refresh();
    }

    void Redraw() { Refresh(); _screen?.Invoke(); }

    // ───────────── start and menu ─────────────
    readonly GameSettings _setup = new() { Seed = Random.Shared.Next(1, 100000) };

    void ShowStart()
    {
        var s = _setup;
        UIElement Choice<TV>(string label, (string name, TV value)[] options, Func<TV> get, Action<TV> set)
        {
            var row = Wrap();
            foreach (var (name, value) in options)
                row.Children.Add(B(T(name, 13, Equals(get(), value) ? Gold : Ink, Equals(get(), value)), () => { set(value); ShowStart(); }).With(b => { if (Equals(get(), value)) b.BorderBrush = Gold; }));
            return V(T(label, 12, Dim, top: 8), row);
        }
        var civs = Wrap();
        foreach (var c in Rules.Default.Civs.Values)
        {
            bool on = s.CivId == c.Id;
            var traits = c.Traits.Select(t => Rules.Default.Traits[t]).ToList();
            civs.Children.Add(B(V(Row(new Ellipse { Width = 12, Height = 12, Fill = Br(c.Color), Margin = new(0, 0, 6, 0) }, T(c.Name, 14, on ? Gold : Ink, true)), T(c.Leader, 11, Dim), T(string.Join(", ", traits.Select(t => t.Name)), 11.5)),
                () => { s.CivId = c.Id; ShowStart(); }, tip: string.Join("\n", traits.Select(t => $"{t.Name}: {Rules.Describe(t.Effects)}")))
                .With(b => { b.Width = 172; b.HorizontalContentAlignment = HorizontalAlignment.Left; if (on) b.BorderBrush = Gold; }));
        }
        var seed = new TextBox { Text = s.Seed.ToString(), Width = 90, Background = Back, Foreground = Ink, BorderBrush = Edge, Padding = new(4), CaretBrush = Ink, Margin = new(2) };
        seed.TextChanged += (_, _) => { if (int.TryParse(seed.Text, out int v)) s.Seed = v; };
        var options = V(
            Choice("World", [("Continents", "Continents"), ("Pangaea", "Pangaea"), ("Islands", "Islands")], () => s.MapType, v => s.MapType = v),
            Choice("Size", [("Small", 48), ("Standard", 64), ("Large", 84)], () => s.Width, v => { s.Width = v; s.Height = v * 5 / 8; }),
            Choice("Rivals", [("2", 2), ("3", 3), ("5", 5), ("7", 7)], () => s.Opponents, v => s.Opponents = v),
            Choice("Pace", [("Quick", 0.67), ("Normal", 1.0), ("Epic", 1.5)], () => s.Pace, v => { s.Pace = v; s.TurnLimit = (int)(320 * v); }),
            Choice("Difficulty", [("Gentle", 0), ("Fair", 1), ("Harsh", 2), ("Brutal", 3)], () => s.Difficulty, v => s.Difficulty = v),
            T("World seed", 12, Dim, top: 8), Row(seed, B("Random", () => { s.Seed = Random.Shared.Next(1, 100000); ShowStart(); })));
        var begin = B(T("Begin in the Stone Age", 18, Gold, true), () =>
        {
            try { _endShown = false; StartGame(Game.New(new GameSettings { Seed = s.Seed, Width = s.Width, Height = s.Height, MapType = s.MapType, Opponents = s.Opponents, CivId = s.CivId, Pace = s.Pace, Difficulty = s.Difficulty, TurnLimit = s.TurnLimit })); }
            catch (InvalidOperationException e) { MessageBox.Show(this, e.Message + " Try another seed, a bigger world or fewer rivals."); }
        }).With(b => { b.BorderBrush = Gold; b.Padding = new(24, 12, 24, 12); });
        var body = Rows([0, 1, 0], T("From the first campfire to the Iron Age. Hunt, gather, tell stories, settle down - and then invent everything else.", 14, Dim),
            Cols([1.35, 1], V(H("Choose a people"), civs), V(H("The world"), options).With(p => p.Margin = new(16, 0, 0, 0))), Row(begin, B("Load game", LoadDialog), _g != null ? B("Back to the game", CloseScreen) : null));
        Open("Dawn of Ages", body, ShowStart, 1000, 640, _g != null);
    }

    void ShowMenu()
    {
        if (_g == null) { ShowStart(); return; }
        var v = V(B("Back to the game", CloseScreen), B("Save game...", () => { SaveDialog(); CloseScreen(); }), B("Load game...", LoadDialog), B("New game", ShowStart), B("Quit", Close),
            H("Keys", 15),
            T("Left click: select, click again to cycle the stack.  Right click: move or attack.  Drag: move the map.  Wheel: zoom.\nNumpad: move one tile.  Enter: next / end turn.  Shift+Enter: end turn regardless.  Tab: next unit.\nY: tile yields.  G: grid.  C: centre.  Arrows: scroll.  F1-F6: screens.  F9: quick save.  F10: quick load.", 12.5, Dim));
        Open("Menu", v, ShowMenu, 620, 480);
    }

    void ShowVictory()
    {
        var ranks = V();
        foreach (var p in G.Civs.OrderByDescending(p => p.Alive ? G.Score(p) : 0))
            ranks.Children.Add(Row(T($"{(p.Alive ? G.Score(p) : 0),6}", 15, Gold), T("   " + G.Civ(p).Name + (p.Alive ? "" : " (vanished)"), 15, p == Me ? Gold : Ink)));
        bool won = G.S.Winner == Me.Id;
        Open(won ? "Victory" : "The age ends", V(T($"{G.Civ(G.P(G.S.Winner)).Name}: {G.S.Victory}", 18), H("Legacy"), ranks, B("Play on", CloseScreen), B("New game", ShowStart)), ShowVictory, 560, 560);
    }

    // ───────────── tech tree ─────────────
    double _techScroll = -1, _techScrollY;
    Canvas? _techCanvas;
    static readonly string[] LineColors = ["#E0B45C", "#62C4AE", "#E08468", "#A9C95A", "#A995E6", "#F0DC82", "#6CB0E8", "#E08ABF"];
    void ShowTechs()
    {
        const double boxW = TechLayout.BoxW, boxH = TechLayout.BoxH;
        var canvas = _techCanvas = new Canvas { Background = Brushes.Transparent };
        var techs = R.Techs.Values.ToList(); var plan = R.TechLayout;
        Point At(TechDef t) { var p = plan.At(t.Id); return new(p.X, p.Y); }
        canvas.Width = plan.Width; canvas.Height = plan.Height;
        double Start(int column) => column == 0 ? 8 : plan.ColumnX(column) - 14;

        int firstAncient = techs.Where(t => t.Era == Era.Ancient).Min(t => t.Depth);
        int lastPrehistoric = techs.Where(t => t.Era == Era.Prehistoric).Max(t => t.Depth);
        foreach (var (era, from, to, color) in new[] { ("Prehistoric Age", 0, firstAncient, "#18C98B4A"), ("The great transition", firstAncient, lastPrehistoric + 1, "#18A8C05A"), ("Ancient Age", lastPrehistoric + 1, techs.Max(t => t.Depth) + 1, "#18D8B25A") })
        {
            var band = new Rectangle { Width = Start(to) - Start(from), Height = canvas.Height, Fill = Br(color) };
            Canvas.SetLeft(band, Start(from)); canvas.Children.Add(band);
            var label = H(era, 17, 0); Canvas.SetLeft(label, Start(from) + 12); Canvas.SetTop(label, 4); canvas.Children.Add(label);
        }
        Path Line(TechLayout.Pt[] points, Brush stroke, double width, bool dashed) => new()
        {
            Data = new PathGeometry([new PathFigure(new(points[0].X, points[0].Y), [new PolyLineSegment(points.Skip(1).Select(q => new Point(q.X, q.Y)), true)], false)]),
            Stroke = stroke, StrokeThickness = width, StrokeLineJoin = PenLineJoin.Round, IsHitTestVisible = false,
            StrokeDashArray = dashed ? [4, 3] : null                                     // dashed: one of several ways
        };
        // Every technology's lines have one colour, so that they can be told apart where they cross; bright once it is known.
        static Brush Shade(string hex, double f) { var c = (Color)ColorConverter.ConvertFromString(hex); return Br($"#{(int)(c.R * f):X2}{(int)(c.G * f):X2}{(int)(c.B * f):X2}"); }
        var lineColor = techs.OrderBy(t => t.Depth).ThenBy(t => At(t).Y).Select((t, n) => (t.Id, n)).ToDictionary(x => x.Id, x => LineColors[x.n % LineColors.Length]);
        foreach (var piece in plan.Pieces.OrderBy(q => Me.Techs.Contains(q.From)))
            canvas.Children.Add(Line(piece.Points, Shade(lineColor[piece.From], Me.Techs.Contains(piece.From) ? 0.95 : 0.5), Me.Techs.Contains(piece.From) ? 1.8 : 1.3, piece.Dashed));
        // Pointing at a technology lights up what it needs and what it leads to.
        var lit = new Canvas { IsHitTestVisible = false }; canvas.Children.Add(lit);
        void Light(TechDef? t)
        {
            lit.Children.Clear();
            if (t == null) return;
            foreach (var c in techs.Where(c => plan.DrawnParents(c.Id).Contains(t.Id))) lit.Children.Add(Line(plan.PathOf(t.Id, c.Id), Good, 3, c.AnyOf.Contains(t.Id)));
            foreach (var r in plan.DrawnParents(t.Id)) lit.Children.Add(Line(plan.PathOf(r, t.Id), Brushes.White, 3, t.AnyOf.Contains(r)));
        }
        foreach (var t in techs)
        {
            bool known = Me.Techs.Contains(t.Id), can = G.CanResearch(Me, t.Id), now = Me.Researching == t.Id; int queued = Me.ResearchQueue.IndexOf(t.Id);
            var unlocks = R.UnlocksOf(t.Id);
            string line = known ? "known" : $"{N(G.TechCost(Me, t.Id))} insight" + (can ? $" - {Turns(G.TurnsToResearch(Me, t.Id))}" : "");
            var content = V(T((queued > 0 ? $"{queued + 1}. " : "") + t.Name, 12.5, known ? Good : can ? Ink : Dim, true), T(line, 10.5, now ? SciC : Dim));
            if (t.Mechanics.Length > 0) content.Children.Add(T("★ " + string.Join(", ", t.Mechanics.Select(Rules.MechanicName)), 10, Gold).With(x => { x.TextWrapping = TextWrapping.NoWrap; x.TextTrimming = TextTrimming.CharacterEllipsis; }));
            var box = new Border
            {
                Width = boxW, Height = boxH, CornerRadius = new(5), Padding = new(7, 4, 7, 4), Child = content, Cursor = known ? Cursors.Arrow : Cursors.Hand,
                Background = Br(known ? "#2B3A22" : now ? "#1F3C50" : queued >= 0 ? "#22303A" : can ? "#4A3A26" : "#241D15"),
                BorderBrush = now ? SciC : known ? Br("#557A3E") : can ? Gold : Edge, BorderThickness = new(now ? 2 : 1)
            };
            var tip = V(T(t.Name, 15, Gold, true), T(t.Desc, 12, Dim, top: 3));
            foreach (var l in unlocks) tip.Children.Add(T(l, 12.5, l[0] == '★' ? Gold : Ink, top: 1));
            var missing = t.Requires.Where(r => !Me.Techs.Contains(r)).Select(r => R.Techs[r].Name).ToList();
            if (missing.Count > 0) tip.Children.Add(T("Needs " + string.Join(", ", missing), 12, Bad, top: 4));
            if (t.AnyOf.Length > 0) tip.Children.Add(T("Needs one of " + string.Join(" or ", t.AnyOf.Select(r => R.Techs[r].Name)), 12, known || t.AnyOf.Any(Me.Techs.Contains) ? Good : Bad, top: 4));
            int teachers = Me.Met.Count(o => G.P(o).Alive && G.P(o).Techs.Contains(t.Id));
            if (!known && teachers > 0) tip.Children.Add(T($"{teachers} known people(s) have this: {Math.Min(35, teachers * 8)}% cheaper", 12, Good, top: 4));
            box.ToolTip = tip; ToolTipService.SetInitialShowDelay(box, 200); ToolTipService.SetShowDuration(box, 60000);
            box.MouseEnter += (_, _) => Light(t); box.MouseLeave += (_, _) => Light(null);
            box.MouseLeftButtonDown += (_, e) => { e.Handled = true; if (known) return; G.SetResearch(Me, t.Id); Redraw(); };
            var p = At(t); Canvas.SetLeft(box, p.X); Canvas.SetTop(box, p.Y);
            canvas.Children.Add(box);
        }
        var scroll = Scroll(canvas, true);
        if (_techScroll < 0 || _screen == null)
        {
            var focus = Me.Researching != null ? R.Techs[Me.Researching] : G.Researchable(Me).MinBy(t => t.Depth);
            _techScroll = focus == null ? 0 : Math.Max(0, At(focus).X - 420);
            _techScrollY = focus == null ? 0 : Math.Max(0, At(focus).Y - 330);
        }
        scroll.Loaded += (_, _) => { scroll.ScrollToHorizontalOffset(_techScroll); scroll.ScrollToVerticalOffset(_techScrollY); };
        scroll.ScrollChanged += (_, e) => { if (e.HorizontalChange != 0) _techScroll = scroll.HorizontalOffset; if (e.VerticalChange != 0) _techScrollY = scroll.VerticalOffset; };
        scroll.PreviewMouseWheel += (_, e) => 
        {
            if (Keyboard.Modifiers == ModifierKeys.Shift) scroll.ScrollToVerticalOffset(scroll.VerticalOffset - e.Delta); else scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset - e.Delta);
            e.Handled = true;
        };
        // Drag the background to look around.
        Point? grip = null;
        canvas.MouseLeftButtonDown += (_, e) => { grip = e.GetPosition(scroll); canvas.CaptureMouse(); };
        canvas.MouseLeftButtonUp += (_, _) => { grip = null; canvas.ReleaseMouseCapture(); };
        canvas.LostMouseCapture += (_, _) => grip = null;
        canvas.MouseMove += (_, e) =>
        {
            if (grip is not { } from) return;
            var now = e.GetPosition(scroll); grip = now;
            scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset + from.X - now.X); scroll.ScrollToVerticalOffset(scroll.VerticalOffset + from.Y - now.Y);
        };
        Open($"Technology - {Me.Techs.Count} of {R.Techs.Count} known", Rows([0, 1], T("Click a technology to research it; missing steps are queued automatically. Dashed lines are alternatives: one of them is enough. Point at a technology to light up its lines. Drag to move, wheel or Shift+wheel to scroll.", 12.5, Dim), scroll), ShowTechs, 4000, 4000);
    }

    // ───────────── city ─────────────
    string _buildTab = "Buildings";
    void ShowCity(City c)
    {
        if (!G.S.Cities.Contains(c) || c.Owner != Me.Id) { CloseScreen(); return; }
        var s = G.Stats(c);
        var mini = new MapView { Game = G, FocusCity = c };
        mini.RefreshVision();
        mini.TileClicked += t => { G.ToggleTile(c, t); Redraw(); };

        // left: what the city makes
        double need = G.GrowthNeeded(c); bool capped = c.Pop >= s.MaxPop;
        string grow = s.Angry > 0 && s.Surplus >= 0 ? "Too restless to grow" : capped ? $"Size limit {s.MaxPop} reached" : s.Surplus > 0 ? $"Grows in {Turns(Math.Max(1, Math.Ceiling((need - c.Food) / s.Surplus)))}" : s.Surplus < 0 ? "Starving!" : "Stagnant";
        var left = V(
            T($"{G.SizeName(c)} of size {c.Pop}" + (s.MaxPop < 99 ? $" (limit {s.MaxPop})" : ""), 15, Gold, true),
            Bar(c.Food / need, FoodC, $"Food {N(c.Food)}/{N(need)}  {Sign(s.Surplus)}"), T(grow, 12, s.Surplus < 0 ? Bad : capped ? ComC : Dim),
            T($"Food {N(s.Food)}, eaten {N(s.Eaten)}", 12.5, FoodC, top: 6), T($"Production {N(s.Production)}", 12.5, ProdC), T($"Commerce {N(s.Commerce)}", 12.5, ComC), T($"Research {N(s.Science)}", 12.5, SciC));
        if (G.Has(Me, Mechanic.Treasury)) left.Children.Add(T($"Gold {N(s.Gold)}, upkeep {N(s.Upkeep)}", 12.5, ComC));
        left.Children.Add(G.Has(Me, Mechanic.Culture)
            ? T($"Culture {Sign(s.Culture)} ({N(c.Culture)}{(G.NextCultureLevel(c) is { } nx ? "/" + N(nx) + " to expand" : "")})", 12.5, CulC)
            : T($"Culture: needs {G.TechFor(Mechanic.Culture)}", 12, Dim));
        left.Children.Add(T($"Health {s.Health} against {s.Unhealth} sickness" + (s.Unhealth > s.Health ? $": {s.Unhealth - s.Health} food lost" : ""), 12.5, s.Unhealth > s.Health ? Bad : Good, top: 6));
        left.Children.Add(G.Has(Me, Mechanic.Happiness)
            ? T($"Mood {s.Happy} happy, {s.Unhappy} unhappy" + (s.Angry > 0 ? $": {s.Angry} refuse to work" : ""), 12.5, s.Angry > 0 ? Bad : Good)
            : T($"Mood: no concern before {G.TechFor(Mechanic.Happiness)}", 12, Dim));
        left.Children.Add(T($"Defence +{s.Defense}%", 12.5));
        if (c.Religions.Count > 0) left.Children.Add(T("Faiths: " + string.Join(", ", c.Religions.Select(r => R.Religions[r].Name)), 12.5, CulC));
        var focus = Wrap(T("Citizens favour ", 12, Dim));
        foreach (var f in Enum.GetValues<Focus>()) focus.Children.Add(B(T(f.ToString(), 11.5, c.Focus == f ? Gold : Ink), () => { c.Focus = f; c.Locked.Clear(); Redraw(); }).With(b => b.Padding = new(6, 2, 6, 2)));
        left.Children.Add(focus);
        if (c.Locked.Count > 0) left.Children.Add(B($"Release {c.Locked.Count} fixed tile(s)", () => { c.Locked.Clear(); Redraw(); }));
        if (G.Has(Me, Mechanic.Specialists))
        {
            left.Children.Add(H("Specialists", 14));
            foreach (var sp in R.Specialists.Values.Where(x => s.Slots.GetValueOrDefault(x.Id) > 0 || c.Settled.ContainsKey(x.Id)))
            {
                int n = c.Specialists.GetValueOrDefault(sp.Id), max = s.Slots.GetValueOrDefault(sp.Id);
                left.Children.Add(Row(Icon(sp.Icon, 14), T($" {sp.Name} {n}/{max}" + (c.Settled.TryGetValue(sp.Id, out int g) ? $" +{g} great" : "") + " ", 12.5).With(t => t.ToolTip = Rules.Describe(sp.Effects)),
                    B("−", () => { G.ChangeSpecialist(c, sp.Id, -1); Redraw(); }, n > 0).With(b => b.Padding = new(7, 0, 7, 0)), B("+", () => { G.ChangeSpecialist(c, sp.Id, 1); Redraw(); }, n < max).With(b => b.Padding = new(7, 0, 7, 0))));
            }
            if (s.Slots.Count == 0) left.Children.Add(T("No building offers a place for specialists yet.", 12, Dim));
            left.Children.Add(Bar(c.GreatPoints / G.GreatPersonCost(Me), CulC, $"Great person {N(c.GreatPoints)}/{N(G.GreatPersonCost(Me))}", 16));
        }
        left.Children.Add(H($"Buildings ({c.Buildings.Count})", 14));
        foreach (var b in c.Buildings.Select(b => R.Buildings[b]).OrderByDescending(b => b.IsWonder).ThenBy(b => b.Name))
        {
            bool idle = s.Idle.Contains(b.Id);
            var t = T((b.Kind == BuildingKind.World ? "★ " : "") + b.Name + (idle ? " (idle)" : ""), 12.5, idle ? Bad : b.IsWonder ? Gold : Ink);
            t.ToolTip = BuildingTip(b, c); left.Children.Add(t);
        }

        // right: production
        var queue = V();
        if (c.Queue.Count == 0) queue.Children.Add(T("Nothing is being made. Pick something below.", 13, ComC));
        for (int i = 0; i < c.Queue.Count; i++)
        {
            int k = i; var item = c.Queue[i]; double cost = G.ItemCost(item), per = G.ProductionFor(c, item);
            UIElement info = i == 0 && !Game.IsProcess(item) ? Bar(c.Production / cost, ProdC, $"{G.ItemName(item)}  {N(c.Production)}/{N(cost)}  ({Turns(G.TurnsToBuild(c, item))}, {N(per)}/turn)", 22) : T($"{i + 1}. {G.ItemName(item)}", 13);
            queue.Children.Add(Cols([1, 0, 0], info, i > 0 ? B("▲", () => { c.Queue.RemoveAt(k); c.Queue.Insert(k - 1, item); Redraw(); }).With(b => b.Padding = new(6, 1, 6, 1)) : null, B("✕", () => { c.Queue.RemoveAt(k); Redraw(); }).With(b => b.Padding = new(6, 1, 6, 1))));
        }
        var rush = Row();
        if (Me.Civics.Values.Any(v => R.Civics[v].AllowPopRush)) rush.Children.Add(B($"Drive the slaves ({G.PopRushCost(c)} population)", () => { G.PopRush(c); Redraw(); }, G.CanPopRush(c), "Finishes next turn, but causes lasting unhappiness"));
        if (G.Knows(Me, "taxation")) rush.Children.Add(B($"Hurry ({G.GoldRushCost(c)} gold)", () => { G.GoldRush(c); Redraw(); }, G.CanGoldRush(c), "Finishes next turn"));
        rush.Children.Add(B(T(c.AutoBuild ? "Governor: on" : "Governor: off", 12.5, c.AutoBuild ? Gold : Ink), () =>
        {
            c.AutoBuild = !c.AutoBuild;
            if (c.AutoBuild && c.Queue.Count == 0 && new AiPlayer(G, Me).ChooseProduction(c) is { } pick) c.Queue.Add(pick);
            Redraw();
        }, tip: "Lets a governor choose what to make whenever the queue runs empty"));

        var tabs = Row();
        foreach (var name in new[] { "Buildings", "Units", "Wonders", "Not yet" }) tabs.Children.Add(B(T(name, 13, _buildTab == name ? Gold : Ink), () => { _buildTab = name; Redraw(); }).With(b => { if (_buildTab == name) b.BorderBrush = Gold; }));
        var list = V();
        if (_buildTab == "Not yet")
            foreach (var b in R.Buildings.Values.Where(b => !b.Auto && !c.Buildings.Contains(b.Id) && G.Knows(Me, b.Tech) && !c.Queue.Contains("b:" + b.Id)).Select(b => (d: (Def)b, id: "b:" + b.Id)).Concat(R.Units.Values.Where(u => u.IsBuildable && G.Knows(Me, u.Tech) && !G.IsOutdated(c, u)).Select(u => (d: (Def)u, id: "u:" + u.Id))))
            {
                if (G.WhyNotBuild(c, b.id) is not { } why) continue;
                var row = Cols([1, 1.2], T(b.d.Name, 12.5, Dim), T(why, 12, Bad)); row.ToolTip = b.d is BuildingDef bd ? BuildingTip(bd, c) : UnitTip((UnitDef)b.d); row.Margin = new(4, 2, 4, 2); row.Background = Brushes.Transparent;
                list.Children.Add(row);
            }
        else foreach (var item in G.Buildable(c).Where(i => !c.Queue.Contains(i) || Game.IsUnit(i)))
            {
                bool unit = Game.IsUnit(item), process = Game.IsProcess(item); var b = Game.IsBuilding(item) ? R.Buildings[item[2..]] : null;
                string tab = unit ? "Units" : b is { IsWonder: true } ? "Wonders" : "Buildings";
                if (tab != _buildTab) continue;
                string sum = unit ? UnitLine(R.Units[item[2..]]) : b != null ? BuildingLine(b, c) : "Half of the production is converted";
                var label = Cols([1, -70], V(Row(unit ? Icon(R.Units[item[2..]].Icon + " ", 14) : null, T(G.ItemName(item), 13.5, b is { IsWonder: true } ? Gold : Ink, true)), T(sum, 11.5, Dim)), process ? null : V(T(Turns(G.TurnsToBuild(c, item)), 12, ProdC), T(N(G.ItemCost(item)), 10.5, Dim)));
                list.Children.Add(B(label, () =>
                {
                    if (c.Queue.Count > 0 && Game.IsProcess(c.Queue[0])) c.Queue.Clear();
                    bool front = Keyboard.Modifiers == ModifierKeys.Control;
                    G.Enqueue(c, item, front); Redraw();
                }, tip: unit ? UnitTip(R.Units[item[2..]]) : b != null ? BuildingTip(b, c) : null).With(x => { x.HorizontalContentAlignment = HorizontalAlignment.Stretch; x.Margin = new(1); }));
            }
        if (list.Children.Count == 0) list.Children.Add(T("Nothing here at the moment.", 12.5, Dim));
        var right = Rows([0, 0, 0, 1], V(H("Production", 15, 0), queue), rush, tabs, Scroll(list));

        var mine = G.CitiesOf(Me).ToList(); int at = mine.IndexOf(c);
        var nav = Row(B("◀", () => ShowCity(mine[(at + mine.Count - 1) % mine.Count]), mine.Count > 1), B("▶", () => ShowCity(mine[(at + 1) % mine.Count]), mine.Count > 1),
            T("  Click tiles to fix citizens on them. Ctrl+click an item to build it first.", 12, Dim));
        var body = Rows([1, 0], Cols([-270, 1, -410], Scroll(left), new Border { Child = mini, Margin = new(10, 0, 10, 0), BorderBrush = Edge, BorderThickness = new(1) }, right), nav);
        Open(c.Name, body, () => ShowCity(c), 1500, 900);
    }

    // ───────────── descriptions ─────────────
    string ResourceNames(IEnumerable<string> ids, string join) => string.Join(join, ids.Select(r => R.Resources[r].Name));
    static string Count(int n) => n == 1 ? "1 here" : $"{n} here";
    string BuildingLine(BuildingDef b, City c)
    {
        var l = new List<string>();
        if (b.Provides.Length > 0) l.Add("makes " + ResourceNames(b.Provides, ", ") + (b.Provides.All(G.Of(Me).HasResource) ? " (we have it already)" : string.Concat(b.Provides.Where(r => R.Resources[r].Effects.Count > 0).Select(r => $" ({Rules.Describe(R.Resources[r].Effects)} in every city)"))));
        if (b.Effects.Count > 0) l.Add(Rules.Describe(b.Effects));
        if (b.PerPop.Count > 0) l.Add(Rules.Describe(b.PerPop) + " per citizen");
        foreach (var t in b.Tiles) l.Add($"{R.Describe(t)} ({Count(G.TilesFor(c, t))})");
        if (b.Empire.Count > 0) l.Add("everywhere: " + Rules.Describe(b.Empire));
        if (G.Rival(c, b) is { } rival) l.Add("REPLACES " + rival.Name);
        return string.Join("; ", l);
    }
    StackPanel BuildingTip(BuildingDef b, City? c = null)
    {
        var e = G.Of(Me);
        var v = V(T(b.Name, 15, Gold, true));
        void L(string s, Brush? c = null) => v.Children.Add(T(s, 12.5, c, top: 2));
        if (b.Desc != "") L(b.Desc, Dim);
        if (b.IsWonder) L(b.Kind == BuildingKind.World ? "World wonder: only one can ever exist" : "National wonder: one per people", ComC);
        if (b.All.Length > 0) L("Needs " + ResourceNames(b.All, " and "), b.All.All(e.HasResource) ? Good : Bad);
        if (b.Any.Length > 0) L("Needs any of " + ResourceNames(b.Any, ", "), b.Any.Any(e.HasResource) ? Good : Bad);
        if (b.Near.Length > 0) L("Needs nearby " + string.Join(" or ", b.Near));
        if (b.Requires.Length > 0) L("Needs " + string.Join(", ", b.Requires.Select(r => R.Buildings[r].Name)));
        if (b.Provides.Length > 0) L("Makes " + ResourceNames(b.Provides, ", ") + string.Concat(b.Provides.Where(r => R.Resources[r].Effects.Count > 0).Select(r => $" ({Rules.Describe(R.Resources[r].Effects)} in every city)")), ComC);
        if (b.Effects.Count > 0) L(Rules.Describe(b.Effects));
        if (b.PerPop.Count > 0) L("Per citizen: " + Rules.Describe(b.PerPop) + (c != null ? $" (now {Rules.Describe(Times(b.PerPop, c.Pop))})" : ""));
        foreach (var t in b.Tiles) L(R.Describe(t) + (c != null ? $" ({Count(G.TilesFor(c, t))})" : ""));
        if (b.Group != null) L($"{b.Group}: a city has room for only one of " + string.Join(", ", R.Buildings.Values.Where(o => o.Group == b.Group).Select(o => o.Name)), ComC);
        if (c != null && G.Rival(c, b) is { } rival) L($"Building this tears down {rival.Name}", Bad);
        if (b.Empire.Count > 0) L("In every city: " + Rules.Describe(b.Empire));
        foreach (var (r, fx) in b.With) L($"With {R.Resources[r].Name}: {Rules.Describe(fx)}", e.HasResource(r) ? Good : Dim);
        foreach (var (r, n) in b.Speed) L($"Built {n}% faster with {R.Resources[r].Name}", e.HasResource(r) ? Good : Dim);
        if (b.Slots.Count > 0) L("Places for " + string.Join(", ", b.Slots.Select(x => $"{x.Value} {R.Specialists[x.Key].Name}")));
        var users = b.Provides.SelectMany(Users).Distinct().Take(12).ToList();
        if (users.Count > 0) L("Its goods are used by " + string.Join(", ", users), Dim);
        return v;
    }
    static Effects Times(Effects fx, double n) { var r = new Effects(); r.Add(fx, n); return r; }
    IEnumerable<string> Users(string res) => R.Buildings.Values.Where(b => b.All.Contains(res) || b.Any.Contains(res) || b.With.ContainsKey(res) || b.Speed.ContainsKey(res)).Select(b => b.Name)
        .Concat(R.Units.Values.Where(u => u.All.Contains(res) || u.Any.Contains(res)).Select(u => u.Name));
    static string UnitLine(UnitDef u) => (u.Strength > 0 ? $"strength {N(u.Strength)}, " : "") + $"moves {u.Moves}" + (u.Can(Ability.Found) ? ", founds settlements, costs 1 population" : u.Can(Ability.Work) ? ", improves land" : "");
    StackPanel UnitTip(UnitDef u)
    {
        var e = G.Of(Me);
        var v = V(Row(Icon(u.Icon + " ", 16), T(u.Name, 15, Gold, true)), T($"{u.Class}. {UnitLine(u)}", 12.5));
        void L(string s, Brush? c = null) => v.Children.Add(T(s, 12.5, c, top: 2));
        if (u.All.Length > 0) L("Needs " + ResourceNames(u.All, " and "), u.All.All(e.HasResource) ? Good : Bad);
        if (u.Any.Length > 0) L("Needs any of " + ResourceNames(u.Any, ", "), u.Any.Any(e.HasResource) ? Good : Bad);
        foreach (var (k, n) in u.Vs) L($"+{n}% against {k.ToString().ToLower()}");
        foreach (var (k, n) in u.Terrain) L($"+{n}% defending in {k}");
        if (u.CityAttack > 0) L($"+{u.CityAttack}% attacking cities");
        if (u.CityDefense > 0) L($"+{u.CityDefense}% defending cities");
        if (u.Breach > 0) L($"Ignores {u.Breach}% of city defences");
        if (u.FirstStrikes > 0) L($"{u.FirstStrikes} first strike(s)");
        if (u.Withdraw > 0) L($"{u.Withdraw}% chance to escape a lost attack");
        if (u.Cargo > 0) L($"Carries {u.Cargo} unit(s)");
        if (u.Hunt != default) L($"Hunting yields {Yields(u.Hunt)}");
        if (u.Tames != null) L($"Can be captured alive: {R.Resources[u.Tames].Name}", Good);
        if (u.Upgrade != null) L("Upgrades to " + R.Units[u.Upgrade].Name, Dim);
        return v;
    }

    // ───────────── society ─────────────
    void ShowCivics()
    {
        var v = V();
        if (G.Has(Me, Mechanic.Government))
        {
            v.Children.Add(T($"Changing civics costs one turn of anarchy.  Current civic upkeep: {N(G.CivicUpkeep(Me))} gold per turn.", 12.5, Dim));
            foreach (var cat in R.CivicCategories)
            {
                var row = Wrap();
                foreach (var c in R.Civics.Values.Where(c => c.Category == cat))
                {
                    bool on = Me.Civics[cat] == c.Id, known = G.Knows(Me, c.Tech);
                    row.Children.Add(B(V(T(c.Name, 13.5, on ? Gold : Ink, true), T(CivicText(c), 11.5, known ? Ink : Dim), T(known ? $"upkeep {c.Upkeep}" : "Needs " + R.Techs[c.Tech!].Name, 10.5, known ? Dim : Bad)),
                        () => { G.Adopt(Me, [c.Id]); Redraw(); }, on || G.CanAdopt(Me, c)).With(b => { b.Width = 182; b.MinHeight = 84; b.HorizontalContentAlignment = HorizontalAlignment.Left; b.VerticalAlignment = VerticalAlignment.Stretch; if (on) { b.BorderBrush = Gold; b.Background = Br("#4A3A22"); } }));
                }
                v.Children.Add(H(cat, 15, 8)); v.Children.Add(row);
            }
        }
        else v.Children.Add(T($"Civics need {G.TechFor(Mechanic.Government)}.", 13, Dim));
        v.Children.Add(H("Religion", 17, 14));
        if (G.Has(Me, Mechanic.Religion))
        {
            v.Children.Add(T("A state religion gives +1 happiness in every city that follows it, and rulers of the same faith like each other.", 12.5, Dim));
            var row = Wrap(B(T("No state religion", 13, Me.StateReligion == null ? Gold : Ink), () => { G.Convert(Me, null); Redraw(); }, Me.StateReligion == null || G.CanConvert(Me, null)));
            foreach (var r in R.Religions.Values)
            {
                bool founded = G.S.ReligionsFounded.TryGetValue(r.Id, out int holy), on = Me.StateReligion == r.Id;
                int n = G.CitiesOf(Me).Count(c => c.Religions.Contains(r.Id));
                string where = !founded ? "Founded by the first to learn " + R.Techs[r.Tech].Name : $"Holy city: {G.FindCity(holy)?.Name ?? "lost"}. Followed in {n} of our cities";
                row.Children.Add(B(V(Row(Icon(r.Icon + " ", 15, Br(r.Color)), T(r.Name, 13.5, on ? Gold : Ink, true)), T(where, 11.5, Dim)), () => { G.Convert(Me, r.Id); Redraw(); }, on || G.CanConvert(Me, r.Id)).With(b => { b.Width = 250; b.HorizontalContentAlignment = HorizontalAlignment.Left; if (on) b.BorderBrush = Gold; }));
            }
            v.Children.Add(row);
        }
        else v.Children.Add(T($"Organised faith needs {G.TechFor(Mechanic.Religion)}.", 13, Dim));
        Open("Society", Scroll(v), ShowCivics, 1240, 860);
    }
    static string CivicText(CivicDef c) => string.Join(". ", new[] { c.Desc.TrimEnd('.'), Rules.Describe(c.Effects) }.Where(s => s != ""));

    // ───────────── diplomacy ─────────────
    int _talkTo = -1; string? _give, _take; int _giveGold, _takeGold; string _reply = "";
    void ShowDiplomacy()
    {
        var met = G.Civs.Where(p => p.Id != Me.Id && Me.Met.Contains(p.Id)).ToList();
        if (met.Count == 0) { Open("Diplomacy", T("We have not met anyone yet. Keep exploring.", 14, Dim), ShowDiplomacy, 700, 300); return; }
        if (met.All(p => p.Id != _talkTo)) _talkTo = met[0].Id;
        var list = V();
        foreach (var p in met)
        {
            string state = !p.Alive ? "vanished" : G.AtWar(Me.Id, p.Id) ? "AT WAR" : G.AttitudeText(p, Me) + (Me.OpenBorders.Contains(p.Id) ? ", open borders" : "");
            list.Children.Add(B(Row(new Ellipse { Width = 14, Height = 14, Fill = Br(G.Civ(p).Color), Margin = new(0, 0, 8, 0) }, V(T(G.Civ(p).Name, 14, p.Id == _talkTo ? Gold : Ink, true), T(state, 11.5, G.AtWar(Me.Id, p.Id) ? Bad : Dim))),
                () => { _talkTo = p.Id; _give = _take = null; _giveGold = _takeGold = 0; _reply = ""; Redraw(); }).With(b => { b.HorizontalContentAlignment = HorizontalAlignment.Left; if (p.Id == _talkTo) b.BorderBrush = Gold; }));
        }
        var o = G.P(_talkTo); var civ = G.Civ(o);
        var v = V(T(civ.Leader, 18, Gold, true), T($"{civ.Name} - {string.Join(", ", civ.Traits.Select(t => R.Traits[t].Name))}", 12.5, Dim),
            T($"{G.EraOf(o)} Age, {o.Techs.Count} technologies, {G.CitiesOf(o).Count()} settlements, score {G.Score(o)}" + (o.StateReligion != null ? $", follows {R.Religions[o.StateReligion].Name}" : ""), 12.5, top: 3));
        double ratio = G.Power(o) / G.Power(Me);
        v.Children.Add(T("Their warriors are " + (ratio > 1.6 ? "far stronger than ours" : ratio > 1.15 ? "stronger than ours" : ratio > 0.85 ? "our equals" : "weaker than ours"), 12.5, ratio > 1.15 ? Bad : Ink));
        if (_reply != "") v.Children.Add(T("\"" + _reply + "\"", 14, ComC, top: 8));
        if (!o.Alive) { }
        else if (G.AtWar(Me.Id, o.Id)) v.Children.Add(B("Offer peace", () => { if (G.AcceptsPeace(o, Me)) { G.MakePeace(Me, o); _reply = "Let the killing end."; } else _reply = "Not while we can still fight."; Redraw(); }, G.CanTalk(Me, o)));
        else
        {
            string? noWar = G.WhyNotWar(Me, o);
            bool borders = G.Has(Me, Mechanic.OpenBorders);
            v.Children.Add(Row(
                B("Declare war", () => { if (MessageBox.Show(this, $"Declare war on {G.NameOf(o.Id)}?", "War", MessageBoxButton.YesNo) == MessageBoxResult.Yes) { G.DeclareWar(Me, o); _reply = "You will regret this."; } Redraw(); }, noWar == null, noWar),
                Me.OpenBorders.Contains(o.Id) ? null : B("Ask for open borders", () => { _reply = G.AcceptsBorders(o, Me) && G.SignBorders(Me, o) ? "Your people may walk our paths." : "We would rather keep our paths to ourselves."; Redraw(); }, borders, borders ? null : "Needs " + G.TechFor(Mechanic.OpenBorders))));
            v.Children.Add(H("Trade", 16));
            if (!G.Has(Me, Mechanic.ResourceTrade) || !G.Has(o, Mechanic.ResourceTrade)) v.Children.Add(T($"Both peoples need {G.TechFor(Mechanic.ResourceTrade)} to trade.", 13, Dim));
            else
            {
                UIElement Side(string title, Player from, Player to, string? chosen, Action<string?> set, int gold, Action<int> setGold)
                {
                    var w = Wrap();
                    foreach (var id in G.Tradeable(from, to))
                    {
                        bool has = G.Of(to).HasResource(id); int n = G.Of(from).Resources[id];
                        w.Children.Add(B(Row(Icon(R.Resources[id].Icon + " ", 13, ComC), T($"{R.Resources[id].Name} ×{n}", 12, chosen == id ? Gold : has ? Dim : Ink)), () => { set(chosen == id ? null : id); _reply = ""; Redraw(); },
                            tip: (R.Resources[id].Effects.Count > 0 ? Rules.Describe(R.Resources[id].Effects) + " in every city. " : "") + (has ? "The other side already has this." : "The other side lacks this.")).With(b => { b.Padding = new(6, 2, 6, 2); if (chosen == id) b.BorderBrush = Gold; }));
                    }
                    var goldRow = G.Has(from, Mechanic.Treasury) ? Row(B("−", () => { setGold(Math.Max(0, gold - 1)); Redraw(); }).With(b => b.Padding = new(7, 1, 7, 1)), T($" {gold} gold per turn ", 12.5, ComC), B("+", () => { setGold(gold + 1); Redraw(); }).With(b => b.Padding = new(7, 1, 7, 1))) : null;
                    return Rows([0, 1, 0], T(title, 13, Gold, true), Scroll(w), goldRow);
                }
                v.Children.Add(Cols([1, 1], Side("We give", Me, o, _give, x => _give = x, _giveGold, x => _giveGold = x), Side("They give", o, Me, _take, x => _take = x, _takeGold, x => _takeGold = x)).With(g => g.Height = 260));
                var deal = new Deal { A = Me.Id, B = o.Id, FromA = _give, FromB = _take, GoldFromA = _giveGold, GoldFromB = _takeGold };
                var why = G.WhyNotDeal(deal);
                v.Children.Add(Row(B("Propose", () =>
                {
                    if (G.AcceptsDeal(deal)) { G.SignDeal(deal); _reply = "A fair exchange."; _give = _take = null; _giveGold = _takeGold = 0; }
                    else _reply = G.DealBalanceForB(deal) > -2 ? "Almost. Offer a little more." : "You insult us.";
                    Redraw();
                }, why == null, why), T(why ?? "  Deals last 25 turns.", 12, Dim)));
            }
            var deals = G.S.Deals.Where(d => d.A == Me.Id && d.B == o.Id || d.A == o.Id && d.B == Me.Id).ToList();
            foreach (var d in deals)
            {
                bool a = d.A == Me.Id;
                v.Children.Add(Row(T($"We give {G.DescribeSide(a ? d.FromA : d.FromB, a ? d.GoldFromA : d.GoldFromB)} for {G.DescribeSide(a ? d.FromB : d.FromA, a ? d.GoldFromB : d.GoldFromA)}, {Turns(d.Until - G.S.Turn)} left ", 12.5), B("Cancel", () => { G.CancelDeal(d); Redraw(); }).With(b => b.Padding = new(6, 1, 6, 1))));
            }
        }
        Open("Diplomacy", Cols([-220, 1], Scroll(list), Scroll(v).With(x => x.Margin = new(14, 0, 0, 0))), ShowDiplomacy, 1080, 760);
    }

    void ShowOffer(Offer offer)
    {
        var from = G.P(offer.From); var civ = G.Civ(from);
        string text = offer.Kind switch
        {
            OfferKind.Peace => "Enough blood has been spilled. Shall we have peace?",
            OfferKind.OpenBorders => "Let our people travel freely through each other's lands.",
            _ => $"We offer {G.DescribeSide(offer.Deal!.FromB, offer.Deal.GoldFromB)} in exchange for {G.DescribeSide(offer.Deal.FromA, offer.Deal.GoldFromA)}."
        };
        string? why = offer.Kind == OfferKind.Trade ? G.WhyNotDeal(offer.Deal!) : null;
        void Answer(bool yes) { G.AnswerOffer(offer, yes); if (G.S.Offers.Count > 0) { Refresh(); ShowOffer(G.S.Offers[0]); } else CloseScreen(); }
        Open($"{civ.Leader} of {G.NameOf(from.Id)}", V(T(text, 16), T($"Attitude: {G.AttitudeText(from, Me)}", 12.5, Dim, top: 6), Row(B("Accept", () => Answer(true), why == null, why), B("Decline", () => Answer(false)))), () => ShowOffer(offer), 560, 260);
    }

    // ───────────── resources and empire ─────────────
    void ShowResources()
    {
        var e = G.Of(Me);
        var v = V(T("Map resources need the right improvement inside your borders. Workshops turn them into goods, which other workshops and units need in turn. One copy supplies every city; extra copies can be traded.", 12.5, Dim));
        foreach (var kind in Enum.GetValues<ResourceKind>())
        {
            var w = Wrap();
            foreach (var r in R.Resources.Values.Where(r => r.Kind == kind).OrderByDescending(r => e.HasResource(r.Id)).ThenBy(r => r.Name))
            {
                int n = e.Resources.GetValueOrDefault(r.Id);
                bool known = kind == ResourceKind.Manufactured ? R.Buildings.Values.Any(b => b.Provides.Contains(r.Id) && G.Knows(Me, b.Tech)) : G.Knows(Me, r.Reveal);
                if (!known && n <= 0) continue;
                int waiting = kind == ResourceKind.Manufactured ? 0 : G.Map.Tiles.Count(t => t.Resource == r.Id && t.Owner == Me.Id && !G.IsConnected(Me, t));
                string sub = n > 0 ? $"{n} available" : waiting > 0 ? "in our land, not connected" : kind == ResourceKind.Manufactured ? "could be made" : "none";
                w.Children.Add(CardOf(Row(Icon(r.Icon + " ", 18, Br(n > 0 ? "#E8CF5A" : "#7A6E58")), V(T(r.Name, 12.5, n > 0 ? Ink : Dim, true), T(sub, 10.5, n > 0 ? Good : waiting > 0 ? ComC : Dim))), n > 0 ? CardLight : Card, pad: 5)
                    .With(b => { b.Width = 186; b.ToolTip = ResourceTip(r); ToolTipService.SetInitialShowDelay(b, 200); }));
            }
            if (w.Children.Count == 0) continue;
            v.Children.Add(H(kind.ToString(), 15)); v.Children.Add(w);
        }
        Open($"Resources - {e.Resources.Count(r => r.Value > 0)} kinds available", Scroll(v), ShowResources, 1220, 860);
    }

    StackPanel ResourceTip(ResourceDef r)
    {
        var v = V(Row(Icon(r.Icon + " ", 17, ComC), T(r.Name, 15, Gold, true)));
        void L(string s, Brush? c = null) => v.Children.Add(T(s, 12.5, c, top: 2));
        if (r.Effects.Count > 0) L("In every city: " + Rules.Describe(r.Effects), Good);
        if (r.Reveal != null) L("Revealed by " + R.Techs[r.Reveal].Name);
        if (r.By.Length > 0) L($"Tile +{Yields(r.Yield)}; connected by {string.Join(" or ", r.By.Select(b => R.Improvements[b].Name))} for +{Yields(r.Improved)}");
        foreach (var b in R.Buildings.Values.Where(b => b.Provides.Contains(r.Id)))
            L($"Made by {b.Name}" + (b.All.Length > 0 ? " from " + ResourceNames(b.All, " and ") : "") + (b.Any.Length > 0 ? (b.All.Length > 0 ? " plus any of " : " from any of ") + ResourceNames(b.Any, ", ") : ""), ComC);
        if (R.Units.Values.Where(u => u.Tames == r.Id).ToList() is { Count: > 0 } wild) L("Can be captured from " + string.Join(", ", wild.Select(u => u.Name)));
        var users = Users(r.Id).ToList();
        L(users.Count > 0 ? "Used by " + string.Join(", ", users) : "Not used by any building or unit", Dim);
        return v;
    }

    void ShowEmpire()
    {
        var v = V();
        double[] w = [1.3, 0.6, 0.7, 0.8, 0.8, 0.7, 0.8, 0.8, 1.8];
        Grid Line(Brush b, bool bold, params string[] cells) => Cols(w, cells.Select(c => (UIElement)T(c, 12.5, b, bold)).ToArray()).With(g => g.Margin = new(4, 3, 4, 3));
        v.Children.Add(Line(Gold, true, "Settlement", "Size", "Food", "Production", "Research", "Gold", "Culture", "Mood", "Making"));
        foreach (var c in G.CitiesOf(Me).ToList())
        {
            var s = G.Stats(c); string mood = G.Has(Me, Mechanic.Happiness) ? (s.Happy - s.Unhappy).ToString("+0;-0;0") : "-";
            var line = Line(Ink, false, c.Name + (c.Id == Me.CapitalId ? " ★" : ""), c.Pop.ToString(), Sign(s.Surplus), N(s.Production), N(s.Science), N(s.Gold - s.Upkeep), N(s.Culture), mood, c.Queue.Count == 0 ? "nothing" : Game.IsProcess(c.Queue[0]) ? G.ItemName(c.Queue[0]) : $"{G.ItemName(c.Queue[0])} ({G.TurnsToBuild(c, c.Queue[0])})");
            v.Children.Add(B(line, () => ShowCity(c)).With(b => { b.HorizontalContentAlignment = HorizontalAlignment.Stretch; b.Padding = new(0); }));
        }
        if (G.Has(Me, Mechanic.Treasury))
        {
            v.Children.Add(H("Treasury", 16));
            double tax = G.CitiesOf(Me).Sum(c => G.Stats(c).Gold), upkeep = G.CitiesOf(Me).Sum(c => G.Stats(c).Upkeep);
            v.Children.Add(T($"Cities {Sign(tax)}    City upkeep {Sign(-upkeep)}    Units {Sign(-G.UnitUpkeep(Me))}    Civics {Sign(-G.CivicUpkeep(Me))}    Trade {Sign(G.DealIncome(Me))}    Total {Sign(G.GoldPerTurn(Me))} per turn", 13));
        }
        v.Children.Add(H("Peoples of the world", 16));
        foreach (var p in G.Civs.Where(p => p == Me || Me.Met.Contains(p.Id)).OrderByDescending(p => p.Alive ? G.Score(p) : 0))
            v.Children.Add(Row(new Ellipse { Width = 12, Height = 12, Fill = Br(G.Civ(p).Color), Margin = new(4, 0, 8, 0) }, T($"{G.Civ(p).Name}: " + (p.Alive ? $"score {G.Score(p)}, {p.Techs.Count} technologies, {G.CitiesOf(p).Count()} settlements" : "vanished"), 13, p == Me ? Gold : Ink)));
        v.Children.Add(H("Wonders of the world", 16));
        var wonders = G.S.WondersBuilt.Select(x => $"{R.Buildings[x.Key].Name} ({(G.FindCity(x.Value) is { } c ? Me.Met.Contains(c.Owner) || c.Owner == Me.Id ? c.Name : "a distant land" : "lost")})").ToList();
        v.Children.Add(T(wonders.Count == 0 ? "None yet." : string.Join(", ", wonders), 13));
        v.Children.Add(T($"\nBeasts hunted: {Me.AnimalsHunted}    Enemies slain: {Me.Kills}    The age ends on turn {G.S.Settings.TurnLimit} ({Game.YearText(G.S.Settings.TurnLimit)}); conquest or 55% of all land wins earlier.", 12.5, Dim));
        Open(G.Civ(Me).Name, Scroll(v), ShowEmpire, 1100, 780);
    }

    // ───────────── encyclopaedia ─────────────
    string _pediaKind = "Resources", _pediaId = "";
    void ShowPedia()
    {
        Dictionary<string, Def[]> all = new()
        {
            ["Resources"] = [.. R.Resources.Values], ["Buildings"] = [.. R.Buildings.Values.Where(b => b.Kind == BuildingKind.Normal)], ["Wonders"] = [.. R.Buildings.Values.Where(b => b.IsWonder && !b.Auto)],
            ["Units"] = [.. R.Units.Values.Where(u => u.Class != UnitClass.Animal)], ["Animals"] = [.. R.Units.Values.Where(u => u.Class == UnitClass.Animal)], ["Technologies"] = [.. R.Techs.Values], ["Civics"] = [.. R.Civics.Values], ["Improvements"] = [.. R.Improvements.Values]
        };
        var tabs = Wrap();
        foreach (var k in all.Keys) tabs.Children.Add(B(T(k, 13, k == _pediaKind ? Gold : Ink), () => { _pediaKind = k; _pediaId = ""; Redraw(); }).With(b => { if (k == _pediaKind) b.BorderBrush = Gold; }));
        var defs = all[_pediaKind].OrderBy(d => d.Name).ToList();
        var now = defs.FirstOrDefault(d => d.Id == _pediaId) ?? defs[0];
        var detail = new Border();
        void Show(Def d)
        {
            _pediaId = d.Id;
            string? tech = d switch { BuildingDef b => b.Tech, UnitDef u => u.Tech, CivicDef c => c.Tech, ImprovementDef i => i.Tech, _ => null };
            StackPanel v = d switch
            {
                ResourceDef r => ResourceTip(r), BuildingDef b => BuildingTip(b), UnitDef u => UnitTip(u),
                TechDef t => V([T(t.Name, 15, Gold, true), T($"{t.Era} Age. {N(G.TechCost(Me, t.Id))} insight. {t.Desc}", 12.5, Dim), T(t.Requires.Length > 0 ? "Needs " + string.Join(", ", t.Requires.Select(x => R.Techs[x].Name)) + (t.AnyOf.Length > 0 ? ", and " + string.Join(" or ", t.AnyOf.Select(x => R.Techs[x].Name)) : "") : "Known from the start", 12.5), .. R.UnlocksOf(t.Id).Select(x => T(x, 12.5))]),
                CivicDef c => V(T(c.Name, 15, Gold, true), T($"{c.Category}. Upkeep {c.Upkeep}. {CivicText(c)}", 12.5)),
                ImprovementDef i => V(T(i.Name, 15, Gold, true), T($"+{Yields(i.Yield)}" + (i.On.Length > 0 ? ". Can be built on " + string.Join(", ", i.On.Select(o => o.Replace("/", " "))) : ""), 12.5),
                    T("Connects " + (string.Join(", ", R.Resources.Values.Where(r => r.By.Contains(i.Id)).Select(r => r.Name)) is { Length: > 0 } s ? s : "nothing"), 12.5), i.GrowsTo == null ? null : T("Grows into " + R.Improvements[i.GrowsTo].Name + " when worked", 12.5)),
                _ => V()
            };
            if (tech != null) v.Children.Add(T("Technology: " + R.Techs[tech].Name, 12.5, G.Knows(Me, tech) ? Good : Bad, top: 4));
            detail.Child = v;
        }
        var list = V();
        foreach (var d in defs) list.Children.Add(B(Row(d.Icon != "" ? Icon(d.Icon + " ", 14) : null, T(d.Name, 12.5)), () => Show(d)).With(b => { b.HorizontalContentAlignment = HorizontalAlignment.Left; b.Padding = new(8, 3, 8, 3); b.Margin = new(1); }));
        Show(now);
        Open("Pedia", Rows([0, 1], tabs, Cols([-280, 1], Scroll(list), Scroll(detail).With(s => s.Margin = new(18, 6, 0, 0)))), ShowPedia, 1000, 780);
    }
}

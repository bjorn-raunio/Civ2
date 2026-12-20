using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Civ2.Core;
using Microsoft.Win32;
using static Civ2.App.Ui;

namespace Civ2.App;

/// <summary>The game window: map, heads-up display and input. The full-screen panels live in MainWindow.Screens.cs.</summary>
public partial class MainWindow : Window
{
    Game? _g;
    Game G => _g!;
    Player Me => G.Human;
    Rules R => G.R;

    readonly MapView _map = new();
    readonly MiniMap _mini = new();
    readonly Border _topBar = new() { Background = Ui.Panel, Padding = new(8, 4, 8, 4), BorderBrush = Edge, BorderThickness = new(0, 0, 0, 1) };
    readonly Border _unitPanel = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new(0, 0, 0, 8) };
    readonly Border _tilePanel = new() { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new(8), IsHitTestVisible = false, MaxWidth = 290 };
    readonly StackPanel _log = new();
    readonly Button _next = new() { FontSize = 17, FontWeight = FontWeights.SemiBold, Padding = new(8, 12, 8, 12), BorderBrush = Gold, Margin = new(6) };
    readonly Grid _overlay = new() { Visibility = Visibility.Collapsed, Background = Br("#B0000000") };
    readonly Grid _hud;
    Action? _screen;                                // redraws the open full-screen panel
    Unit? _selected;

    static string SaveDir => Path.Combine(App.DataDir, "saves");

    public MainWindow()
    {
        InitializeComponent();
        _mini.Map = _map;
        _mini.Height = 170;
        _map.CameraMoved += _mini.InvalidateVisual;
        _map.TileClicked += OnTileClicked;
        _map.TileDoubleClicked += t => { if (_g != null && G.CityAt(t) is { } c && c.Owner == Me.Id) ShowCity(c); };
        _map.TileRightClicked += OnTileRightClicked;
        _map.TileHovered += ShowTile;
        _next.Click += (_, _) => Advance();

        var side = Rows([0, 1, 0], CardOf(_mini, pad: 3), Scroll(_log).With(s => s.Margin = new(6, 4, 2, 4)), _next);
        side.Background = Br("#1E1812");
        var centre = new Grid { Children = { _map, _tilePanel, _unitPanel } };
        _hud = Rows([0, 1], _topBar, Cols([1, -280], centre, side));
        Root.Children.Add(_hud);
        Root.Children.Add(_overlay);
        PreviewKeyDown += OnKey;
        ShowStart();
    }

    // ───────────── game life cycle ─────────────
    public void StartGame(Game g)
    {
        _g = g; _map.Game = g; _map.RevealAll = false;
        Select(null);
        CloseScreen();
        Dispatcher.BeginInvoke(() =>
        {
            if (G.Capital(Me) is { } c) _map.CenterOn(c.X, c.Y); else if (G.UnitsOf(Me).FirstOrDefault() is { } u) _map.CenterOn(u.X, u.Y);
            SelectNextIdle();
        }, System.Windows.Threading.DispatcherPriority.Loaded);
        Refresh();
    }

    void Save(string name)
    {
        try
        {
            Directory.CreateDirectory(SaveDir);
            G.Save(Path.Combine(SaveDir, name));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { MessageBox.Show(this, "The game could not be saved: " + e.Message); }
    }

    void Load(string path)
    {
        try { StartGame(Game.Load(path)); }
        catch (Exception e) when (e is IOException or System.Text.Json.JsonException or InvalidDataException or UnauthorizedAccessException)
        { MessageBox.Show(this, "The game could not be loaded: " + e.Message); }
    }

    void LoadDialog()
    {
        Directory.CreateDirectory(SaveDir);
        var d = new OpenFileDialog { InitialDirectory = SaveDir, Filter = "Saved games|*.json" };
        if (d.ShowDialog(this) == true) Load(d.FileName);
    }

    void SaveDialog()
    {
        Directory.CreateDirectory(SaveDir);
        var d = new SaveFileDialog { InitialDirectory = SaveDir, Filter = "Saved games|*.json", FileName = $"{G.Civ(Me).Name} turn {G.S.Turn}.json" };
        if (d.ShowDialog(this) == true) Save(d.FileName);              // an absolute path wins over SaveDir in Path.Combine
    }

    // ───────────── selection and turn flow ─────────────
    void Select(Unit? u, bool centre = false)
    {
        _selected = _map.Selected = u;
        if (u != null && centre && !_map.ViewTiles.Contains(new Rect(u.X - 1, u.Y - 1, 3, 3))) _map.CenterOn(u.X, u.Y);
        _map.SetHover(null);
        if (_g != null) Refresh();
    }

    bool SelectNextIdle()
    {
        var idle = G.IdleUnits(Me).ToList();
        if (idle.Count == 0) { Select(null); return false; }
        // Prefer somebody close by, so the camera does not jump around.
        var next = _selected == null ? idle[0] : idle.Where(u => u != _selected).DefaultIfEmpty(idle[0]).MinBy(u => Map.Dist(u.X, u.Y, _selected.X, _selected.Y))!;
        Select(next, true);
        return true;
    }

    City? CityWithoutOrders() => G.CitiesOf(Me).FirstOrDefault(c => c.Queue.Count == 0);
    bool NeedsResearch => Me.Researching == null && G.CitiesOf(Me).Any() && G.Researchable(Me).Any();

    /// <summary>The big button: deals with whatever still needs attention, then ends the turn.</summary>
    void Advance(bool force = false)
    {
        if (_g == null) return;
        if (!force)
        {
            if (NeedsResearch) { ShowTechs(); return; }
            if (CityWithoutOrders() is { } c) { ShowCity(c); return; }
            if (G.IdleUnits(Me).Any()) { SelectNextIdle(); return; }
        }
        Mouse.OverrideCursor = Cursors.Wait;
        try { G.EndTurn(); } finally { Mouse.OverrideCursor = null; }
        if (G.S.Turn % 5 == 0) Save("autosave.json");
        if (_selected != null && G.FindUnit(_selected.Id) == null) _selected = _map.Selected = null;
        if (!SelectNextIdle()) Refresh();
        if (G.IsOver && !_endShown) { _endShown = true; ShowVictory(); }
        else if (G.S.Offers.Count > 0) ShowOffer(G.S.Offers[0]);
    }
    bool _endShown;

    /// <summary>Call after every command given to a unit.</summary>
    void AfterAction(Unit u)
    {
        if (G.FindUnit(u.Id) == null || u.Moves <= 0 || u.Order != Order.None || u.Skipped) SelectNextIdle(); else Select(u, true);
    }

    void Refresh()
    {
        if (_g == null) return;
        G.Invalidate();
        _map.RefreshVision(); _map.InvalidateVisual(); _mini.InvalidateVisual();
        DrawTopBar(); DrawUnitPanel(); DrawLog();
        bool waiting = NeedsResearch || CityWithoutOrders() != null || G.IdleUnits(Me).Any();
        _next.Content = G.IsOver ? "Play on" : NeedsResearch ? "Choose research" : CityWithoutOrders() is { } c ? $"{c.Name} awaits orders" : G.IdleUnits(Me).Any() ? "A unit needs orders" : "End turn";
        _next.Background = Br(waiting ? "#3A2E20" : "#4D6B2F");
        _next.ToolTip = "Enter. Use Shift+Enter to end the turn regardless.";
    }

    // ───────────── heads-up display ─────────────
    void DrawTopBar()
    {
        var left = Row(
            T($"Turn {G.S.Turn}", 14, Gold, true), T("   " + Game.YearText(G.S.Turn), 14), T($"   {G.EraOf(Me)} Age", 14, Dim));
        if (Me.Anarchy > 0) left.Children.Add(T("   ANARCHY", 14, Bad, true));

        double sci = G.SciencePerTurn(Me);
        var research = Me.Researching is { } r
            ? Bar(Me.Progress.GetValueOrDefault(r) / G.TechCost(Me, r), SciC, $"{R.Techs[r].Name}  ({Turns(G.TurnsToResearch(Me, r))})", 24)
            : Bar(0, SciC, "No research chosen", 24);
        research.Width = 290;
        var mid = Row(Icon("💡", 16, SciC), T($" {Sign(sci)}  ", 14, SciC), B(research, () => ShowTechs(), tip: "Open the tech tree (F1)").With(b => b.Padding = new(2)));
        if (G.Has(Me, Mechanic.Treasury))
        {
            double gold = G.GoldPerTurn(Me);
            mid.Children.Add(T($"   Gold {N(Math.Floor(Me.Gold))} ", 14, ComC)); mid.Children.Add(T($"({Sign(gold)})  ", 14, gold < 0 ? Bad : Good));
            int min = G.MinScienceRate(Me);
            mid.Children.Add(B("−", () => { G.SetScienceRate(Me, Me.ScienceRate - 10); Refresh(); }, Me.ScienceRate > min, "Less science, more gold").With(b => b.Padding = new(8, 1, 8, 1)));
            mid.Children.Add(T($" Science {Me.ScienceRate}% ", 13, SciC));
            mid.Children.Add(B("+", () => { G.SetScienceRate(Me, Me.ScienceRate + 10); Refresh(); }, Me.ScienceRate < 100, "More science, less gold").With(b => b.Padding = new(8, 1, 8, 1)));
        }
        int cities = G.CitiesOf(Me).Count(), units = G.UnitsOf(Me).Count(u => !G.D(u).Special);
        mid.Children.Add(T($"    Settlements {cities}/{G.CityLimit(Me)}", 13, cities >= G.CityLimit(Me) ? Dim : Ink));
        var u = T($"   Units {units}/{G.FreeUnits(Me)}", 13, units > G.FreeUnits(Me) ? Bad : Ink);
        u.ToolTip = $"Units beyond {G.FreeUnits(Me)} cost 0.75 {(G.Has(Me, Mechanic.Treasury) ? "gold" : "research")} each per turn.";
        mid.Children.Add(u);

        bool gov = G.Has(Me, Mechanic.Government) || G.Has(Me, Mechanic.Religion), dip = G.Has(Me, Mechanic.Diplomacy);
        var right = Row(
            B("Techs", () => ShowTechs(), tip: "F1"), B("Society", () => ShowCivics(), gov, gov ? "F2 - civics and religion" : $"Locked until {G.TechFor(Mechanic.Government)} or {G.TechFor(Mechanic.Religion)}"),
            B("Diplomacy", () => ShowDiplomacy(), dip, dip ? "F3" : $"Locked until {G.TechFor(Mechanic.Diplomacy)}"), B("Resources", () => ShowResources(), tip: "F4"),
            B("Empire", () => ShowEmpire(), tip: "F5"), B("Pedia", () => ShowPedia(), tip: "F6"), B("Menu", ShowMenu, tip: "Esc"));
        _topBar.Child = Cols([0, 1, 0], left, mid.With(m => m.HorizontalAlignment = HorizontalAlignment.Center), right);
    }

    void DrawLog()
    {
        _log.Children.Clear();
        int turn = -1;
        foreach (var e in Enumerable.Reverse(G.S.Log).Take(60))
        {
            if (e.Turn != turn) { turn = e.Turn; _log.Children.Add(T($"Turn {turn}", 11, Dim, true, 6)); }
            var brush = e.Kind switch { LogKind.Good => Good, LogKind.Bad => Bad, LogKind.War => Bad, LogKind.Tech => SciC, LogKind.World => CulC, LogKind.City => Ink, _ => Dim };
            var t = T(e.Text, 12, brush); t.Margin = new(0, 1, 4, 2);
            if (e.X >= 0) { t.Cursor = Cursors.Hand; t.MouseLeftButtonDown += (_, _) => _map.CenterOn(e.X, e.Y); }
            _log.Children.Add(t);
        }
    }

    /// <summary>Everything the selected unit can do, with hotkeys.</summary>
    List<(string label, Key key, string tip, bool on, Action act)> Commands(Unit u)
    {
        var l = new List<(string, Key, string, bool, Action)>();
        var d = G.D(u); var tile = G.TileOf(u); bool can = u.Moves > 0;
        void Add(string label, Key key, string tip, bool on, Action act) => l.Add((label, key, tip, on, act));
        void Give(Order o) { u.Order = o; AfterAction(u); }
        if (u.Order != Order.None) Add("Wake / cancel", Key.W, "Clear standing orders", true, () => { u.Order = Order.None; Select(u); });
        if (d.Can(Ability.Found)) { var why = G.WhyNotFound(u); Add("Found settlement", Key.B, why ?? "Settle here", can && why == null, () => { if (G.FoundCity(u) is { } c) { SelectNextIdle(); ShowCity(c); } }); }
        if (d.Can(Ability.Work) || d.Can(Ability.SeaWork))
        {
            int i = 0;
            foreach (var job in G.WorkOptions(Me, tile, d.Can(Ability.SeaWork)).ToList())
            {
                var key = job == "@road" || job == "@trail" ? Key.R : i < 9 ? Key.D1 + i++ : Key.None;
                string turns = d.Can(Ability.SeaWork) ? "uses up the raft" : Turns(Math.Ceiling(G.ProjectTurns(tile, job) / G.WorkRate(u)));
                Add($"{G.ProjectName(job)} ({turns})", key, JobTip(tile, job), can, () => { G.StartWork(u, job); AfterAction(u); });
            }
        }
        if (d.Can(Ability.Work)) Add("Automate", Key.A, "Improve the land without asking", true, () => { G.AutoWork(u); G.Invalidate(); if (G.FindUnit(u.Id) != null) u.Order = Order.AutoWork; AfterAction(u); });
        if (d.Can(Ability.Spread)) { var why = G.WhyNotSpread(u); Add("Spread " + (u.Carries == null ? "faith" : R.Religions[u.Carries].Name), Key.B, why ?? "Convert this settlement; uses up the unit", can && why == null, () => { G.Spread(u); AfterAction(u); }); }
        if (d.Can(Ability.Caravan)) Add("Deliver goods", Key.B, $"Adds {N(90 * G.Pace)} production here; uses up the unit", can && G.OwnCityUnder(u) != null, () => { G.DeliverCaravan(u); AfterAction(u); });
        if (d.Can(Ability.Herd))
        {
            var why = G.WhyNotHerd(u);
            Add("Release herd", Key.B, why ?? $"This tile gains {R.Resources[u.Carries!].Name} for good", can && why == null, () => { G.ReleaseHerd(u); AfterAction(u); });
            Add("Slaughter", Key.K, "In a settlement: food and a little production", can && G.OwnCityUnder(u) != null, () => { G.Slaughter(u); AfterAction(u); });
        }
        if (d.Can(Ability.Great))
        {
            bool home = G.OwnCityUnder(u) != null;
            Add(G.GreatActionName(u), Key.B, home ? "Uses up the great person" : "Must be in one of our settlements", can && home, () => { G.UseGreat(u, false); AfterAction(u); });
            Add("Join settlement", Key.J, "Works here forever as a double specialist", can && home, () => { G.UseGreat(u, true); AfterAction(u); });
        }
        if (d.Strength > 0)
        {
            Add("Fortify", Key.F, "+5% defence per turn, up to 25%", true, () => Give(Order.Fortify));
            if (u.Hp < 100) Add("Heal", Key.H, "Rest until healthy", true, () => Give(Order.Heal));
            if (d.Can(Ability.Explore) || d.Domain == Domain.Sea) Add("Explore", Key.E, "Explore automatically", true, () => { u.Order = Order.Explore; G.AutoExplore(u); AfterAction(u); });
            if (tile.Improvement != null && G.AtWar(tile.Owner, u.Owner) && tile.Owner >= 0) Add("Pillage", Key.P, "Destroy the improvement", can, () => { G.Pillage(u); AfterAction(u); });
        }
        else Add("Sleep", Key.F, "Stay until something dangerous comes near", true, () => Give(Order.Sleep));
        if (G.UpgradeTarget(u) is { } up)
        {
            bool gold = G.Has(Me, Mechanic.Treasury);
            Add($"Upgrade to {R.Units[up].Name} ({N(G.UpgradeCost(u, up))} {(gold ? "gold" : "production")})", Key.U, gold ? "" : "Paid from this settlement's stored production", can && G.CanAffordUpgrade(u, up), () => { G.Upgrade(u); AfterAction(u); });
        }
        Add("Skip", Key.Space, "Do nothing this turn", true, () => { u.Skipped = true; AfterAction(u); });
        Add("Disband", Key.Delete, "Send them home for good", true, () => { if (MessageBox.Show(this, $"Disband {d.Name}?", "Disband", MessageBoxButton.YesNo) == MessageBoxResult.Yes) { G.Remove(u); AfterAction(u); } });
        return l;
    }

    string JobTip(Tile t, string job)
    {
        if (job[0] == '@') return job switch { "@trail" => "Two moves for the price of one", "@road" => "Three moves for the price of one", _ => t.Feature == Feature.Forest ? "Clears the land; wood gives 15 production to a nearby settlement" : "Clears the land" };
        var i = R.Improvements[job];
        string s = "Yields +" + Yields(i.Yield);
        if (t.Resource != null && G.ResourceVisible(Me, t)) s += R.Resources[t.Resource].By.Contains(job) ? $"\nConnects {R.Resources[t.Resource].Name}: +{Yields(R.Resources[t.Resource].Improved)}" : $"\nDoes NOT connect {R.Resources[t.Resource].Name}";
        if (i.Clears && t.IsWooded) s += "\nRemoves the woods";
        return s;
    }
    static string Yields(Yield y) => string.Join(", ", new[] { (y.Food, "food"), (y.Production, "production"), (y.Commerce, "commerce") }.Where(p => p.Item1 != 0).Select(p => $"{p.Item1} {p.Item2}")) is { Length: > 0 } s ? s : "nothing";

    void DrawUnitPanel()
    {
        if (_selected is not { } u || G.FindUnit(u.Id) == null) { _unitPanel.Child = null; return; }
        var d = G.D(u);
        string sub = string.Join("   ", new[]
        {
            d.Strength > 0 ? $"Strength {N(d.Strength * u.Hp / 100.0)}/{N(d.Strength)}" : null, $"Moves {N(u.Moves)}/{N(G.MaxMoves(u))}", d.Strength > 0 ? $"HP {u.Hp}" : null,
            d.Strength > 0 ? $"XP {u.Xp}/{Game.XpForLevel(u.Level)}" : null, u.Carries == null ? null : d.Can(Ability.Herd) ? R.Resources[u.Carries].Name : R.Religions[u.Carries].Name,
            u.Order == Order.None ? null : u.Order.ToString()
        }.Where(x => x != null));
        var head = Row(Icon(d.Icon, 24), T("  " + d.Name, 17, Gold, true), T("    " + sub, 12.5, Dim));
        if (u.Promotions.Count > 0) head.Children.Add(T("    " + string.Join(", ", u.Promotions.Select(p => R.Promotions[p].Name)), 12, ComC));
        var buttons = Wrap(); buttons.MaxWidth = 860;
        foreach (var (label, key, tip, on, act) in Commands(u))
        {
            string k = key switch { Key.None => "", Key.Space => "Space", Key.Delete => "Del", >= Key.D1 and <= Key.D9 => ((int)key - (int)Key.D0).ToString(), _ => key.ToString() };
            buttons.Children.Add(B(Row(T(label, 12.5), T(k == "" ? "" : "  " + k, 10.5, Gold)), act, on, tip == "" ? null : tip));
        }
        var panel = V(head, buttons);
        if (G.CanPromote(u))
        {
            var row = Wrap(T("Promotion:  ", 12.5, Gold, true)); row.MaxWidth = 860;
            foreach (var p in G.PromotionsFor(u)) row.Children.Add(B(T(p.Name, 12, ComC), () => { G.Promote(u, p.Id); Select(u); }, tip: Describe(p)).With(b => b.Padding = new(7, 2, 7, 2)));
            panel.Children.Insert(1, row);
        }
        var others = G.UnitsAt(u.X, u.Y).Where(o => o != u && o.Owner == Me.Id).ToList();
        if (others.Count > 0)
        {
            var row = Wrap(T("Also here:  ", 12, Dim)); row.MaxWidth = 860;
            foreach (var o in others.Take(14)) row.Children.Add(B(Row(Icon(G.D(o).Icon, 13), T(" " + G.D(o).Name, 11.5)), () => Select(o)).With(b => b.Padding = new(6, 1, 6, 1)));
            panel.Children.Add(row);
        }
        _unitPanel.Child = CardOf(panel, Ui.Panel, Gold);
    }

    static string Describe(PromotionDef p)
    {
        var l = new List<string>();
        if (p.Strength != 0) l.Add($"+{p.Strength}% strength");
        foreach (var (k, v) in p.Vs) l.Add($"+{v}% against {k.ToString().ToLower()}");
        foreach (var (k, v) in p.Terrain) l.Add($"+{v}% defending in {k}");
        if (p.CityAttack != 0) l.Add($"+{p.CityAttack}% attacking cities");
        if (p.CityDefense != 0) l.Add($"+{p.CityDefense}% defending cities");
        if (p.Heal != 0) l.Add($"units here heal {p.Heal} more HP per turn");
        if (p.Moves != 0) l.Add($"+{p.Moves} move");
        if (p.Sight != 0) l.Add($"+{p.Sight} sight");
        if (p.FastTerrain.Length > 0) l.Add("fast in " + string.Join(" and ", p.FastTerrain));
        return string.Join("\n", l) + "\nAlso heals 20 HP";
    }

    void ShowTile(Tile? t)
    {
        if (_g == null || t == null || !G.Explored(Me, t.X, t.Y)) { _tilePanel.Child = null; return; }
        bool seen = _map.Sees(t);
        string land = (t.Elevation != Elevation.Flat ? t.Elevation + ", " : "") + t.Terrain + (t.Feature != Feature.None ? ", " + t.Feature : "") + (t.River ? ", river" : "");
        var worker = G.CitiesOf(Me).FirstOrDefault(x => { G.Stats(x); return x.Worked.Contains(G.Map.Index(t)); });
        var y = worker != null ? G.TileYield(worker, t) : G.TileYield(Me, t);
        var v = V(T(land, 13.5, Gold, true), Row(T($"{y.Food} food  ", 12.5, FoodC), T($"{y.Production} production  ", 12.5, ProdC), T($"{y.Commerce} commerce", 12.5, ComC)));
        void Line(string s, System.Windows.Media.Brush? b = null) => v.Children.Add(T(s, 12, b, top: 2));
        if (G.ResourceVisible(Me, t))
        {
            var r = R.Resources[t.Resource!];
            v.Children.Add(Row(Icon(r.Icon, 15, ComC), T(" " + r.Name, 13, ComC, true)));
            bool connected = t.Owner >= 0 && G.IsConnected(G.P(t.Owner), t);
            var by = r.By.Select(b => R.Improvements[b]).ToList();
            Line(connected ? "Connected" : "Needs " + string.Join(" or ", by.Select(b => b.Name + (G.Knows(Me, b.Tech) ? "" : $" ({R.Techs[b.Tech!].Name})"))), connected ? Good : Dim);
        }
        if (t.Improvement != null && t.CityId < 0) Line(R.Improvements[t.Improvement].Name);
        if (t.Route != Route.None) Line(t.Route.ToString(), Dim);
        if (t.Project != null && t.Owner == Me.Id) Line($"Under construction: {G.ProjectName(t.Project)}", Dim);
        if (t.Owner >= 0) Line($"Land of {G.NameOf(t.Owner)}" + (G.AtWar(t.Owner, Me.Id) ? " (at war)" : G.BordersClosed(Me.Id, t.Owner) ? " (closed borders)" : ""), _map.ColorOf(t.Owner));
        if (G.CityAt(t) is { } c) Line($"{c.Name}, {G.SizeName(c).ToLower()} of size {c.Pop}" + (c.Religions.Count > 0 ? " - " + string.Join(", ", c.Religions.Select(x => R.Religions[x].Name)) : ""));
        if (seen)
            foreach (var group in G.UnitsAt(t.X, t.Y).GroupBy(u => (u.Owner, u.DefId)).Take(8))
                Line($"{(group.Count() > 1 ? group.Count() + "× " : "")}{R.Units[group.Key.DefId].Name} ({(R.Units[group.Key.DefId].Strength > 0 ? "strength " + N(R.Units[group.Key.DefId].Strength) : "unarmed")})"
                    + (group.Any(u => u.Hp < 100) ? $", {group.Min(u => u.Hp)} HP" : ""), G.AtWar(group.Key.Owner, Me.Id) ? Bad : Ink);
        if (seen && _selected is { } s && G.FindUnit(s.Id) != null && G.D(s).Strength > 0 && G.BestDefender(t, s) is { } foe)
        {
            var p = G.Preview(s, foe, t);
            v.Children.Add(T($"Attack: {p.WinChance:P0} chance to win", 14, p.WinChance > 0.65 ? Good : p.WinChance > 0.4 ? ComC : Bad, true, 6));
            Line($"{N(p.Attack)} against {N(p.Defense)}");
            foreach (var m in p.AttackMods) Line("ours: " + m, Dim);
            foreach (var m in p.DefenseMods) Line("theirs: " + m, Dim);
        }
        else if (_selected is { } w && G.FindUnit(w.Id) != null && Map.Dist(w.X, w.Y, t.X, t.Y) == 1 && G.WhyNotEnter(w, t) is { } why) Line(why, Bad);
        _tilePanel.Child = CardOf(v, Ui.Panel);
    }

    // ───────────── input ─────────────
    void OnTileClicked(Tile t)
    {
        if (_g == null) return;
        var mine = G.UnitsAt(t.X, t.Y).Where(u => u.Owner == Me.Id).ToList();
        if (G.CityAt(t) is { } c && c.Owner == Me.Id && (mine.Count == 0 || _selected != null && mine.Contains(_selected))) { ShowCity(c); return; }
        if (mine.Count == 0) { Select(null); return; }
        // Clicking again cycles through the stack.
        int i = _selected == null ? -1 : mine.IndexOf(_selected);
        Select(i >= 0 ? mine[(i + 1) % mine.Count] : mine.OrderByDescending(u => u.Moves > 0 && u.Order == Order.None).First());
    }

    void OnTileRightClicked(Tile t)
    {
        if (_g == null || _selected is not { } u || G.FindUnit(u.Id) == null || t.X == u.X && t.Y == u.Y) return;
        // Long journeys continue on later turns; a unit sent at an enemy attacks when it gets there.
        G.OrderGoto(u, t.X, t.Y);
        AfterAction(u);
    }

    void Step(int dx, int dy)
    {
        if (_selected is not { } u || G.FindUnit(u.Id) == null || !G.Map.In(u.X + dx, u.Y + dy)) return;
        u.Order = Order.None;
        G.TryMove(u, G.Map[u.X + dx, u.Y + dy]);
        AfterAction(u);
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is TextBox) return;
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape) { if (_overlay.Visibility == Visibility.Visible) { if (_g != null) CloseScreen(); } else ShowMenu(); return; }
        if (_g == null) { e.Handled = false; return; }
        switch (key)
        {
            case Key.F1: ShowTechs(); return;
            case Key.F2: if (G.Has(Me, Mechanic.Government) || G.Has(Me, Mechanic.Religion)) ShowCivics(); return;
            case Key.F3: if (G.Has(Me, Mechanic.Diplomacy)) ShowDiplomacy(); return;
            case Key.F4: ShowResources(); return;
            case Key.F5: ShowEmpire(); return;
            case Key.F6: ShowPedia(); return;
            case Key.F9: Save("quicksave.json"); return;
            case Key.F10: if (File.Exists(Path.Combine(SaveDir, "quicksave.json"))) Load(Path.Combine(SaveDir, "quicksave.json")); return;
        }
        if (_overlay.Visibility == Visibility.Visible) { e.Handled = false; return; }
        switch (key)
        {
            case Key.Enter: Advance(Keyboard.Modifiers == ModifierKeys.Shift); return;
            case Key.Tab: SelectNextIdle(); return;
            case Key.Y: _map.ShowYields = !_map.ShowYields; _map.InvalidateVisual(); return;
            case Key.G: _map.ShowGrid = !_map.ShowGrid; _map.InvalidateVisual(); return;
            case Key.C: if (_selected != null) _map.CenterOn(_selected.X, _selected.Y); else if (G.Capital(Me) is { } c) _map.CenterOn(c.X, c.Y); return;
            case Key.Left: _map.ScrollBy(-120, 0); return;
            case Key.Right: _map.ScrollBy(120, 0); return;
            case Key.Up: _map.ScrollBy(0, -120); return;
            case Key.Down: _map.ScrollBy(0, 120); return;
            case Key.NumPad8: Step(0, -1); return;
            case Key.NumPad9: Step(1, -1); return;
            case Key.NumPad6: Step(1, 0); return;
            case Key.NumPad3: Step(1, 1); return;
            case Key.NumPad2: Step(0, 1); return;
            case Key.NumPad1: Step(-1, 1); return;
            case Key.NumPad4: Step(-1, 0); return;
            case Key.NumPad7: Step(-1, -1); return;
        }
        if (_selected is { } u && G.FindUnit(u.Id) != null && Commands(u).FirstOrDefault(c => c.key == key && c.on) is { act: not null } cmd) { cmd.act(); return; }
        e.Handled = false;
    }
}

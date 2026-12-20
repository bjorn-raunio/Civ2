using System.Text.Json;

namespace Civ2.Core;

/// <summary>
/// The rules engine. Wraps a serialisable <see cref="GameState"/>; everything else in here is cache.
/// Split over several files: Game.Economy, Game.Units, Game.Combat, Game.Diplomacy, Game.Turn, Game.Wild.
/// </summary>
public partial class Game
{
    public const string TrailTech = "trailblazing", RoadTech = "the_wheel", ClearTech = "stone_polishing", OceanTech = "seafaring";
    public const int MinCityDistance = 3;

    public GameState S { get; }
    public Rules R { get; }
    public Map Map => S.Map;

    readonly Dictionary<int, Unit> _units = [];
    readonly Dictionary<int, City> _cities = [];
    readonly List<Unit>[] _at;
    readonly Dictionary<Mechanic, string> _mechanicTech = [];
    static readonly List<Unit> NoUnits = [];

    Game(GameState s, Rules r)
    {
        S = s; R = r;
        _at = new List<Unit>[Map.Tiles.Length];
        foreach (var u in S.Units) { _units[u.Id] = u; Index(u); }
        foreach (var c in S.Cities) _cities[c.Id] = c;
        foreach (var t in R.Techs.Values) foreach (var m in t.Mechanics) _mechanicTech[m] = t.Id;
    }

    public static Game New(GameSettings settings, Rules? rules = null)
    {
        rules ??= Rules.Default;
        int civs = Math.Min(settings.Opponents + 1, rules.Civs.Count);
        var (map, starts) = new MapGenerator(settings, rules).Generate(civs);
        var s = new GameState { Settings = settings, Map = map, Rng = (ulong)settings.Seed * 2654435761UL + 88172645463325252UL };
        var rnd = new Random(settings.Seed);
        var others = rules.Civs.Keys.Where(c => c != settings.CivId).OrderBy(_ => rnd.Next()).ToList();
        for (int i = 0; i <= civs; i++)
        {
            var p = new Player
            {
                Id = i, Human = i == 0 && settings.HumanPlayer, Explored = new byte[map.Tiles.Length],
                CivId = i == civs ? "" : i == 0 ? settings.CivId : others[i - 1]
            };
            if (i < civs)
            {
                foreach (var t in rules.Techs.Values.Where(t => t.Start)) p.Techs.Add(t.Id);
                foreach (var cat in rules.CivicCategories) p.Civics[cat] = rules.Civics.Values.First(c => c.Category == cat && c.Tech == null).Id;
            }
            s.Players.Add(p);
        }
        var g = new Game(s, rules);
        for (int i = 0; i < civs; i++)
        {
            var (x, y) = starts[i];
            foreach (var id in new[] { "band", "gatherer", "wanderer", "clubman" }) g.Spawn(id, i, x, y);
        }
        for (int i = 0; i < 12; i++) g.SpawnAnimals();
        g.Log(s.Players[0], LogKind.World, "The ice is retreating. Your band looks for a place to make camp.", starts[0].Item1, starts[0].Item2);
        return g;
    }

    // ── persistence ──
    static readonly JsonSerializerOptions SaveOptions = new() { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };
    public string ToJson() => JsonSerializer.Serialize(S, SaveOptions);
    public static Game FromJson(string json, Rules? rules = null) =>
        new(Migrate(JsonSerializer.Deserialize<GameState>(json, SaveOptions) ?? throw new InvalidDataException("Empty save file.")), rules ?? Rules.Default);

    /// <summary>Saves from before Sedentary Lifestyle was removed: whoever had it keeps their unlimited towns through Mudbrick.</summary>
    static GameState Migrate(GameState s)
    {
        const string gone = "sedentary_lifestyle";
        foreach (var p in s.Players)
        {
            if (p.Techs.Remove(gone)) p.Techs.Add("mudbrick");
            p.Progress.Remove(gone); p.ResearchQueue.Remove(gone);
            if (p.Researching == gone) p.Researching = null;
        }
        return s;
    }
    public void Save(string path)
    {
        // Write to a side file first so a crash cannot destroy an existing save.
        File.WriteAllText(path + ".tmp", ToJson());
        File.Move(path + ".tmp", path, true);
    }
    public static Game Load(string path) => FromJson(File.ReadAllText(path));

    // ── randomness (part of the state, so saves are reproducible) ──
    public double Rand()
    {
        ulong x = S.Rng; x ^= x << 13; x ^= x >> 7; x ^= x << 17; S.Rng = x;
        return (x >> 11) / (double)(1UL << 53);
    }
    public int Rand(int n) => (int)(Rand() * n);

    // ── lookups ──
    public Player Wild => S.Players[^1];
    public IEnumerable<Player> Civs => S.Players.Take(S.Players.Count - 1);
    public Player Human => S.Players[0];
    public bool IsWild(int player) => player == S.Players.Count - 1;
    public Player P(int id) => S.Players[id];
    public CivDef Civ(Player p) => R.Civs[p.CivId];
    public string NameOf(int player) => IsWild(player) ? "the wild" : "the " + Civ(P(player)).Name;
    public UnitDef D(Unit u) => R.Units[u.DefId];
    public Unit? FindUnit(int id) => _units.GetValueOrDefault(id);
    public City? FindCity(int id) => _cities.GetValueOrDefault(id);
    public Tile TileOf(Unit u) => Map[u.X, u.Y];
    public Tile TileOf(City c) => Map[c.X, c.Y];
    public City? CityAt(Tile t) => t.CityId < 0 ? null : FindCity(t.CityId);
    public IReadOnlyList<Unit> UnitsAt(int x, int y) => _at[Map.Index(x, y)] ?? NoUnits;
    public IEnumerable<City> CitiesOf(Player p) => S.Cities.Where(c => c.Owner == p.Id);
    public IEnumerable<Unit> UnitsOf(Player p) => S.Units.Where(u => u.Owner == p.Id);
    public City? Capital(Player p) => FindCity(p.CapitalId);
    public bool Has(Player p, Mechanic m) => _mechanicTech.TryGetValue(m, out var t) && p.Techs.Contains(t);
    public string TechFor(Mechanic m) => R.Techs[_mechanicTech[m]].Name;
    public bool Knows(Player p, string? tech) => tech == null || p.Techs.Contains(tech);
    public double Pace => S.Settings.Pace;
    public bool AtWar(int a, int b) => a != b && (IsWild(a) || IsWild(b) || P(a).AtWar.Contains(b));
    public bool ResourceVisible(Player p, Tile t) => t.Resource != null && Knows(p, R.Resources[t.Resource].Reveal);

    /// <summary>The age a player lives in: the latest era in which they know at least three technologies.</summary>
    public Era EraOf(Player p) => p.Techs.Contains("classical_dawn") ? Era.Classical
        : p.Techs.Count(t => R.Techs[t].Era == Era.Ancient) >= 3 ? Era.Ancient : Era.Prehistoric;

    public static int YearOf(int turn) => turn switch
    {
        < 100 => -50000 + turn * 420,                 // 50 000 BC → 8 000 BC
        < 260 => -8000 + (turn - 100) * 45,           // → 800 BC
        _ => -800 + (turn - 260) * 10
    };
    public static string YearText(int turn) { int y = YearOf(turn); return y < 0 ? $"{-y:N0} BC" : $"{y} AD"; }

    // ── log ──
    public void Log(Player p, LogKind kind, string text, int x = -1, int y = -1)
    {
        if (p.Human) S.Log.Add(new(S.Turn, kind, text, x, y));
    }
    public void LogAll(LogKind kind, string text, int x = -1, int y = -1) { foreach (var p in Civs) Log(p, kind, text, x, y); }

    // ── unit bookkeeping ──
    void Index(Unit u) => (_at[Map.Index(u.X, u.Y)] ??= []).Add(u);

    public Unit Spawn(string def, int owner, int x, int y)
    {
        var u = new Unit { Id = S.NextId++, DefId = def, Owner = owner, X = x, Y = y };
        u.Moves = MaxMoves(u);
        S.Units.Add(u); _units[u.Id] = u; Index(u);
        Reveal(u);
        return u;
    }

    void SetPos(Unit u, int x, int y)
    {
        _at[Map.Index(u.X, u.Y)].Remove(u);
        u.X = x; u.Y = y; Index(u);
        Reveal(u);
    }

    public void Remove(Unit u)
    {
        if (!_units.Remove(u.Id)) return;
        S.Units.Remove(u);
        _at[Map.Index(u.X, u.Y)].Remove(u);
        if (D(u).Cargo > 0) foreach (var c in S.Units.Where(c => c.Cargo == u.Id).ToList()) Remove(c);
    }

    // ── vision ──
    public int SightOf(Unit u) => D(u).Sight + u.Promotions.Sum(p => R.Promotions[p].Sight) + (TileOf(u).Elevation == Elevation.Hills ? 1 : 0);
    public bool Explored(Player p, int x, int y) => p.Explored[Map.Index(x, y)] != 0;

    void Reveal(Unit u)
    {
        if (IsWild(u.Owner)) return;
        RevealAround(P(u.Owner), u.X, u.Y, SightOf(u));
    }

    void RevealAround(Player p, int x, int y, int r)
    {
        foreach (var t in Map.Around(x, y, r))
        {
            p.Explored[Map.Index(t)] = 1;
            if (t.Owner >= 0 && t.Owner != p.Id) Meet(p, P(t.Owner));
            if (_at[Map.Index(t)] is { } list)
                foreach (var o in list) if (o.Owner != p.Id && !IsWild(o.Owner)) Meet(p, P(o.Owner));
        }
    }

    void Meet(Player a, Player b)
    {
        if (a.Id == b.Id || !a.Met.Add(b.Id)) return;
        b.Met.Add(a.Id);
        a.Attitude[b.Id] = b.Attitude[a.Id] = 0;
        Log(a, LogKind.World, $"We have met {NameOf(b.Id)}.");
        Log(b, LogKind.World, $"We have met {NameOf(a.Id)}.");
    }

    /// <summary>Tiles the player can currently see.</summary>
    public bool[] VisibleTo(Player p)
    {
        var v = new bool[Map.Tiles.Length];
        foreach (var u in UnitsOf(p)) foreach (var t in Map.Around(u.X, u.Y, SightOf(u))) v[Map.Index(t)] = true;
        foreach (var c in CitiesOf(p)) foreach (var t in Map.Around(c.X, c.Y, 2)) v[Map.Index(t)] = true;
        foreach (var t in Map.Tiles)
            if (t.Owner == p.Id) { v[Map.Index(t)] = true; foreach (var n in Map.Neighbors(t)) v[Map.Index(n)] = true; }
        return v;
    }
}

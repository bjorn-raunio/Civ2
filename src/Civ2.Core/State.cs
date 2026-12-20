using System.Text.Json.Serialization;

namespace Civ2.Core;

public enum Terrain : byte { Ocean, Coast, Grassland, Plains, Desert, Tundra, Snow, Marsh }
public enum Elevation : byte { Flat, Hills, Mountain }
public enum Feature : byte { None, Forest, Jungle, Oasis, Floodplain }
public enum Route : byte { None, Trail, Road }

public class Tile
{
    public int X { get; set; }
    public int Y { get; set; }
    public Terrain Terrain { get; set; }
    public Elevation Elevation { get; set; }
    public Feature Feature { get; set; }
    public bool River { get; set; }
    public int RiverTo { get; set; } = -1;         // direction index (Map.Dirs) the river flows to
    public string? Resource { get; set; }
    public string? Improvement { get; set; }
    public int ImprovementAge { get; set; }
    public Route Route { get; set; }
    public int Owner { get; set; } = -1;
    public int CityId { get; set; } = -1;
    public string? Project { get; set; }           // improvement id, "@trail", "@road" or "@clear"
    public double ProjectDone { get; set; }
    [JsonIgnore] public bool IsWater => Terrain <= Terrain.Coast;
    [JsonIgnore] public bool IsWooded => Feature is Feature.Forest or Feature.Jungle;
    [JsonIgnore] public bool Passable => Elevation != Elevation.Mountain;
}

/// <summary>Terrain tokens used in the JSON data, e.g. "plains/hills" or "forest".</summary>
public static class MapTokens
{
    static readonly HashSet<string> All = ["ocean", "coast", "grassland", "plains", "desert", "tundra", "snow", "marsh",
        "flat", "hills", "forest", "jungle", "oasis", "floodplain", "river"];
    public static bool Known(string t) => All.Contains(t);

    static bool Part(Tile t, string p) => p switch
    {
        "ocean" => t.Terrain == Terrain.Ocean,
        "coast" => t.Terrain == Terrain.Coast,
        "grassland" => t.Terrain == Terrain.Grassland,
        "plains" => t.Terrain == Terrain.Plains,
        "desert" => t.Terrain == Terrain.Desert,
        "tundra" => t.Terrain == Terrain.Tundra,
        "snow" => t.Terrain == Terrain.Snow,
        "marsh" => t.Terrain == Terrain.Marsh,
        "flat" => !t.IsWater && t.Elevation == Elevation.Flat,
        "hills" => t.Elevation == Elevation.Hills,
        "forest" => t.Feature == Feature.Forest,
        "jungle" => t.Feature == Feature.Jungle,
        "oasis" => t.Feature == Feature.Oasis,
        "floodplain" => t.Feature == Feature.Floodplain,
        "river" => t.River,
        _ => false
    };

    public static bool Loose(Tile t, string token)
    {
        foreach (var p in token.Split('/')) if (!Part(t, p)) return false;
        return true;
    }

    /// <summary>Like <see cref="Loose"/>, but woods and oases only match when the token names them.</summary>
    public static bool Strict(Tile t, string token) => Loose(t, token) && t.Feature switch
    {
        Feature.Forest => token.Contains("forest"),
        Feature.Jungle => token.Contains("jungle"),
        Feature.Oasis => token.Contains("oasis"),
        _ => true
    };

    public static bool AnyStrict(Tile t, string[] tokens) => t.Passable && tokens.Any(k => Strict(t, k));
    public static bool AnyLoose(Tile t, IEnumerable<string> tokens) => tokens.Any(k => Loose(t, k));
}

public class Map
{
    public int Width { get; set; }
    public int Height { get; set; }
    public Tile[] Tiles { get; set; } = [];

    public static readonly (int dx, int dy)[] Dirs = [(0, -1), (1, -1), (1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0), (-1, -1)];

    public bool In(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;
    public Tile this[int x, int y] => Tiles[y * Width + x];
    public int Index(int x, int y) => y * Width + x;
    public int Index(Tile t) => t.Y * Width + t.X;

    public IEnumerable<Tile> Neighbors(Tile t)
    {
        foreach (var (dx, dy) in Dirs) if (In(t.X + dx, t.Y + dy)) yield return this[t.X + dx, t.Y + dy];
    }

    public IEnumerable<Tile> Around(int x, int y, int r)
    {
        for (int j = Math.Max(0, y - r); j <= Math.Min(Height - 1, y + r); j++)
            for (int i = Math.Max(0, x - r); i <= Math.Min(Width - 1, x + r); i++) yield return this[i, j];
    }

    /// <summary>The 21 tiles a city can work: radius two without the corners.</summary>
    public IEnumerable<Tile> CityRadius(int x, int y) => Around(x, y, 2).Where(t => Math.Abs(t.X - x) + Math.Abs(t.Y - y) < 4);

    public static int Dist(int x1, int y1, int x2, int y2) => Math.Max(Math.Abs(x1 - x2), Math.Abs(y1 - y2));
}

public enum Order { None, Fortify, Sleep, Heal, Explore, AutoWork, Goto, Work }

public class Unit
{
    public int Id { get; set; }
    public string DefId { get; set; } = "";
    public int Owner { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public double Moves { get; set; }
    public int Hp { get; set; } = 100;
    public int Xp { get; set; }
    public int Level { get; set; } = 1;
    public List<string> Promotions { get; set; } = [];
    public Order Order { get; set; }
    public int GotoX { get; set; }
    public int GotoY { get; set; }
    public int FortifyTurns { get; set; }
    public int Cargo { get; set; } = -1;           // id of the ship carrying this unit
    public string? Carries { get; set; }           // religion id or captured animal resource
    public bool Skipped { get; set; }              // passed this turn
    public bool Acted { get; set; }                // moved or fought this turn, so it does not heal
}

public enum Focus { Balanced, Food, Production, Commerce }

public class City
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int Owner { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public int Pop { get; set; } = 1;
    public double Food { get; set; }
    public double Production { get; set; }
    public double Culture { get; set; }
    public double GreatPoints { get; set; }
    public Dictionary<string, double> GreatByType { get; set; } = [];
    public HashSet<string> Buildings { get; set; } = [];
    public List<string> Queue { get; set; } = [];  // "u:unit", "b:building" or "p:science|gold|culture"
    public HashSet<string> Religions { get; set; } = [];
    public Dictionary<string, int> Specialists { get; set; } = [];
    public HashSet<int> Locked { get; set; } = []; // tile indices the player insists on
    public List<int> Worked { get; set; } = [];    // tile indices currently worked
    public Dictionary<string, int> Settled { get; set; } = []; // great people living here for good
    public Focus Focus { get; set; }
    public bool AutoBuild { get; set; }
    public int RushAnger { get; set; }
    public int Founded { get; set; }
}

public class Player
{
    public int Id { get; set; }
    public string CivId { get; set; } = "";
    public bool Human { get; set; }
    public bool Alive { get; set; } = true;
    public HashSet<string> Techs { get; set; } = [];
    public Dictionary<string, double> Progress { get; set; } = [];
    public string? Researching { get; set; }
    public List<string> ResearchQueue { get; set; } = [];
    public double Gold { get; set; }
    public int ScienceRate { get; set; } = 100;
    public int Strikes { get; set; }
    public Dictionary<string, string> Civics { get; set; } = [];
    public int Anarchy { get; set; }
    public string? StateReligion { get; set; }
    public int CapitalId { get; set; } = -1;
    public int CitiesFounded { get; set; }
    public int GreatPeople { get; set; }
    public byte[] Explored { get; set; } = [];
    public HashSet<int> Met { get; set; } = [];
    public HashSet<int> AtWar { get; set; } = [];
    public HashSet<int> OpenBorders { get; set; } = [];
    public Dictionary<int, double> Attitude { get; set; } = [];
    public Dictionary<int, int> PeaceUntil { get; set; } = [];
    public Dictionary<int, int> WarSince { get; set; } = [];
    public int Kills { get; set; }
    public int AnimalsHunted { get; set; }
}

public class Deal
{
    public int A { get; set; }
    public int B { get; set; }
    public string? FromA { get; set; }
    public string? FromB { get; set; }
    public int GoldFromA { get; set; }             // per turn
    public int GoldFromB { get; set; }
    public int Until { get; set; }
}

public enum OfferKind { Peace, OpenBorders, Trade }

public class Offer
{
    public OfferKind Kind { get; set; }
    public int From { get; set; }
    public Deal? Deal { get; set; }
}

public enum LogKind { Info, Good, Bad, Tech, City, War, World }
public record LogEntry(int Turn, LogKind Kind, string Text, int X = -1, int Y = -1);

public class GameSettings
{
    public int Seed { get; set; } = 1;
    public int Width { get; set; } = 64;
    public int Height { get; set; } = 40;
    public string MapType { get; set; } = "Continents";   // Pangaea, Continents, Islands
    public int Opponents { get; set; } = 5;
    public string CivId { get; set; } = "egypt";
    public double Pace { get; set; } = 1;                 // cost multiplier: 0.67 quick, 1 normal, 1.5 epic
    public int Difficulty { get; set; } = 1;              // 0 easy .. 3 brutal
    public int TurnLimit { get; set; } = 320;
    public bool HumanPlayer { get; set; } = true;
}

public class GameState
{
    public int Version { get; set; } = 1;
    public GameSettings Settings { get; set; } = new();
    public int Turn { get; set; }
    public ulong Rng { get; set; }
    public int NextId { get; set; } = 1;
    public Map Map { get; set; } = new();
    public List<Player> Players { get; set; } = [];       // last entry is the wild (animals and raiders)
    public List<Unit> Units { get; set; } = [];
    public List<City> Cities { get; set; } = [];
    public List<Deal> Deals { get; set; } = [];
    public List<Offer> Offers { get; set; } = [];         // waiting for the human player
    public Dictionary<string, int> WondersBuilt { get; set; } = [];     // building id -> city id
    public Dictionary<string, int> ReligionsFounded { get; set; } = []; // religion id -> city id
    public List<LogEntry> Log { get; set; } = [];
    public int Winner { get; set; } = -1;
    public string Victory { get; set; } = "";
}

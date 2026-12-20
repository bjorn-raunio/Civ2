using System.Text.Json;
using System.Text.Json.Serialization;

namespace Civ2.Core;

public enum Era { Prehistoric, Ancient, Classical }

/// <summary>Whole game systems that are switched on by technologies.</summary>
public enum Mechanic
{
    Hunting, Diplomacy, Culture, Wonders, War, ResourceTrade, Taming, Government, Religion,
    PermanentSettlement, Happiness, Specialists, Treasury, OpenBorders, Taxation
}

/// <summary>Everything a building, civic, trait, resource, tech or religion can modify.</summary>
public enum Fx
{
    // flat, per city and turn
    Food, Production, Commerce, Science, Gold, Culture, Health, Happiness,
    // percentages, per city
    FoodPct, ProductionPct, CommercePct, SciencePct, GoldPct, CulturePct,
    Defense, MaxPop, FoodKept, HealRate, MilitaryPct, WonderPct, WorkerPct, GreatPeoplePct,
    UnitXp, HunterXp, MountedXp, NavalXp,
    // per worked tile
    SeaFood, SeaCommerce, ForestProduction,
    // empire-wide
    CityLimit, FreeUnits, UpkeepPct, HuntPct
}

[JsonConverter(typeof(YieldConverter))]
public readonly record struct Yield(int Food, int Production, int Commerce)
{
    public static Yield operator +(Yield a, Yield b) => new(a.Food + b.Food, a.Production + b.Production, a.Commerce + b.Commerce);
    public override string ToString() => $"{Food}/{Production}/{Commerce}";
}

public class YieldConverter : JsonConverter<Yield>
{
    public override Yield Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o)
    {
        var a = JsonSerializer.Deserialize<int[]>(ref r, o)!;
        if (a.Length != 3) throw new JsonException("A yield needs exactly [food, production, commerce].");
        return new(a[0], a[1], a[2]);
    }
    public override void Write(Utf8JsonWriter w, Yield v, JsonSerializerOptions o) =>
        JsonSerializer.Serialize(w, new[] { v.Food, v.Production, v.Commerce }, o);
}

public class Effects : Dictionary<Fx, double>
{
    public double Get(Fx fx) => TryGetValue(fx, out var v) ? v : 0;
    public void Add(Effects? other, double times = 1)
    {
        if (other == null) return;
        foreach (var (k, v) in other) this[k] = Get(k) + v * times;
    }
}

public abstract class Def
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Desc { get; set; } = "";
    public string Icon { get; set; } = "";
    public override string ToString() => Name;
}

public class TechDef : Def
{
    public Era Era { get; set; }
    public bool Start { get; set; }
    public string[] Requires { get; set; } = [];
    public string[] AnyOf { get; set; } = [];      // at least one of these is needed as well
    [JsonIgnore] public IEnumerable<string> Parents => Requires.Concat(AnyOf);
    public double CostFactor { get; set; } = 1;
    public Mechanic[] Mechanics { get; set; } = [];
    public Effects Effects { get; set; } = [];
    [JsonIgnore] public int Depth { get; set; }   // longest prerequisite chain
}

public enum ResourceKind { Animal, Sea, Plant, Mineral, Manufactured }

public class ResourceDef : Def
{
    public ResourceKind Kind { get; set; }
    public string Color { get; set; } = "#888888";
    public string[] On { get; set; } = [];
    public int Freq { get; set; }
    public string? Reveal { get; set; }
    public Yield Yield { get; set; }
    public Yield Improved { get; set; }
    public string[] By { get; set; } = [];
    public Effects Effects { get; set; } = [];
}

public class ImprovementDef : Def
{
    public string? Tech { get; set; }
    public int Turns { get; set; }
    public Yield Yield { get; set; }
    public string[] On { get; set; } = [];
    public bool Clears { get; set; }
    public bool Sea { get; set; }
    public string? GrowsTo { get; set; }
    public int GrowTurns { get; set; }
    public Dictionary<string, Yield> TechYields { get; set; } = [];
}

public enum BuildingKind { Normal, National, World }

/// <summary>Extra yield on every worked tile that matches one of the tokens: a resource, a resource kind
/// ("animal"), an improvement or a terrain token ("forest", "grassland/hills").</summary>
public class TileBonus
{
    public string[] On { get; set; } = [];
    public Yield Yield { get; set; }
}

public class BuildingDef : Def
{
    public string? Tech { get; set; }
    public int Cost { get; set; }
    public BuildingKind Kind { get; set; }
    public bool Auto { get; set; }                 // granted by the game, never built
    public string[] All { get; set; } = [];
    public string[] Any { get; set; } = [];
    public string[] Requires { get; set; } = [];   // other buildings in the same city
    public string[] Near { get; set; } = [];
    public bool Religion { get; set; }             // needs any religion in the city
    public string? Civic { get; set; }
    public string[] Provides { get; set; } = [];
    public Effects Effects { get; set; } = [];
    public Effects PerPop { get; set; } = [];      // times the size of the city
    public TileBonus[] Tiles { get; set; } = [];
    public string? Group { get; set; }             // a city has room for only one building of each group
    public Effects Empire { get; set; } = [];
    public Dictionary<string, Effects> With { get; set; } = [];
    public Dictionary<string, int> Speed { get; set; } = [];
    public Dictionary<string, int> Slots { get; set; } = [];
    public string? Great { get; set; }
    public string? ReplacedBy { get; set; }
    [JsonIgnore] public bool IsWonder => Kind != BuildingKind.Normal;
}

public enum UnitClass { Civilian, Recon, Melee, Ranged, Mounted, Siege, Naval, Animal }
public enum Domain { Land, Sea }
public enum Ability { Found, Work, SeaWork, Spread, Explore, Caravan, Great, Herd }

public class UnitDef : Def
{
    public UnitClass Class { get; set; }
    public string? Tech { get; set; }
    public int Cost { get; set; }
    public double Strength { get; set; }
    public int Moves { get; set; } = 1;
    public Domain Domain { get; set; }
    public int Cargo { get; set; }
    public int Sight { get; set; } = 1;
    public string[] All { get; set; } = [];
    public string[] Any { get; set; } = [];
    public string? Upgrade { get; set; }
    public Ability[] Abilities { get; set; } = [];
    public int PopCost { get; set; }
    public double WorkRate { get; set; } = 1;
    public bool NeedsReligion { get; set; }
    public bool Special { get; set; }              // only created by game events
    public string? Great { get; set; }
    public Dictionary<UnitClass, int> Vs { get; set; } = [];
    public Dictionary<string, int> Terrain { get; set; } = [];
    public int CityAttack { get; set; }
    public int CityDefense { get; set; }
    public int Breach { get; set; }                // % of city defence ignored
    public int Withdraw { get; set; }
    public int FirstStrikes { get; set; }
    // animals and raiders
    public string[] Habitat { get; set; } = [];
    public double Aggression { get; set; }
    public Yield Hunt { get; set; }
    public int Weight { get; set; }
    public string? Tames { get; set; }
    public int Raider { get; set; }
    public bool Can(Ability a) => Abilities.Contains(a);
    [JsonIgnore] public bool IsMilitary => Strength > 0 && Class != UnitClass.Animal;
    [JsonIgnore] public bool IsBuildable => !Special && Raider == 0 && Class != UnitClass.Animal;
}

public class CivicDef : Def
{
    public string Category { get; set; } = "";
    public string? Tech { get; set; }
    public int Upkeep { get; set; }
    public Effects Effects { get; set; } = [];
    public bool AllowPopRush { get; set; }
    public bool StateReligion { get; set; }
}

public class ReligionDef : Def
{
    public string Tech { get; set; } = "";
    public string Color { get; set; } = "#888888";
}

public class TraitDef : Def { public Effects Effects { get; set; } = []; }

public class CivDef : Def
{
    public string Leader { get; set; } = "";
    public string Color { get; set; } = "#888888";
    public string[] Traits { get; set; } = [];
    public string[] Cities { get; set; } = [];
}

public class PromotionDef : Def
{
    public int Strength { get; set; }
    public Dictionary<UnitClass, int> Vs { get; set; } = [];
    public Dictionary<string, int> Terrain { get; set; } = [];
    public string[] FastTerrain { get; set; } = [];
    public int CityAttack { get; set; }
    public int CityDefense { get; set; }
    public int Heal { get; set; }
    public int Moves { get; set; }
    public int Sight { get; set; }
    public string[] Requires { get; set; } = [];
    public UnitClass[] Classes { get; set; } = [];
}

public class SpecialistDef : Def
{
    public string Great { get; set; } = "";
    public Effects Effects { get; set; } = [];
}

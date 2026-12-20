using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Civ2.Core;

/// <summary>All static game content, loaded once from the JSON files in the Data folder.</summary>
public class Rules
{
    public Dictionary<string, TechDef> Techs { get; private set; } = [];
    public Dictionary<string, ResourceDef> Resources { get; private set; } = [];
    public Dictionary<string, ImprovementDef> Improvements { get; private set; } = [];
    public Dictionary<string, BuildingDef> Buildings { get; private set; } = [];
    public Dictionary<string, UnitDef> Units { get; private set; } = [];
    public Dictionary<string, CivicDef> Civics { get; private set; } = [];
    public Dictionary<string, ReligionDef> Religions { get; private set; } = [];
    public Dictionary<string, TraitDef> Traits { get; private set; } = [];
    public Dictionary<string, CivDef> Civs { get; private set; } = [];
    public Dictionary<string, PromotionDef> Promotions { get; private set; } = [];
    public Dictionary<string, SpecialistDef> Specialists { get; private set; } = [];
    public string[] CivicCategories { get; private set; } = [];

    static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,   // typos in data fail loudly
        Converters = { new JsonStringEnumConverter() }
    };

    static Rules? _default;
    public static Rules Default => _default ??= Load(Path.Combine(AppContext.BaseDirectory, "Data"));

    class SocietyFile
    {
        public List<CivicDef> Civics { get; set; } = [];
        public List<ReligionDef> Religions { get; set; } = [];
        public List<TraitDef> Traits { get; set; } = [];
        public List<CivDef> Civs { get; set; } = [];
        public List<PromotionDef> Promotions { get; set; } = [];
        public List<SpecialistDef> Specialists { get; set; } = [];
    }

    public static Rules Load(string dir)
    {
        T Read<T>(string file)
        {
            try { return JsonSerializer.Deserialize<T>(File.ReadAllText(Path.Combine(dir, file)), Json)!; }
            catch (JsonException e) { throw new InvalidDataException($"{file}: {e.Message}", e); }
        }
        Dictionary<string, T> Index<T>(List<T> list) where T : Def
        {
            var d = new Dictionary<string, T>();
            foreach (var x in list)
                if (!d.TryAdd(x.Id, x)) throw new InvalidDataException($"Duplicate {typeof(T).Name} id '{x.Id}'.");
            return d;
        }
        var society = Read<SocietyFile>("society.json");
        var r = new Rules
        {
            Techs = Index(Read<List<TechDef>>("techs.json")),
            Resources = Index(Read<List<ResourceDef>>("resources.json")),
            Improvements = Index(Read<List<ImprovementDef>>("improvements.json")),
            Buildings = Index(Read<List<BuildingDef>>("buildings.json")),
            Units = Index(Read<List<UnitDef>>("units.json")),
            Civics = Index(society.Civics), Religions = Index(society.Religions), Traits = Index(society.Traits),
            Civs = Index(society.Civs), Promotions = Index(society.Promotions), Specialists = Index(society.Specialists)
        };
        r.CivicCategories = society.Civics.Select(c => c.Category).Distinct().ToArray();
        var errors = r.Validate();
        if (errors.Count > 0) throw new InvalidDataException("Invalid game data:\n" + string.Join("\n", errors));
        r.ComputeTechDepths();
        return r;
    }

    /// <summary>Checks every cross reference so that a typo in the data is reported at start-up.</summary>
    public List<string> Validate()
    {
        var e = new List<string>();
        void Ref<T>(string owner, string? id, Dictionary<string, T> table)
        {
            if (id != null && !table.ContainsKey(id)) e.Add($"{owner}: unknown {typeof(T).Name[..^3].ToLower()} '{id}'");
        }
        void Refs<T>(string owner, IEnumerable<string> ids, Dictionary<string, T> table) { foreach (var id in ids) Ref(owner, id, table); }
        void Tokens(string owner, IEnumerable<string> tokens)
        {
            foreach (var part in tokens.SelectMany(t => t.Split('/')))
                if (!MapTokens.Known(part)) e.Add($"{owner}: unknown terrain token '{part}'");
        }
        var great = Specialists.Values.ToDictionary(s => s.Great);
        foreach (var t in Techs.Values)
        {
            Refs(t.Id, t.Parents, Techs);
            if (t.AnyOf.Length == 1 || t.AnyOf.Intersect(t.Requires).Any()) e.Add($"{t.Id}: 'anyOf' needs two or more alternatives that are not required anyway");
        }
        foreach (var x in Resources.Values)
        {
            Ref(x.Id, x.Reveal, Techs); Refs(x.Id, x.By, Improvements); Tokens(x.Id, x.On);
            if (x.Kind == ResourceKind.Manufactured && !Buildings.Values.Any(b => b.Provides.Contains(x.Id))) e.Add($"{x.Id}: nothing produces it");
            if (x.Kind != ResourceKind.Manufactured && (x.On.Length == 0 || x.By.Length == 0)) e.Add($"{x.Id}: needs 'on' and 'by'");
        }
        foreach (var x in Improvements.Values)
        {
            Ref(x.Id, x.Tech, Techs); Ref(x.Id, x.GrowsTo, Improvements); Refs(x.Id, x.TechYields.Keys, Techs); Tokens(x.Id, x.On);
        }
        foreach (var x in Buildings.Values)
        {
            Ref(x.Id, x.Tech, Techs); Ref(x.Id, x.ReplacedBy, Buildings); Ref(x.Id, x.Civic, Civics); Refs(x.Id, x.Requires, Buildings);
            Refs(x.Id, x.All.Concat(x.Any).Concat(x.Provides).Concat(x.With.Keys).Concat(x.Speed.Keys), Resources);
            Refs(x.Id, x.Slots.Keys, Specialists); Ref(x.Id, x.Great, great); Tokens(x.Id, x.Near);
            foreach (var bonus in x.Tiles)
            {
                if (bonus.On.Length == 0 || bonus.Yield == default) e.Add($"{x.Id}: a tile bonus needs 'on' and 'yield'");
                Tokens(x.Id, bonus.On.Where(k => !Resources.ContainsKey(k) && !Improvements.ContainsKey(k) && KindOf(k) == null));
            }
            foreach (var fx in x.Effects.Keys.Concat(x.PerPop.Keys).Where(EmpireOnly.Contains)) e.Add($"{x.Id}: {fx} only works under 'empire' or 'tiles'");
        }
        foreach (var x in Units.Values)
        {
            Ref(x.Id, x.Tech, Techs); Ref(x.Id, x.Upgrade, Units); Refs(x.Id, x.All.Concat(x.Any), Resources); Ref(x.Id, x.Tames, Resources);
            Tokens(x.Id, x.Habitat.Concat(x.Terrain.Keys));
        }
        foreach (var x in Civics.Values) Ref(x.Id, x.Tech, Techs);
        foreach (var x in Religions.Values) Ref(x.Id, x.Tech, Techs);
        foreach (var x in Civs.Values) Refs(x.Id, x.Traits, Traits);
        foreach (var x in Promotions.Values) Refs(x.Id, x.Requires, Promotions);
        return e;
    }

    /// <summary>Effects that are read from the empire totals, and so do nothing as the effect of a single city.</summary>
    static readonly Fx[] EmpireOnly = [Fx.SeaFood, Fx.SeaCommerce, Fx.ForestProduction, Fx.CityLimit, Fx.FreeUnits, Fx.HuntPct, Fx.WorkerPct];

    public static ResourceKind? KindOf(string token) => token switch
    {
        "animal" => ResourceKind.Animal, "sea" => ResourceKind.Sea, "plant" => ResourceKind.Plant, "mineral" => ResourceKind.Mineral, _ => null
    };

    void ComputeTechDepths()
    {
        var visiting = new HashSet<string>();
        var done = new HashSet<string>();
        int Depth(TechDef t)
        {
            if (done.Contains(t.Id)) return t.Depth;
            if (!visiting.Add(t.Id)) throw new InvalidDataException($"Tech cycle at '{t.Id}'.");
            t.Depth = !t.Parents.Any() ? 0 : t.Parents.Max(r => Depth(Techs[r])) + 1;
            done.Add(t.Id);
            return t.Depth;
        }
        foreach (var t in Techs.Values) Depth(t);

    }

    TechLayout? _layout;
    /// <summary>Where the tech tree screen draws everything.</summary>
    public TechLayout TechLayout => _layout ??= new(Techs);

    public int BaseTechCost(TechDef t) => (int)Math.Round((10 + 5.5 * Math.Pow(t.Depth, 1.75) + 0.065 * Math.Pow(t.Depth, 4)) * t.CostFactor);

    /// <summary>Human-readable list of what a technology unlocks.</summary>
    public List<string> UnlocksOf(string tech)
    {
        var l = new List<string>();
        l.AddRange(Techs[tech].Mechanics.Select(m => "★ " + MechanicName(m)));
        l.AddRange(Units.Values.Where(u => u.Tech == tech).Select(u => "Unit: " + u.Name));
        l.AddRange(Buildings.Values.Where(b => b.Tech == tech).Select(b => (b.IsWonder ? "Wonder: " : "Building: ") + b.Name));
        l.AddRange(Improvements.Values.Where(i => i.Tech == tech).Select(i => "Improvement: " + i.Name));
        l.AddRange(Improvements.Values.Where(i => i.TechYields.ContainsKey(tech)).Select(i => "Better " + i.Name));
        l.AddRange(Resources.Values.Where(r => r.Reveal == tech).Select(r => "Reveals: " + r.Name));
        l.AddRange(Civics.Values.Where(c => c.Tech == tech).Select(c => "Civic: " + c.Name));
        l.AddRange(Religions.Values.Where(c => c.Tech == tech).Select(c => "Founds: " + c.Name));
        if (tech == Game.TrailTech) l.Add("Route: Trail");
        if (tech == Game.RoadTech) l.Add("Route: Road");
        if (tech == Game.ClearTech) l.Add("Clear forest and jungle");
        if (Techs[tech].Effects.Count > 0) l.Add("Effect: " + Describe(Techs[tech].Effects));
        return l;
    }

    public static string MechanicName(Mechanic m) => m switch
    {
        Mechanic.ResourceTrade => "Resource trading",
        Mechanic.Taming => "Capturing animals",
        Mechanic.Government => "Civics",
        Mechanic.PermanentSettlement => "Unlimited settlement size",
        Mechanic.Treasury => "Gold & upkeep",
        Mechanic.OpenBorders => "Open borders",
        Mechanic.Specialists => "Specialists & great people",
        Mechanic.Taxation => "Free tax slider",
        Mechanic.Wonders => "World wonders",
        Mechanic.War => "Declaring war",
        Mechanic.Hunting => "Hunting wild animals",
        Mechanic.Culture => "Culture & borders",
        _ => m.ToString()
    };

    public string Describe(TileBonus b)
    {
        string Name(string k) => Resources.TryGetValue(k, out var r) ? r.Name : Improvements.TryGetValue(k, out var i) ? i.Name
            : KindOf(k) is { } kind ? kind.ToString().ToLower() + " resource" : k.Replace('/', ' ');
        var y = new[] { (b.Yield.Food, "food"), (b.Yield.Production, "production"), (b.Yield.Commerce, "commerce") }
            .Where(p => p.Item1 != 0).Select(p => $"{p.Item1:+0;-0} {p.Item2}");
        return $"{string.Join(", ", y)} on worked {string.Join(", ", b.On.Select(Name))} tiles";
    }

    public static string Describe(Effects fx) => string.Join(", ", fx.Select(p => Describe(p.Key, p.Value)));

    public static string Describe(Fx fx, double v)
    {
        string n = (v >= 0 ? "+" : "") + v.ToString("0.##", CultureInfo.InvariantCulture);
        return fx switch
        {
            Fx.FoodPct or Fx.ProductionPct or Fx.CommercePct or Fx.SciencePct or Fx.GoldPct or Fx.CulturePct => $"{n}% {fx.ToString()[..^3].ToLower()}",
            Fx.MilitaryPct => $"{n}% military production",
            Fx.WonderPct => $"{n}% wonder production",
            Fx.WorkerPct => $"{n}% worker speed",
            Fx.GreatPeoplePct => $"{n}% great people",
            Fx.HuntPct => $"{n}% hunting yields",
            Fx.UpkeepPct => $"{n}% city upkeep",
            Fx.Defense => $"{n}% city defence",
            Fx.MaxPop => $"{n} settlement size limit",
            Fx.FoodKept => $"{n}% food kept on growth",
            Fx.HealRate => $"{n} HP healed per turn",
            Fx.UnitXp => $"{n} XP for new units",
            Fx.HunterXp => $"{n} XP for recon units",
            Fx.MountedXp => $"{n} XP for mounted units",
            Fx.NavalXp => $"{n} XP for ships",
            Fx.SeaFood => $"{n} food on worked sea tiles",
            Fx.SeaCommerce => $"{n} commerce on worked sea tiles",
            Fx.ForestProduction => $"{n} production on worked forests",
            Fx.CityLimit => $"{n} settlement limit",
            Fx.FreeUnits => $"{n} free units",
            _ => $"{n} {fx.ToString().ToLower()}"
        };
    }
}

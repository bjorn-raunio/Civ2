namespace Civ2.Core;

/// <summary>Empire-wide totals, recomputed on demand.</summary>
public class Empire
{
    public Dictionary<string, int> Resources { get; } = [];   // copies available after trade
    public Effects Fx { get; } = [];
    public bool HasResource(string id) => Resources.GetValueOrDefault(id) > 0;
}

/// <summary>Everything a city produces and suffers this turn.</summary>
public class CityStats
{
    public double Food, Eaten, Production, Commerce, Science, Gold, Culture, Upkeep, GreatPoints;
    public double Surplus => Food - Eaten;
    public int Health, Unhealth, Happy, Unhappy, Angry, Defense, MaxPop;
    public bool Besieged;
    public Effects Fx = [];
    public HashSet<string> Idle = [];
    public List<TileBonus> TileBonuses = [];
    public Dictionary<string, int> Slots = [];
}

public partial class Game
{
    readonly Dictionary<int, Empire> _empires = [];
    readonly Dictionary<int, CityStats> _stats = [];

    /// <summary>Drops cached totals. Call after anything that changes cities, tiles, techs or deals.</summary>
    public void Invalidate() { _empires.Clear(); _stats.Clear(); }

    // ───────────── resources ─────────────
    public bool IsConnected(Player p, Tile t)
    {
        if (t.Resource == null || t.Owner != p.Id || !ResourceVisible(p, t)) return false;
        return t.CityId >= 0 || t.Improvement != null && R.Resources[t.Resource].By.Contains(t.Improvement);
    }

    public Empire Of(Player p)
    {
        if (_empires.TryGetValue(p.Id, out var e)) return e;
        _empires[p.Id] = e = new Empire();
        if (IsWild(p.Id)) return e;
        foreach (var t in Map.Tiles) if (IsConnected(p, t)) Bump(e, t.Resource!, 1);
        foreach (var d in S.Deals)
        {
            if (d.A == p.Id) { if (d.FromA != null) Bump(e, d.FromA, -1); if (d.FromB != null) Bump(e, d.FromB, 1); }
            if (d.B == p.Id) { if (d.FromB != null) Bump(e, d.FromB, -1); if (d.FromA != null) Bump(e, d.FromA, 1); }
        }
        // Production chains: keep switching workshops on until no new goods appear.
        var cities = CitiesOf(p).ToList();
        var producing = new HashSet<(int, string)>();
        for (bool changed = true; changed;)
        {
            changed = false;
            foreach (var c in cities)
                foreach (var id in c.Buildings)
                {
                    var b = R.Buildings[id];
                    if (b.Provides.Length == 0 || producing.Contains((c.Id, id)) || !InputsMet(e, b)) continue;
                    producing.Add((c.Id, id)); changed = true;
                    foreach (var r in b.Provides) Bump(e, r, 1);
                }
        }
        foreach (var t in p.Techs) e.Fx.Add(R.Techs[t].Effects);
        foreach (var t in Civ(p).Traits) e.Fx.Add(R.Traits[t].Effects);
        if (p.Anarchy == 0) foreach (var c in p.Civics.Values) e.Fx.Add(R.Civics[c].Effects);
        foreach (var r in e.Resources.Where(r => r.Value > 0)) e.Fx.Add(R.Resources[r.Key].Effects);
        foreach (var c in cities) foreach (var b in c.Buildings) if (IsActive(e, R.Buildings[b])) e.Fx.Add(R.Buildings[b].Empire);
        return e;
    }

    static void Bump(Empire e, string id, int n) => e.Resources[id] = e.Resources.GetValueOrDefault(id) + n;
    static bool InputsMet(Empire e, BuildingDef b) => b.All.All(e.HasResource) && (b.Any.Length == 0 || b.Any.Any(e.HasResource));
    /// <summary>Wonders keep working forever; ordinary workshops stand idle without their materials.</summary>
    static bool IsActive(Empire e, BuildingDef b) => b.IsWonder || InputsMet(e, b);

    // ───────────── tiles ─────────────
    public Yield TileYield(Player p, Tile t)
    {
        if (!t.Passable) return default;
        int f = 0, pr = 0, c = 0;
        switch (t.Terrain)
        {
            case Terrain.Grassland: f = 2; break;
            case Terrain.Plains: f = 1; pr = 1; break;
            case Terrain.Tundra: case Terrain.Marsh: f = 1; break;
            case Terrain.Coast: f = 1; c = 1; break;
            case Terrain.Ocean: f = 1; break;
        }
        if (t.Elevation == Elevation.Hills) { f = Math.Max(0, f - 1); pr++; }
        switch (t.Feature)
        {
            case Feature.Forest: pr++; break;
            case Feature.Oasis: f += 3; c += 2; break;
            case Feature.Floodplain: f += t.Terrain == Terrain.Desert ? 3 : 1; break;
        }
        if (t.River) c++;
        if (ResourceVisible(p, t))
        {
            var r = R.Resources[t.Resource!]; f += r.Yield.Food; pr += r.Yield.Production; c += r.Yield.Commerce;
            if (IsConnected(p, t)) { f += r.Improved.Food; pr += r.Improved.Production; c += r.Improved.Commerce; }
        }
        if (t.Improvement != null && t.CityId < 0)
        {
            var i = R.Improvements[t.Improvement];
            f += i.Yield.Food; pr += i.Yield.Production; c += i.Yield.Commerce;
            foreach (var (tech, y) in i.TechYields) if (p.Techs.Contains(tech)) { f += y.Food; pr += y.Production; c += y.Commerce; }
        }
        var fx = Of(p).Fx;
        if (t.IsWater) { f += (int)fx.Get(Fx.SeaFood); if (f > 0) c += (int)fx.Get(Fx.SeaCommerce); }
        if (t.Feature == Feature.Forest) pr += (int)fx.Get(Fx.ForestProduction);
        if (t.CityId >= 0) { f = Math.Max(f, 2); pr = Math.Max(pr, 1); c = Math.Max(c, 1); }
        return new(f, pr, c);
    }

    public bool Matches(Player p, Tile t, TileBonus b) => b.On.Any(k =>
        R.Resources.ContainsKey(k) ? t.Resource == k && ResourceVisible(p, t)
        : Rules.KindOf(k) is { } kind ? ResourceVisible(p, t) && R.Resources[t.Resource!].Kind == kind
        : R.Improvements.ContainsKey(k) ? t.Improvement == k
        : MapTokens.Loose(t, k));

    /// <summary>What a citizen of this city gets from a tile, including the bonuses of the city's buildings.</summary>
    public Yield TileYield(City c, Tile t)
    {
        var p = P(c.Owner); var y = TileYield(p, t);
        if (!t.Passable || t.CityId >= 0) return y;
        foreach (var b in Stats(c).TileBonuses) if (Matches(p, t, b)) y += b.Yield;
        return y;
    }

    /// <summary>How many tiles the citizens of this city could work that a bonus applies to.</summary>
    public int TilesFor(City c, TileBonus b) => WorkableTiles(c).Count(t => Matches(P(c.Owner), t, b));

    /// <summary>The building that would have to make way, because the city has room for only one of its group.</summary>
    public BuildingDef? Rival(City c, BuildingDef b) => b.Group == null ? null
        : c.Buildings.Select(id => R.Buildings[id]).FirstOrDefault(o => o.Group == b.Group && o != b);

    // ───────────── cities ─────────────
    static readonly int[] CultureLevels = [20, 120, 500, 1600];
    /// <summary>Border radius, 1 (camp) to 5 (renowned).</summary>
    public int BorderRadius(City c) => 1 + CultureLevels.Count(l => c.Culture >= l * Pace);
    public double? NextCultureLevel(City c) { var l = CultureLevels.Where(l => c.Culture < l * Pace); return l.Any() ? l.First() * Pace : null; }

    public string SizeName(City c) => EraOf(P(c.Owner)) == Era.Prehistoric ? "Camp"
        : c.Pop < 5 ? "Village" : c.Pop < 10 ? "Town" : "City";

    public int CityLimit(Player p) => 2 + (int)Of(p).Fx.Get(Fx.CityLimit);

    public CityStats Stats(City c)
    {
        if (_stats.TryGetValue(c.Id, out var s)) return s;
        _stats[c.Id] = s = new CityStats();
        var p = P(c.Owner);
        var e = Of(p);
        var fx = s.Fx;
        fx.Add(e.Fx);
        foreach (var id in c.Buildings)
        {
            var b = R.Buildings[id];
            if (!IsActive(e, b)) { s.Idle.Add(id); continue; }
            fx.Add(b.Effects); fx.Add(b.PerPop, c.Pop); s.TileBonuses.AddRange(b.Tiles);
            foreach (var (res, extra) in b.With) if (e.HasResource(res)) fx.Add(extra);
            foreach (var (k, n) in b.Slots) s.Slots[k] = s.Slots.GetValueOrDefault(k) + n;
        }
        bool specialists = Has(p, Mechanic.Specialists);
        foreach (var (k, n) in c.Specialists.ToList())
        {
            int allowed = specialists ? Math.Min(n, s.Slots.GetValueOrDefault(k)) : 0;
            if (allowed != n) { if (allowed <= 0) c.Specialists.Remove(k); else c.Specialists[k] = allowed; }
            fx.Add(R.Specialists[k].Effects, allowed);
        }
        foreach (var (k, n) in c.Settled) fx.Add(R.Specialists[k].Effects, 2 * n);
        if (p.StateReligion != null && c.Religions.Contains(p.StateReligion))
        {
            bool cult = p.Civics.Values.Any(v => R.Civics[v].StateReligion);
            fx[Fx.Happiness] = fx.Get(Fx.Happiness) + (cult ? 2 : 1);
            if (cult) fx[Fx.ProductionPct] = fx.Get(Fx.ProductionPct) + 10;
        }
        fx[Fx.Culture] = fx.Get(Fx.Culture) + 0.5 * c.Religions.Count;

        // health and mood
        var radius = Map.CityRadius(c.X, c.Y).ToList();
        bool water = radius.Any(t => Map.Dist(t.X, t.Y, c.X, c.Y) <= 1 && (t.River || t.Terrain == Terrain.Coast));
        s.Health = (int)Math.Floor(4 + (water ? 1 : 0) + fx.Get(Fx.Health));
        int crowding = Math.Max(0, c.Pop - 8);                                    // large towns are dirty and restless
        s.Unhealth = c.Pop + crowding + (int)(radius.Count(t => t.Feature is Feature.Jungle or Feature.Floodplain || t.Terrain == Terrain.Marsh) * 0.25);
        s.Happy = (int)Math.Floor(6 + fx.Get(Fx.Happiness));
        s.Unhappy = c.Pop + crowding + (c.RushAnger + 9) / 10;
        s.Angry = Has(p, Mechanic.Happiness) ? Math.Clamp(s.Unhappy - s.Happy, 0, c.Pop) : 0;
        s.MaxPop = Has(p, Mechanic.PermanentSettlement) ? 99 : 4 + (int)fx.Get(Fx.MaxPop);
        s.Defense = (int)fx.Get(Fx.Defense) + 5 * (BorderRadius(c) - 1);
        s.Besieged = Map.Neighbors(TileOf(c)).Any(t => UnitsAt(t.X, t.Y).Any(u => D(u).Strength > 0 && D(u).Class != UnitClass.Animal && AtWar(u.Owner, c.Owner)));

        // citizens
        AssignCitizens(c, s, p);
        var center = TileYield(p, TileOf(c));
        double f = center.Food, pr = center.Production, com = center.Commerce;
        foreach (int i in c.Worked) { var y = TileYield(c, Map.Tiles[i]); f += y.Food; pr += y.Production; com += y.Commerce; }

        pr += Math.Max(0, c.Pop - s.Angry - c.Specialists.Values.Sum() - c.Worked.Count);          // labourers without land to work

        double bonus = p.Human ? 1 : S.Settings.Difficulty switch { 0 => 0.85, 1 => 1.0, 2 => 1.2, _ => 1.45 };
        double Pct(Fx x) => Math.Max(0.1, 1 + fx.Get(x) / 100);
        s.Food = (f + fx.Get(Fx.Food)) * Pct(Fx.FoodPct);
        s.Eaten = 2 * c.Pop + Math.Max(0, s.Unhealth - s.Health);
        s.Production = Math.Max(1, (pr + fx.Get(Fx.Production)) * Pct(Fx.ProductionPct) * bonus);
        s.Commerce = (com + fx.Get(Fx.Commerce)) * Pct(Fx.CommercePct);
        bool treasury = Has(p, Mechanic.Treasury);
        double rate = treasury ? p.ScienceRate / 100.0 : 1;
        s.Science = (s.Commerce * rate + fx.Get(Fx.Science) + 0.5 * c.Pop) * Pct(Fx.SciencePct) * bonus;
        s.Gold = treasury ? (s.Commerce * (1 - rate) + fx.Get(Fx.Gold)) * Pct(Fx.GoldPct) : 0;
        s.Culture = Has(p, Mechanic.Culture) ? Math.Max(0, (1 + fx.Get(Fx.Culture)) * Pct(Fx.CulturePct)) : 0;
        s.GreatPoints = specialists ? (3 * c.Specialists.Values.Sum() + c.Buildings.Count(b => R.Buildings[b].Great != null)) * Pct(Fx.GreatPeoplePct) : 0;
        if (p.Anarchy > 0) { s.Production = 1; s.Science = 0; s.Gold = 0; }
        if (treasury)
        {
            int n = CitiesOf(p).Count();
            double dist = Capital(p) is { } cap ? Map.Dist(c.X, c.Y, cap.X, cap.Y) : 10;
            s.Upkeep = Math.Max(0, (0.5 + 0.08 * dist + 0.3 * (n - 1) + 0.1 * c.Pop) * Math.Max(0.1, 1 + fx.Get(Fx.UpkeepPct) / 100));
        }
        return s;
    }

    /// <summary>Puts free citizens on the best tiles according to the city's focus.</summary>
    void AssignCitizens(City c, CityStats s, Player p)
    {
        int spec = c.Specialists.Values.Sum();
        int workers = c.Pop - s.Angry - spec;
        while (workers < 0 && c.Specialists.Count > 0)
        {
            var k = c.Specialists.Keys.First();
            s.Fx.Add(R.Specialists[k].Effects, -1);
            if (--c.Specialists[k] == 0) c.Specialists.Remove(k);
            workers++;
        }
        var taken = S.Cities.Where(o => o != c && o.Owner == c.Owner).SelectMany(o => o.Worked).ToHashSet();
        var options = WorkableTiles(c).Where(t => !taken.Contains(Map.Index(t))).Select(t => (i: Map.Index(t), y: TileYield(c, t))).ToList();
        c.Worked.Clear();
        c.Locked.RemoveWhere(i => options.All(o => o.i != i));
        double food = TileYield(p, TileOf(c)).Food + s.Fx.Get(Fx.Food);
        double need = 2 * c.Pop + Math.Max(0, s.Unhealth - s.Health);
        bool full = c.Pop >= s.MaxPop || Has(p, Mechanic.Happiness) && s.Unhappy >= s.Happy;
        foreach (int i in c.Locked.Take(Math.Max(0, workers)).ToList())
        {
            c.Worked.Add(i); workers--; food += options.First(o => o.i == i).y.Food;
            options.RemoveAll(o => o.i == i);
        }
        for (; workers > 0 && options.Count > 0; workers--)
        {
            double wf = food < need ? 4 : full ? 0.8 : 2.6, wp = 2.1, wc = 1.3;
            if (c.Focus == Focus.Food) wf += 3;
            if (c.Focus == Focus.Production) wp += 3;
            if (c.Focus == Focus.Commerce) wc += 3;
            var best = options.MaxBy(o => o.y.Food * wf + o.y.Production * wp + o.y.Commerce * wc);
            c.Worked.Add(best.i); food += best.y.Food; options.Remove(best);
        }
    }

    public IEnumerable<Tile> WorkableTiles(City c) =>
        Map.CityRadius(c.X, c.Y).Where(t => t.Owner == c.Owner && t.CityId < 0 && t.Passable
            && !UnitsAt(t.X, t.Y).Any(u => D(u).Strength > 0 && AtWar(u.Owner, c.Owner)));

    public void ToggleTile(City c, Tile t)
    {
        int i = Map.Index(t);
        if (!c.Locked.Remove(i))
        {
            if (!WorkableTiles(c).Contains(t)) return;
            if (S.Cities.Any(o => o != c && o.Owner == c.Owner && o.Locked.Contains(i))) return;
            foreach (var o in S.Cities.Where(o => o != c && o.Owner == c.Owner)) o.Worked.Remove(i);
            if (c.Locked.Count >= c.Pop) c.Locked.Remove(c.Locked.First());
            c.Locked.Add(i);
        }
        Invalidate();
    }

    public bool ChangeSpecialist(City c, string kind, int delta)
    {
        var s = Stats(c);
        int now = c.Specialists.GetValueOrDefault(kind), next = now + delta;
        if (next < 0 || delta > 0 && (next > s.Slots.GetValueOrDefault(kind) || c.Specialists.Values.Sum() >= c.Pop - s.Angry)) return false;
        if (next == 0) c.Specialists.Remove(kind); else c.Specialists[kind] = next;
        Invalidate();
        return true;
    }

    public double GrowthNeeded(City c) => (14 + 6 * c.Pop) * Pace;

    // ───────────── production ─────────────
    public static bool IsUnit(string item) => item.StartsWith("u:");
    public static bool IsBuilding(string item) => item.StartsWith("b:");
    public static bool IsProcess(string item) => item.StartsWith("p:");
    public string ItemName(string item) => IsUnit(item) ? R.Units[item[2..]].Name : IsBuilding(item) ? R.Buildings[item[2..]].Name
        : item switch { "p:science" => "Pursue knowledge", "p:gold" => "Gather wealth", _ => "Celebrate culture" };
    public double ItemCost(string item) => IsProcess(item) ? double.PositiveInfinity
        : Math.Round((IsUnit(item) ? R.Units[item[2..]].Cost : R.Buildings[item[2..]].Cost) * Pace);

    public double ProductionFor(City c, string? item)
    {
        var s = Stats(c);
        if (item == null || IsProcess(item)) return s.Production;
        double pct = 0;
        if (IsUnit(item)) { if (R.Units[item[2..]].IsMilitary) pct += s.Fx.Get(Fx.MilitaryPct); }
        else
        {
            var b = R.Buildings[item[2..]];
            if (b.IsWonder) pct += s.Fx.Get(Fx.WonderPct);
            var e = Of(P(c.Owner));
            foreach (var (res, v) in b.Speed) if (e.HasResource(res)) pct += v;
        }
        return s.Production * (1 + pct / 100);
    }

    public int TurnsToBuild(City c, string item) => IsProcess(item) ? 999
        : (int)Math.Max(1, Math.Ceiling((ItemCost(item) - (c.Queue.FirstOrDefault() == item ? c.Production : 0)) / ProductionFor(c, item)));

    /// <summary>Null when the item can be built, otherwise the reason it cannot.</summary>
    public string? WhyNotBuild(City c, string item)
    {
        var p = P(c.Owner); var e = Of(p); var tile = TileOf(c);
        string? Resources(string[] all, string[] any)
        {
            var missing = all.Where(r => !e.HasResource(r)).Select(r => R.Resources[r].Name).ToList();
            if (missing.Count > 0) return "Needs " + string.Join(" and ", missing);
            if (any.Length > 0 && !any.Any(e.HasResource)) return "Needs " + string.Join(" or ", any.Select(r => R.Resources[r].Name));
            return null;
        }
        if (IsProcess(item)) return item switch
        {
            "p:science" => Knows(p, "tally_marks") ? null : "Needs Tally Marks",
            "p:gold" => Has(p, Mechanic.Treasury) ? null : "Needs Trade",
            _ => Has(p, Mechanic.Culture) ? null : "Needs Oral Tradition"
        };
        if (IsUnit(item))
        {
            var u = R.Units[item[2..]];
            if (!u.IsBuildable) return "Cannot be trained";
            if (!Knows(p, u.Tech)) return "Needs " + R.Techs[u.Tech!].Name;
            if (u.Domain == Domain.Sea && !Map.Neighbors(tile).Any(t => t.IsWater)) return "Needs a coastal city";
            if (u.PopCost > 0 && c.Pop <= u.PopCost) return $"Needs population {u.PopCost + 1}";
            if (u.Can(Ability.Found) && CitiesOf(p).Count() + UnitsOf(p).Count(x => D(x).Can(Ability.Found)) >= CityLimit(p)) return $"Settlement limit reached ({CityLimit(p)})";
            if (u.NeedsReligion && c.Religions.Count == 0) return "Needs a religion in the city";
            return Resources(u.All, u.Any);
        }
        var b = R.Buildings[item[2..]];
        if (b.Auto) return "Cannot be built";
        if (c.Buildings.Contains(b.Id)) return "Already built";
        if (!Knows(p, b.Tech)) return "Needs " + R.Techs[b.Tech!].Name;
        if (b.Kind == BuildingKind.World && !Has(p, Mechanic.Wonders)) return "Needs " + TechFor(Mechanic.Wonders);
        if (b.Kind == BuildingKind.World && S.WondersBuilt.ContainsKey(b.Id)) return "Already built in the world";
        if (b.Kind == BuildingKind.National && CitiesOf(p).Any(o => o.Buildings.Contains(b.Id))) return "Already built in our lands";
        if (b.IsWonder && CitiesOf(p).Any(o => o != c && o.Queue.Contains(item))) return "Under construction elsewhere";
        if (b.ReplacedBy != null && c.Buildings.Contains(b.ReplacedBy)) return "Obsolete";
        if (b.Group != null)
        {
            if (c.Queue.FirstOrDefault(q => q != item && IsBuilding(q) && R.Buildings[q[2..]].Group == b.Group) is { } planned) return $"{ItemName(planned)} is already planned";
            if (Rival(c, b) is { } rival && c.Buildings.Select(o => R.Buildings[o]).FirstOrDefault(o => !o.IsWonder && o.Requires.Contains(rival.Id)) is { } user)
                return $"{user.Name} depends on {rival.Name}";
        }
        if (b.Requires.FirstOrDefault(r => !c.Buildings.Contains(r)) is { } need) return "Needs " + R.Buildings[need].Name;
        if (b.Religion && c.Religions.Count == 0) return "Needs a religion in the city";
        if (b.Civic != null && !p.Civics.ContainsValue(b.Civic)) return "Needs civic " + R.Civics[b.Civic].Name;
        if (b.Near.Length > 0 && !Map.CityRadius(c.X, c.Y).Any(t => MapTokens.AnyLoose(t, b.Near))) return "Needs nearby " + string.Join(" or ", b.Near);
        return Resources(b.All, b.Any);
    }

    public bool CanBuild(City c, string item) => WhyNotBuild(c, item) == null;

    /// <summary>A unit is outdated once its successor can be trained in the same city.</summary>
    public bool IsOutdated(City c, UnitDef u)
    {
        for (var next = u.Upgrade; next != null; next = R.Units[next].Upgrade) if (CanBuild(c, "u:" + next)) return true;
        return false;
    }

    public IEnumerable<string> Buildable(City c)
    {
        foreach (var u in R.Units.Values) if (u.IsBuildable && CanBuild(c, "u:" + u.Id) && !IsOutdated(c, u)) yield return "u:" + u.Id;
        foreach (var b in R.Buildings.Values) if (CanBuild(c, "b:" + b.Id)) yield return "b:" + b.Id;
        foreach (var p in new[] { "p:science", "p:gold", "p:culture" }) if (CanBuild(c, p)) yield return p;
    }

    public bool Enqueue(City c, string item, bool front = false)
    {
        if (!CanBuild(c, item) || IsBuilding(item) && c.Queue.Contains(item)) return false;
        if (front) c.Queue.Insert(0, item); else c.Queue.Add(item);
        return true;
    }

    public int PopRushCost(City c) => c.Queue.Count == 0 || IsProcess(c.Queue[0]) ? 0 : (int)Math.Ceiling((ItemCost(c.Queue[0]) - c.Production) / (25 * Pace));
    public bool CanPopRush(City c) => P(c.Owner).Civics.Values.Any(v => R.Civics[v].AllowPopRush) && PopRushCost(c) is > 0 and var n && n <= c.Pop / 2;
    public bool PopRush(City c)
    {
        if (!CanPopRush(c)) return false;
        c.Pop -= PopRushCost(c); c.Production = ItemCost(c.Queue[0]); c.RushAnger += 15;
        Invalidate();
        return true;
    }

    public int GoldRushCost(City c) => c.Queue.Count == 0 || IsProcess(c.Queue[0]) ? 0 : (int)Math.Ceiling(Math.Max(0, ItemCost(c.Queue[0]) - c.Production) * 3);
    public bool CanGoldRush(City c) => Knows(P(c.Owner), "taxation") && GoldRushCost(c) is > 0 and var n && P(c.Owner).Gold >= n;
    public bool GoldRush(City c)
    {
        if (!CanGoldRush(c)) return false;
        P(c.Owner).Gold -= GoldRushCost(c); c.Production = ItemCost(c.Queue[0]);
        return true;
    }

    // ───────────── empire totals ─────────────
    public int FreeUnits(Player p) => 5 + 2 * CitiesOf(p).Count() + (int)Of(p).Fx.Get(Fx.FreeUnits);
    public double UnitUpkeep(Player p) => Math.Max(0, UnitsOf(p).Count(u => !D(u).Special) - FreeUnits(p)) * 0.75;
    public double CivicUpkeep(Player p) => !Has(p, Mechanic.Treasury) ? 0 : p.Civics.Values.Sum(c => R.Civics[c].Upkeep) * (0.3 + 0.12 * CitiesOf(p).Count());
    public double DealIncome(Player p) => S.Deals.Sum(d => d.A == p.Id ? d.GoldFromB - d.GoldFromA : d.B == p.Id ? d.GoldFromA - d.GoldFromB : 0);

    /// <summary>Before there is gold, surplus units cost knowledge instead: elders must feed them.</summary>
    public double SciencePerTurn(Player p) =>
        Math.Max(0, CitiesOf(p).Sum(c => Stats(c).Science + (c.Queue.FirstOrDefault() == "p:science" ? Stats(c).Production * 0.5 : 0)) - (Has(p, Mechanic.Treasury) ? 0 : UnitUpkeep(p)));

    public double GoldPerTurn(Player p) => !Has(p, Mechanic.Treasury) ? 0
        : CitiesOf(p).Sum(c => Stats(c).Gold - Stats(c).Upkeep + (c.Queue.FirstOrDefault() == "p:gold" ? Stats(c).Production * 0.5 : 0)) - UnitUpkeep(p) - CivicUpkeep(p) + DealIncome(p);

    public int MinScienceRate(Player p) => !Has(p, Mechanic.Treasury) ? 100 : Has(p, Mechanic.Taxation) ? 0 : 50;
    public void SetScienceRate(Player p, int rate) { p.ScienceRate = Math.Clamp(rate, MinScienceRate(p), 100); Invalidate(); }

    // ───────────── research ─────────────
    public double TechCost(Player p, string tech)
    {
        // Knowledge spreads: every known civilisation that has the technology makes it cheaper.
        double diffusion = Math.Min(0.35, 0.08 * p.Met.Count(o => P(o).Alive && P(o).Techs.Contains(tech)));
        return Math.Round(R.BaseTechCost(R.Techs[tech]) * Pace * (1 - diffusion));
    }
    public bool CanResearch(Player p, string tech) => !p.Techs.Contains(tech) && R.Techs[tech].Requires.All(p.Techs.Contains)
        && (R.Techs[tech].AnyOf.Length == 0 || R.Techs[tech].AnyOf.Any(p.Techs.Contains));
    public IEnumerable<TechDef> Researchable(Player p) => R.Techs.Values.Where(t => CanResearch(p, t.Id));
    public int TurnsToResearch(Player p, string tech)
    {
        double sci = SciencePerTurn(p);
        return sci <= 0 ? 999 : (int)Math.Max(1, Math.Ceiling((TechCost(p, tech) - p.Progress.GetValueOrDefault(tech)) / sci));
    }

    /// <summary>Everything still missing for a technology, itself included, taking the cheapest way where there is a choice.</summary>
    HashSet<string> MissingFor(Player p, string tech, Dictionary<string, HashSet<string>> known)
    {
        if (p.Techs.Contains(tech)) return [];
        if (known.TryGetValue(tech, out var set)) return set;
        set = [tech];
        foreach (var r in R.Techs[tech].Requires) set.UnionWith(MissingFor(p, r, known));
        if (CheapestWay(p, R.Techs[tech], set, known) is { } way) set.UnionWith(MissingFor(p, way, known));
        return known[tech] = set;
    }

    /// <summary>The alternative that adds the least cost to a plan, or null if one is known or planned already.</summary>
    string? CheapestWay(Player p, TechDef t, ICollection<string> plan, Dictionary<string, HashSet<string>> known) =>
        t.AnyOf.Length == 0 || t.AnyOf.Any(a => p.Techs.Contains(a) || plan.Contains(a)) ? null
        : t.AnyOf.MinBy(a => MissingFor(p, a, known).Where(x => !plan.Contains(x)).Sum(x => TechCost(p, x)));

    /// <summary>Researches a technology, queueing any missing prerequisites first.</summary>
    public void SetResearch(Player p, string tech)
    {
        var plan = new List<string>(); var known = new Dictionary<string, HashSet<string>>();
        void Visit(string t)
        {
            if (p.Techs.Contains(t) || plan.Contains(t)) return;
            foreach (var r in R.Techs[t].Requires.OrderBy(r => R.Techs[r].Depth)) Visit(r);
            if (CheapestWay(p, R.Techs[t], plan, known) is { } way) Visit(way);
            plan.Add(t);
        }
        Visit(tech);
        p.ResearchQueue = plan;
        NextResearch(p);
    }

    void NextResearch(Player p)
    {
        p.ResearchQueue.RemoveAll(p.Techs.Contains);
        p.Researching = p.ResearchQueue.FirstOrDefault(t => CanResearch(p, t));
    }

    public void GrantTech(Player p, string tech)
    {
        if (!p.Techs.Add(tech)) return;
        p.Progress.Remove(tech);
        var t = R.Techs[tech];
        Log(p, LogKind.Tech, $"We have learned {t.Name}!" + string.Concat(t.Mechanics.Select(m => $" New mechanic: {Rules.MechanicName(m)}.")));
        Invalidate();
        if (R.Religions.Values.FirstOrDefault(r => r.Tech == tech) is { } rel && !S.ReligionsFounded.ContainsKey(rel.Id)
            && CitiesOf(p).OrderBy(c => c.Religions.Count).ThenByDescending(c => c.Pop).FirstOrDefault() is { } holy)
        {
            S.ReligionsFounded[rel.Id] = holy.Id;
            holy.Religions.Add(rel.Id); holy.Culture += 10;
            LogAll(LogKind.World, $"{rel.Name} has been founded in {holy.Name} by {NameOf(p.Id)}.", holy.X, holy.Y);
            if (p.StateReligion == null && !p.Human) p.StateReligion = rel.Id;
        }
        NextResearch(p);
        Invalidate();
    }

    // ───────────── civics ─────────────
    public bool CanAdopt(Player p, CivicDef c) => Has(p, Mechanic.Government) && Knows(p, c.Tech) && p.Civics[c.Category] != c.Id && p.Anarchy == 0;
    /// <summary>Adopts one or more civics at the price of a single turn of anarchy.</summary>
    public bool Adopt(Player p, IEnumerable<string> civics)
    {
        var change = civics.Select(c => R.Civics[c]).Where(c => CanAdopt(p, c)).ToList();
        if (change.Count == 0) return false;
        foreach (var c in change) p.Civics[c.Category] = c.Id;
        p.Anarchy = 1;
        Log(p, LogKind.Info, "A time of upheaval: " + string.Join(", ", change.Select(c => c.Name)) + " adopted.");
        Invalidate();
        return true;
    }

    public bool CanConvert(Player p, string? religion) => Has(p, Mechanic.Religion) && p.Anarchy == 0 && p.StateReligion != religion
        && (religion == null || CitiesOf(p).Any(c => c.Religions.Contains(religion)));
    public bool Convert(Player p, string? religion)
    {
        if (!CanConvert(p, religion)) return false;
        p.StateReligion = religion; p.Anarchy = 1;
        Invalidate();
        return true;
    }

    public int Score(Player p)
    {
        var cities = CitiesOf(p).ToList();
        return cities.Sum(c => c.Pop) * 4 + Map.Tiles.Count(t => t.Owner == p.Id) + p.Techs.Count * 6
            + cities.Sum(c => c.Buildings.Count(b => R.Buildings[b].Kind == BuildingKind.World)) * 25 + (p.Techs.Contains("classical_dawn") ? 250 : 0);
    }
}

namespace Civ2.Core;

public enum MoveResult { Moved, Fought, Blocked, NoMoves }

public partial class Game
{
    public double MaxMoves(Unit u) => D(u).Moves + u.Promotions.Sum(p => R.Promotions[p].Moves);

    // ───────────── where may a unit go ─────────────
    /// <summary>Terrain and border rules only; units standing in the way are handled by <see cref="TryMove"/>.</summary>
    public string? WhyNotEnter(Unit u, Tile t)
    {
        if (!t.Passable) return "Mountains are impassable";
        var d = D(u);
        if (d.Domain == Domain.Sea)
        {
            if (!t.IsWater && !(t.CityId >= 0 && t.Owner == u.Owner)) return "Ships cannot sail on land";
            if (t.Terrain == Terrain.Ocean && !IsWild(u.Owner) && !Knows(P(u.Owner), OceanTech)) return "Needs " + R.Techs[OceanTech].Name + " to cross the ocean";
        }
        else if (t.IsWater && !UnitsAt(t.X, t.Y).Any(s => HasRoom(s, u))) return "Needs a ship";
        if (!IsWild(u.Owner) && t.Owner >= 0 && t.Owner != u.Owner && BordersClosed(u.Owner, t.Owner)) return $"The borders of {NameOf(t.Owner)} are closed";
        return null;
    }

    bool HasRoom(Unit ship, Unit u) => ship.Owner == u.Owner && D(ship).Cargo > 0 && S.Units.Count(c => c.Cargo == ship.Id) < D(ship).Cargo;

    /// <summary>Borders only mean something once their owner has a culture to defend.</summary>
    public bool BordersClosed(int who, int owner) =>
        who != owner && Has(P(owner), Mechanic.Culture) && !AtWar(who, owner) && !P(who).OpenBorders.Contains(owner);

    public double MoveCost(Unit u, Tile from, Tile to)
    {
        if (D(u).Domain == Domain.Sea || to.IsWater || from.IsWater) return 1;
        if (from.Route != Route.None && to.Route != Route.None) return from.Route == Route.Road && to.Route == Route.Road ? 1.0 / 3 : 0.5;
        bool hard = to.Elevation == Elevation.Hills || to.IsWooded || to.Terrain == Terrain.Marsh;
        if (!hard) return 1;
        return u.Promotions.Any(p => MapTokens.AnyLoose(to, R.Promotions[p].FastTerrain)) ? 1 : 2;
    }

    IEnumerable<Unit> EnemiesAt(Tile t, int owner) => UnitsAt(t.X, t.Y).Where(o => o.Cargo < 0 && AtWar(o.Owner, owner));
    public bool HasEnemy(Tile t, int owner) => EnemiesAt(t, owner).Any() || t.CityId >= 0 && AtWar(t.Owner, owner);

    // ───────────── path finding ─────────────
    /// <summary>Dijkstra over the map. Unexplored tiles are assumed passable so a path never leaks hidden terrain.</summary>
    public List<Tile>? FindPath(Unit u, int tx, int ty, int maxCost = 200)
    {
        var goal = Map[tx, ty];
        var result = Search(u, t => t == goal, maxCost, goal);
        return result;
    }

    /// <summary>Path to the nearest tile that satisfies the predicate.</summary>
    public List<Tile>? FindNearest(Unit u, Func<Tile, bool> wanted, int maxCost) => Search(u, wanted, maxCost, null);

    List<Tile>? Search(Unit u, Func<Tile, bool> wanted, int maxCost, Tile? goal)
    {
        var p = IsWild(u.Owner) ? null : P(u.Owner);
        var dist = new Dictionary<Tile, double> { [TileOf(u)] = 0 };
        var prev = new Dictionary<Tile, Tile>();
        var q = new PriorityQueue<Tile, double>();
        double H(Tile t) => goal == null ? 0 : Map.Dist(t.X, t.Y, goal.X, goal.Y) / 3.0;
        q.Enqueue(TileOf(u), 0);
        var closed = new HashSet<Tile>();
        while (q.TryDequeue(out var t, out _))
        {
            if (!closed.Add(t)) continue;
            double c = dist[t];
            if (c > maxCost) return null;
            if (t != TileOf(u) && wanted(t))
            {
                var path = new List<Tile>();
                for (var x = t; x != TileOf(u); x = prev[x]) path.Add(x);
                path.Reverse();
                return path;
            }
            foreach (var n in Map.Neighbors(t))
            {
                if (closed.Contains(n)) continue;
                double step = 1;
                if (p == null || Explored(p, n.X, n.Y))
                {
                    if (WhyNotEnter(u, n) != null) continue;
                    if (n != goal && HasEnemy(n, u.Owner) && !wanted(n)) continue;
                    step = MoveCost(u, t, n);
                }
                double nc = c + step + 0.001;
                if (nc >= dist.GetValueOrDefault(n, double.MaxValue)) continue;
                dist[n] = nc; prev[n] = t; q.Enqueue(n, nc + H(n));
            }
        }
        return null;
    }

    public int TurnsFor(Unit u, List<Tile> path)
    {
        double moves = u.Moves; int turns = 0; var at = TileOf(u);
        foreach (var t in path)
        {
            if (moves <= 0) { turns++; moves = MaxMoves(u); }
            moves -= Explored(P(u.Owner), t.X, t.Y) ? MoveCost(u, at, t) : 1;
            at = t;
        }
        return turns + 1;
    }

    // ───────────── moving ─────────────
    /// <summary>Moves one tile, attacking if enemies stand there.</summary>
    public MoveResult TryMove(Unit u, Tile to, bool attack = true)
    {
        if (u.Moves <= 0) return MoveResult.NoMoves;
        if (Map.Dist(u.X, u.Y, to.X, to.Y) != 1 || WhyNotEnter(u, to) != null) return MoveResult.Blocked;
        var d = D(u);
        if (EnemiesAt(to, u.Owner).Any())
        {
            if (!attack || d.Strength <= 0 || TileOf(u).IsWater && d.Domain == Domain.Land) return MoveResult.Blocked;
            var defender = BestDefender(to, u);
            if (defender != null)
            {
                if (d.Domain == Domain.Sea != to.IsWater) return MoveResult.Blocked;
                Attack(u, defender, to);
                return MoveResult.Fought;
            }
        }
        if (to.CityId >= 0 && AtWar(to.Owner, u.Owner) && (d.Strength <= 0 || d.Class is UnitClass.Animal or UnitClass.Naval)) return MoveResult.Blocked;
        Step(u, to);
        return MoveResult.Moved;
    }

    void Step(Unit u, Tile to)
    {
        var from = TileOf(u); var d = D(u);
        u.Moves = Math.Max(0, u.Moves - MoveCost(u, from, to));
        u.Acted = true; u.FortifyTurns = 0;
        if (u.Cargo >= 0) u.Cargo = -1;
        foreach (var o in EnemiesAt(to, u.Owner).ToList()) CaptureCivilian(u, o);
        SetPos(u, to.X, to.Y);
        if (d.Domain == Domain.Land && to.IsWater)
        {
            u.Cargo = UnitsAt(to.X, to.Y).First(s => HasRoom(s, u)).Id;
            u.Moves = 0; u.Order = Order.Sleep;
        }
        if (d.Cargo > 0) foreach (var c in S.Units.Where(c => c.Cargo == u.Id).ToList()) SetPos(c, to.X, to.Y);
        if (to.CityId >= 0 && AtWar(to.Owner, u.Owner)) CaptureCity(u, CityAt(to)!);
        if (d.Strength > 0 && d.Class != UnitClass.Animal && to.Improvement != null && to.Owner >= 0 && IsWild(u.Owner) && AtWar(to.Owner, u.Owner)) Pillage(u);
    }

    void CaptureCivilian(Unit by, Unit victim)
    {
        var def = D(victim);
        bool keep = !IsWild(by.Owner) && D(by).Class != UnitClass.Animal && def.Can(Ability.Work);
        Log(P(victim.Owner), LogKind.Bad, $"Our {def.Name} {(keep ? "were captured" : "were lost")}!", victim.X, victim.Y);
        if (keep)
        {
            victim.Owner = by.Owner; victim.Moves = 0; victim.Order = Order.None;
            Log(P(by.Owner), LogKind.Good, $"We captured {def.Name}.", victim.X, victim.Y);
        }
        else Remove(victim);
    }

    /// <summary>Continues a standing order. Returns true if the unit still wants to keep it.</summary>
    public void ContinueOrder(Unit u)
    {
        switch (u.Order)
        {
            case Order.Goto: ContinueGoto(u); break;
            case Order.Explore: AutoExplore(u); break;
            case Order.AutoWork: AutoWork(u); break;
            case Order.Heal: if (u.Hp >= 100) u.Order = Order.None; break;
            case Order.Fortify: case Order.Sleep:
                if (u.Order == Order.Sleep && u.Cargo < 0 && Map.Around(u.X, u.Y, 2).Any(t => EnemiesAt(t, u.Owner).Any(e => D(e).Aggression > 0.3 || D(e).Class != UnitClass.Animal)))
                    u.Order = Order.None;                                             // sentries wake up when danger is near
                break;
        }
    }

    public void OrderGoto(Unit u, int x, int y)
    {
        u.Order = Order.Goto; u.GotoX = x; u.GotoY = y; u.Skipped = false;
        ContinueGoto(u);
    }

    void ContinueGoto(Unit u)
    {
        while (u.Moves > 0 && u.Order == Order.Goto)
        {
            if (u.X == u.GotoX && u.Y == u.GotoY) { u.Order = Order.None; return; }
            var path = FindPath(u, u.GotoX, u.GotoY);
            if (path == null) { u.Order = Order.None; return; }
            bool last = path.Count == 1;
            if (TryMove(u, path[0], attack: last) != MoveResult.Moved || FindUnit(u.Id) == null) { if (u.Moves > 0 || last) u.Order = Order.None; return; }
        }
        if (u.Order == Order.Goto && u.X == u.GotoX && u.Y == u.GotoY) u.Order = Order.None;
    }

    public void AutoExplore(Unit u)
    {
        var p = P(u.Owner);
        for (int guard = 0; u.Moves > 0 && guard < 8; guard++)
        {
            if (u.Hp < 55) return;                                                     // rest before going on
            var path = FindNearest(u, t => !Explored(p, t.X, t.Y) || Map.Neighbors(t).Any(n => !Explored(p, n.X, n.Y)) && !HasEnemy(t, u.Owner), 30);
            if (path == null) { u.Order = Order.None; return; }
            if (TryMove(u, path[0], attack: false) != MoveResult.Moved) { u.Moves = 0; return; }
        }
    }

    // ───────────── settling ─────────────
    public string? WhyNotFound(Unit u)
    {
        var t = TileOf(u); var p = P(u.Owner);
        if (!D(u).Can(Ability.Found)) return "Cannot found settlements";
        if (t.IsWater || !t.Passable) return "Not here";
        if (t.Owner >= 0 && t.Owner != u.Owner) return "This land belongs to others";
        if (S.Cities.Any(c => Map.Dist(c.X, c.Y, t.X, t.Y) < MinCityDistance)) return "Too close to another settlement";
        if (CitiesOf(p).Count() >= CityLimit(p)) return $"Settlement limit reached ({CityLimit(p)})";
        return null;
    }

    public City? FoundCity(Unit u)
    {
        if (WhyNotFound(u) != null || u.Moves <= 0) return null;
        var p = P(u.Owner); var t = TileOf(u);
        var names = Civ(p).Cities;
        int n = p.CitiesFounded++;
        var c = new City
        {
            Id = S.NextId++, Owner = p.Id, X = u.X, Y = u.Y, Founded = S.Turn,
            Name = names[n % names.Length] + (n >= names.Length ? " " + (n / names.Length + 1) : "")
        };
        S.Cities.Add(c); _cities[c.Id] = c;
        t.CityId = c.Id; t.Owner = p.Id; t.Improvement = null; t.Project = null;
        if (t.IsWooded) t.Feature = Feature.None;
        if (t.Route == Route.None) t.Route = Route.Trail;
        if (Capital(p) == null) { p.CapitalId = c.Id; c.Buildings.Add("palace"); }
        Remove(u);
        UpdateBorders();
        RevealAround(p, c.X, c.Y, 2);
        Log(p, LogKind.City, $"{c.Name} has been founded.", c.X, c.Y);
        return c;
    }

    // ───────────── working the land ─────────────
    /// <summary>Everything a worker could do on this tile right now.</summary>
    public IEnumerable<string> WorkOptions(Player p, Tile t, bool sea)
    {
        if (t.Owner >= 0 && t.Owner != p.Id || !t.Passable || t.CityId >= 0) yield break;
        foreach (var i in R.Improvements.Values)
        {
            if (i.Turns <= 0 || i.Sea != sea || t.IsWater != sea || !Knows(p, i.Tech) || t.Improvement == i.Id || t.Owner != p.Id) continue;
            if (t.Improvement != null && Upgraded(i, t.Improvement)) continue;
            bool wooded = t.IsWooded && i.Clears;
            if (wooded && !Knows(p, ClearTech)) continue;
            bool fits = ResourceVisible(p, t) && R.Resources[t.Resource!].By.Contains(i.Id);
            if (!fits)
            {
                var f = t.Feature;
                if (wooded) t.Feature = Feature.None;                                  // judge the ground beneath the trees
                fits = MapTokens.AnyStrict(t, i.On);
                t.Feature = f;
            }
            if (fits) yield return i.Id;
        }
        if (sea || t.IsWater) yield break;
        if (t.Route == Route.None && Knows(p, TrailTech)) yield return "@trail";
        if (t.Route != Route.Road && Knows(p, RoadTech)) yield return "@road";
        if (t.IsWooded && Knows(p, ClearTech)) yield return "@clear";
    }

    bool Upgraded(ImprovementDef from, string to)
    {
        for (var i = from; i?.GrowsTo != null; i = R.Improvements[i.GrowsTo]) if (i.GrowsTo == to) return true;
        return false;
    }

    public string ProjectName(string project) => project switch { "@trail" => "Trail", "@road" => "Road", "@clear" => "Clear woods", _ => R.Improvements[project].Name };
    public double ProjectTurns(Tile t, string project) => (project switch { "@trail" => 2, "@road" => 3, "@clear" => 4, _ => R.Improvements[project].Turns }
        + (project[0] != '@' && t.IsWooded && R.Improvements[project].Clears ? 3 : 0)) * Math.Sqrt(Pace);
    public double WorkRate(Unit u) => D(u).WorkRate * (1 + Of(P(u.Owner)).Fx.Get(Fx.WorkerPct) / 100);

    public bool StartWork(Unit u, string project)
    {
        var t = TileOf(u); bool sea = D(u).Can(Ability.SeaWork);
        if (!sea && !D(u).Can(Ability.Work) || u.Moves <= 0 || !WorkOptions(P(u.Owner), t, sea).Contains(project)) return false;
        if (t.Project != project) { t.Project = project; t.ProjectDone = 0; }
        if (sea) { t.Project = null; t.Improvement = project; t.ImprovementAge = 0; Remove(u); Invalidate(); return true; }   // rafts stay on the fishing grounds
        if (u.Order != Order.AutoWork) u.Order = Order.Work;
        return true;
    }

    void AdvanceWork(Player p)
    {
        foreach (var u in UnitsOf(p).Where(u => D(u).Can(Ability.Work) && u.Order is Order.Work or Order.AutoWork).ToList())
        {
            var t = TileOf(u);
            if (t.Project == null) { if (u.Order == Order.Work) u.Order = Order.None; continue; }
            if (u.Moves <= 0 && u.Acted) continue;                                     // arrived this turn with no time left
            t.ProjectDone += WorkRate(u);
            if (t.ProjectDone < ProjectTurns(t, t.Project) - 0.001) continue;
            FinishProject(p, t, t.Project);
            if (u.Order == Order.Work) u.Order = Order.None;
        }
    }

    void FinishProject(Player p, Tile t, string project)
    {
        t.Project = null; t.ProjectDone = 0;
        bool clear = project == "@clear" || project[0] != '@' && R.Improvements[project].Clears;
        if (clear && t.IsWooded)
        {
            if (t.Feature == Feature.Forest && CitiesOf(p).Where(c => Map.Dist(c.X, c.Y, t.X, t.Y) <= 3).MinBy(c => Map.Dist(c.X, c.Y, t.X, t.Y)) is { } near)
                near.Production += 15 * Pace;
            t.Feature = Feature.None;
            if (project == "@clear" && t.Improvement is "gathering_camp" or "lumber_camp") t.Improvement = null;
        }
        if (project == "@trail") t.Route = Route.Trail;
        else if (project == "@road") t.Route = Route.Road;
        else if (project[0] != '@') { t.Improvement = project; t.ImprovementAge = 0; }
        Invalidate();
    }

    public bool Pillage(Unit u)
    {
        var t = TileOf(u);
        if (t.Improvement == null || t.Owner < 0 || t.Owner == u.Owner || !AtWar(t.Owner, u.Owner) || D(u).Strength <= 0) return false;
        Log(P(t.Owner), LogKind.Bad, $"Our {R.Improvements[t.Improvement].Name} was pillaged!", t.X, t.Y);
        t.Improvement = null; t.ImprovementAge = 0; u.Moves = 0;
        if (!IsWild(u.Owner) && Has(P(u.Owner), Mechanic.Treasury)) P(u.Owner).Gold += 8;
        Invalidate();
        return true;
    }

    // ───────────── special actions ─────────────
    public string? WhyNotSpread(Unit u)
    {
        if (!D(u).Can(Ability.Spread) || u.Carries == null) return "Cannot spread a faith";
        if (CityAt(TileOf(u)) is not { } c) return "Must be in a city";
        return c.Religions.Contains(u.Carries) ? "The faith is already known here" : null;
    }
    public bool Spread(Unit u)
    {
        if (WhyNotSpread(u) != null || u.Moves <= 0) return false;
        var c = CityAt(TileOf(u))!;
        c.Religions.Add(u.Carries!);
        Log(P(u.Owner), LogKind.Good, $"{R.Religions[u.Carries!].Name} has spread to {c.Name}.", c.X, c.Y);
        if (c.Owner != u.Owner) Log(P(c.Owner), LogKind.World, $"{R.Religions[u.Carries!].Name} has spread to {c.Name}.", c.X, c.Y);
        Remove(u); Invalidate();
        return true;
    }

    public City? OwnCityUnder(Unit u) => CityAt(TileOf(u)) is { } c && c.Owner == u.Owner ? c : null;

    public bool DeliverCaravan(Unit u)
    {
        if (!D(u).Can(Ability.Caravan) || u.Moves <= 0 || OwnCityUnder(u) is not { } c) return false;
        c.Production += 90 * Pace;
        Remove(u); Invalidate();
        return true;
    }

    public string? WhyNotHerd(Unit u)
    {
        if (u.Carries == null || !D(u).Can(Ability.Herd)) return "No animals to release";
        var t = TileOf(u);
        if (t.Owner != u.Owner) return "Must be within our borders";
        if (t.CityId >= 0) return "Release them outside the settlement";
        if (t.Resource != null) return ResourceVisible(P(u.Owner), t) ? "Another resource is here" : "This ground feels unsuitable";
        return MapTokens.AnyStrict(t, R.Resources[u.Carries].On) ? null : $"{R.Resources[u.Carries].Name} cannot thrive here";
    }
    /// <summary>Releases captured animals: the tile gains the animal resource permanently.</summary>
    public bool ReleaseHerd(Unit u)
    {
        if (WhyNotHerd(u) != null || u.Moves <= 0) return false;
        TileOf(u).Resource = u.Carries;
        Log(P(u.Owner), LogKind.Good, $"A herd of {R.Resources[u.Carries!].Name} now lives in our land.", u.X, u.Y);
        Remove(u); Invalidate();
        return true;
    }
    public bool Slaughter(Unit u)
    {
        if (!D(u).Can(Ability.Herd) || u.Moves <= 0 || OwnCityUnder(u) is not { } c) return false;
        c.Food += 20 * Pace; c.Production += 5 * Pace;
        Remove(u);
        return true;
    }

    public double GreatEffect(Unit u) => Math.Round((D(u).Great switch { "sage" => 150 + 4.0 * R.Techs.Values.Where(t => P(u.Owner).Techs.Contains(t.Id)).Max(t => R.BaseTechCost(t)) * 0.5, "artisan" => 250, "merchant" => 250, "bard" => 250, _ => 120 }) * Pace);
    public string GreatActionName(Unit u) => D(u).Great switch
    {
        "sage" => $"Great insight (+{GreatEffect(u):0} research)", "artisan" => $"Masterwork (+{GreatEffect(u):0} production)",
        "merchant" => $"Trade mission (+{GreatEffect(u):0} gold)", "bard" => $"Great epic (+{GreatEffect(u):0} culture)",
        _ => $"Revelation (+{GreatEffect(u):0} culture, spread faith everywhere)"
    };
    public bool UseGreat(Unit u, bool settle)
    {
        if (!D(u).Can(Ability.Great) || u.Moves <= 0 || OwnCityUnder(u) is not { } c) return false;
        var p = P(u.Owner); string type = D(u).Great!;
        if (settle)
        {
            var spec = R.Specialists.Values.First(s => s.Great == type).Id;
            c.Settled[spec] = c.Settled.GetValueOrDefault(spec) + 1;
        }
        else switch (type)
        {
            case "sage":
                if (p.Researching == null) return false;
                p.Progress[p.Researching] = p.Progress.GetValueOrDefault(p.Researching) + GreatEffect(u);
                break;
            case "artisan": c.Production += GreatEffect(u); break;
            case "merchant": p.Gold += GreatEffect(u); break;
            case "bard": c.Culture += GreatEffect(u); break;
            default:
                c.Culture += GreatEffect(u);
                if ((p.StateReligion ?? c.Religions.FirstOrDefault()) is { } faith) foreach (var o in CitiesOf(p)) o.Religions.Add(faith);
                break;
        }
        Remove(u); Invalidate();
        return true;
    }

    // ───────────── upgrades and promotions ─────────────
    public string? UpgradeTarget(Unit u)
    {
        if (OwnCityUnder(u) is not { } c) return null;
        string? best = null;
        for (var n = D(u).Upgrade; n != null; n = R.Units[n].Upgrade)
            // Founding units ignore the population and settlement limits here: no new unit is created.
            if (Knows(P(u.Owner), R.Units[n].Tech) && (R.Units[n].Can(Ability.Found) || CanBuild(c, "u:" + n))) best = n;
        return best;
    }
    /// <summary>Paid in gold once there is a treasury, before that with the city's production.</summary>
    public double UpgradeCost(Unit u, string to) => Math.Ceiling((8 + Math.Max(0, R.Units[to].Cost - D(u).Cost) * 1.5) * Pace);
    public bool CanAffordUpgrade(Unit u, string to) => Has(P(u.Owner), Mechanic.Treasury) ? P(u.Owner).Gold >= UpgradeCost(u, to) : OwnCityUnder(u)!.Production >= UpgradeCost(u, to);
    public bool Upgrade(Unit u)
    {
        if (u.Moves <= 0 || UpgradeTarget(u) is not { } to || !CanAffordUpgrade(u, to)) return false;
        if (Has(P(u.Owner), Mechanic.Treasury)) P(u.Owner).Gold -= UpgradeCost(u, to); else OwnCityUnder(u)!.Production -= UpgradeCost(u, to);
        u.DefId = to; u.Moves = 0; u.Xp = Math.Min(u.Xp, 10);
        return true;
    }

    public static int XpForLevel(int level) => level * level + 1;
    public bool CanPromote(Unit u) => D(u).Strength > 0 && u.Xp >= XpForLevel(u.Level);
    public IEnumerable<PromotionDef> PromotionsFor(Unit u) => R.Promotions.Values.Where(p =>
        !u.Promotions.Contains(p.Id) && p.Requires.All(u.Promotions.Contains) && (p.Classes.Length == 0 || p.Classes.Contains(D(u).Class)));
    public bool Promote(Unit u, string promotion)
    {
        if (!CanPromote(u) || PromotionsFor(u).All(p => p.Id != promotion)) return false;
        u.Promotions.Add(promotion); u.Level++; u.Hp = Math.Min(100, u.Hp + 20);
        return true;
    }
}

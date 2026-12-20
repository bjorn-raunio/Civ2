namespace Civ2.Core;

/// <summary>
/// A rule-based opponent. Also used for the human player's automated workers, explorers and cities,
/// so it must never rely on anything a player could not do through <see cref="Game"/>.
/// </summary>
public class AiPlayer(Game g, Player p)
{
    readonly Rules R = g.R;
    Map Map => g.Map;
    bool AnyWar => p.AtWar.Any(o => g.P(o).Alive);

    public void TakeTurn()
    {
        ChooseResearch();
        ChooseCivics();
        Diplomacy();
        ManageMoney();
        foreach (var c in g.CitiesOf(p).ToList()) ManageCity(c);
        foreach (var u in g.UnitsOf(p).ToList())
        {
            if (g.FindUnit(u.Id) == null) continue;
            while (g.CanPromote(u) && PickPromotion(u) is { } promo) g.Promote(u, promo);
            if (u.Cargo < 0 && g.UpgradeTarget(u) is { } up && g.CanAffordUpgrade(u, up) && (!g.Has(p, Mechanic.Treasury) || p.Gold > g.UpgradeCost(u, up) + 30)) g.Upgrade(u);
        }
        AssignGarrisons();
        foreach (var u in g.UnitsOf(p).ToList()) if (g.FindUnit(u.Id) != null) Act(u);
    }

    // ───────────── research ─────────────
    void ChooseResearch()
    {
        if (p.Researching != null) return;
        var best = g.Researchable(p).MaxBy(t => TechValue(t) / Math.Pow(g.TechCost(p, t.Id), 0.8) * (0.85 + 0.3 * g.Rand()));
        if (best != null) g.SetResearch(p, best.Id);
    }

    double TechValue(TechDef t)
    {
        var e = g.Of(p);
        double v = 4 + t.Mechanics.Length * 12 + EffectValue(t.Effects) * 2;
        foreach (var m in t.Mechanics) v += m switch { Mechanic.PermanentSettlement => 30, Mechanic.Culture => 15, Mechanic.Treasury => 10, _ => 0 };
        foreach (var b in R.Buildings.Values.Where(b => b.Tech == t.Id))
        {
            bool usable = b.All.All(e.HasResource) && (b.Any.Length == 0 || b.Any.Any(e.HasResource));
            v += (usable ? 4 : 1) + (b.Provides.Length > 0 && usable ? 3 : 0);
        }
        foreach (var u in R.Units.Values.Where(u => u.Tech == t.Id)) v += (u.IsMilitary ? 4 : 5) * (AnyWar ? 2 : 1);
        foreach (var i in R.Improvements.Values.Where(i => i.Tech == t.Id))
            v += 4 + 2 * Math.Min(6, Map.Tiles.Count(x => x.Owner == p.Id && x.Resource != null && x.Improvement == null && R.Resources[x.Resource].By.Contains(i.Id)));
        v += R.Resources.Values.Count(r => r.Reveal == t.Id) * 2;
        v += R.Religions.Values.Any(r => r.Tech == t.Id && !g.S.ReligionsFounded.ContainsKey(r.Id)) ? 8 : 0;
        // Look one step ahead so that important doors are opened sooner.
        v += R.Techs.Values.Where(c => c.Parents.Contains(t.Id)).Sum(c => 1.5 + c.Mechanics.Length * 3);
        if (t.Id == "classical_dawn") v += 200;
        return v;
    }

    double EffectValue(Effects fx)
    {
        bool mood = g.Has(p, Mechanic.Happiness), money = g.Has(p, Mechanic.Treasury), culture = g.Has(p, Mechanic.Culture);
        double v = 0;
        foreach (var (k, n) in fx) v += n * k switch
        {
            Fx.Food => 4, Fx.Production => 4, Fx.Commerce => 2.5, Fx.Science => 3, Fx.Gold => money ? 2.5 : 0,
            Fx.Culture => culture ? 1.6 : 0.3, Fx.Health => 2.5, Fx.Happiness => mood ? 5 : 1,
            Fx.FoodPct => 0.6, Fx.ProductionPct => 0.5, Fx.CommercePct => 0.4, Fx.SciencePct => 0.5, Fx.GoldPct => money ? 0.2 : 0, Fx.CulturePct => 0.1,
            Fx.Defense => AnyWar ? 0.15 : 0.06, Fx.MaxPop => g.Has(p, Mechanic.PermanentSettlement) ? 0 : 8, Fx.FoodKept => 0.25, Fx.HealRate => 0.1,
            Fx.MilitaryPct => 0.12, Fx.WonderPct => 0.1, Fx.WorkerPct => 0.05, Fx.GreatPeoplePct => 0.06,
            Fx.UnitXp => 1.2, Fx.HunterXp => 0.6, Fx.MountedXp => 0.5, Fx.NavalXp => 0.2,
            Fx.SeaFood => 3, Fx.SeaCommerce => 3, Fx.ForestProduction => 5, Fx.CityLimit => 14, Fx.FreeUnits => 0.8, Fx.UpkeepPct => money ? -0.15 : 0, Fx.HuntPct => 0.05,
            _ => 0
        };
        return v;
    }

    // ───────────── government ─────────────
    void ChooseCivics()
    {
        if (p.Anarchy > 0 || !g.Has(p, Mechanic.Government) || (g.S.Turn + p.Id) % 5 != 0) return;
        double Value(CivicDef c) => EffectValue(c.Effects) - c.Upkeep * (g.Has(p, Mechanic.Treasury) ? 1.5 : 0) + (c.StateReligion && p.StateReligion != null ? 14 : 0) + (c.AllowPopRush ? 2 : 0);
        var change = new List<string>();
        foreach (var cat in R.CivicCategories)
        {
            var now = R.Civics[p.Civics[cat]];
            var best = R.Civics.Values.Where(c => c.Category == cat && g.Knows(p, c.Tech)).MaxBy(Value)!;
            if (best != now && Value(best) > Value(now) + 3) change.Add(best.Id);
        }
        if (change.Count > 0) { g.Adopt(p, change); return; }
        var faith = R.Religions.Keys.Select(r => (r, n: g.CitiesOf(p).Count(c => c.Religions.Contains(r)))).MaxBy(x => x.n);
        int current = p.StateReligion == null ? 0 : g.CitiesOf(p).Count(c => c.Religions.Contains(p.StateReligion));
        if (faith.n > current + 1 || current == 0 && faith.n > 0) g.Convert(p, faith.r);
    }

    void ManageMoney()
    {
        if (!g.Has(p, Mechanic.Treasury)) return;
        int best = 100;
        double reserve = 25 + g.S.Turn * 0.15;
        for (int rate = 100; rate >= g.MinScienceRate(p); rate -= 10)
        {
            best = rate;
            g.SetScienceRate(p, rate);
            if (g.GoldPerTurn(p) >= (p.Gold > reserve * 3 ? -p.Gold / 12 : p.Gold > reserve ? -0.5 : 2)) break;
        }
        g.SetScienceRate(p, best);
    }

    void Diplomacy()
    {
        bool turnToTalk = (g.S.Turn + p.Id * 3) % 7 == 0;
        foreach (var o in g.Civs.Where(o => o.Alive && o != p && p.Met.Contains(o.Id)).ToList())
        {
            if (g.AtWar(p.Id, o.Id))
            {
                if (!turnToTalk || !g.AcceptsPeace(p, o)) continue;
                if (o.Human) Propose(new Offer { Kind = OfferKind.Peace, From = p.Id });
                else if (g.AcceptsPeace(o, p)) g.MakePeace(p, o);
                continue;
            }
            if (turnToTalk && g.CanTalk(p, o))
            {
                if (!p.OpenBorders.Contains(o.Id) && g.AcceptsBorders(p, o) && g.Has(o, Mechanic.OpenBorders))
                {
                    if (o.Human) Propose(new Offer { Kind = OfferKind.OpenBorders, From = p.Id });
                    else if (g.AcceptsBorders(o, p)) g.SignBorders(p, o);
                }
                SeekTrade(o);
            }
            ConsiderWar(o);
        }
    }

    void Propose(Offer offer)
    {
        if (!g.S.Offers.Any(x => x.From == offer.From && x.Kind == offer.Kind)) g.S.Offers.Add(offer);
    }

    void SeekTrade(Player o)
    {
        if (g.S.Deals.Count(d => d.A == p.Id && d.B == o.Id || d.A == o.Id && d.B == p.Id) >= 3) return;
        var spare = g.Tradeable(p, o).Where(r => g.Of(p).Resources[r] > 1 && !g.Of(o).HasResource(r)).OrderByDescending(r => g.ResourceWorth(o, r)).ToList();
        var wanted = g.Tradeable(o, p).Where(r => g.Of(o).Resources[r] > 1 && !g.Of(p).HasResource(r)).OrderByDescending(r => g.ResourceWorth(p, r)).ToList();
        if (spare.Count == 0 || wanted.Count == 0) return;
        if (o.Human)
            // From the human's point of view the AI is side B, exactly as if the human had asked.
            Propose(new Offer { Kind = OfferKind.Trade, From = p.Id, Deal = new Deal { A = o.Id, B = p.Id, FromA = wanted[0], FromB = spare[0] } });
        else
        {
            var d = new Deal { A = p.Id, B = o.Id, FromA = spare[0], FromB = wanted[0] };
            if (g.AcceptsDeal(d)) g.SignDeal(d);
        }
    }

    void ConsiderWar(Player o)
    {
        if (AnyWar || g.WhyNotWar(p, o) != null || g.S.Turn < 60) return;
        double mine = g.Power(p), theirs = g.Power(o);
        bool aggressive = g.Civ(p).Traits.Contains("aggressive");
        if (mine < theirs * (aggressive ? 1.15 : 1.4) || mine < 35 || g.AttitudeOf(p, o) > (aggressive ? 2 : 0.5)) return;
        var near = g.CitiesOf(p).Any(c => g.CitiesOf(o).Any(x => Map.Dist(c.X, c.Y, x.X, x.Y) <= 12));
        if (near && g.Rand() < (aggressive ? 0.06 : 0.03)) g.DeclareWar(p, o);
    }

    // ───────────── cities ─────────────
    void ManageCity(City c)
    {
        if (c.Queue.Count == 0 || Game.IsProcess(c.Queue[0]) || Threatened(c) && !Game.IsUnit(c.Queue[0]))
        {
            if (c.Queue.Count > 0) c.Queue.Clear();
            if (ChooseProduction(c) is { } item) c.Queue.Add(item);
        }
        ManageSpecialists(c);
        if (g.CanPopRush(c) && g.PopRushCost(c) == 1 && c.Pop >= 6 && c.RushAnger == 0) g.PopRush(c);
        if (g.CanGoldRush(c) && (Threatened(c) || p.Gold > 150 + 2 * g.GoldRushCost(c))) g.GoldRush(c);
    }

    public void ManageSpecialists(City c)
    {
        if (!g.Has(p, Mechanic.Specialists)) return;
        var s = g.Stats(c);
        int want = c.Pop < 6 ? 0 : (c.Pop - 3) / 3, have = c.Specialists.Values.Sum();
        if (s.Surplus < 0 && have > 0) { g.ChangeSpecialist(c, c.Specialists.Keys.First(), -1); return; }
        if (have >= want || s.Surplus < 3) return;
        foreach (var k in new[] { "sage", "priest", "artisan", "merchant", "bard" }) if (g.ChangeSpecialist(c, k, 1)) return;
    }

    bool Threatened(City c) => Map.Around(c.X, c.Y, 3).Any(t => g.UnitsAt(t.X, t.Y).Any(u => g.D(u).IsMilitary && g.AtWar(u.Owner, p.Id)));
    int Garrison(City c) => g.UnitsAt(c.X, c.Y).Count(u => u.Owner == p.Id && g.D(u).IsMilitary && g.D(u).Domain == Domain.Land && g.D(u).Class != UnitClass.Recon);

    public string? ChooseProduction(City c)
    {
        var options = g.Buildable(c).ToList();
        if (options.Count == 0) return null;
        var cities = g.CitiesOf(p).ToList();
        var units = g.UnitsOf(p).ToList();
        int Queued(Func<UnitDef, bool> f) => cities.Where(o => o != c).Count(o => o.Queue.FirstOrDefault() is { } q && Game.IsUnit(q) && f(R.Units[q[2..]]));
        string? BestUnit(Func<UnitDef, double> score) => options.Where(Game.IsUnit).Select(o => (o, v: score(R.Units[o[2..]]))).Where(x => x.v > 0).OrderByDescending(x => x.v).Select(x => x.o).FirstOrDefault();
        double Defence(UnitDef u) => u.IsMilitary && u.Domain == Domain.Land && u.Class != UnitClass.Recon ? u.Strength * (1 + u.CityDefense / 100.0) * (0.8 + 0.4 * g.Rand()) / Math.Pow(u.Cost, 0.35) : 0;
        double Offence(UnitDef u) => u.IsMilitary && u.Domain == Domain.Land && u.Class != UnitClass.Recon ? u.Strength * (1 + u.CityAttack / 150.0 + u.Withdraw / 200.0) * (0.8 + 0.4 * g.Rand()) / Math.Pow(u.Cost, 0.3) : 0;

        bool threat = Threatened(c);
        int garrison = Garrison(c);
        if ((garrison == 0 || threat && garrison < 3) && BestUnit(Defence) is { } guard) return guard;

        int scouts = units.Count(u => g.D(u).Class == UnitClass.Recon) + Queued(u => u.Class == UnitClass.Recon);
        if (scouts < (g.S.Turn < 150 ? 2 : 1) && g.S.Turn < 260 && BestUnit(u => u.Class == UnitClass.Recon ? u.Strength : 0) is { } scout) return scout;

        int workers = units.Count(u => g.D(u).Can(Ability.Work)) + Queued(u => u.Can(Ability.Work));
        if (workers < Math.Ceiling(cities.Count * 1.2) && Knowledgeable && BestUnit(u => u.Can(Ability.Work) ? u.WorkRate : 0) is { } worker) return worker;

        int settlers = units.Count(u => g.D(u).Can(Ability.Found)) + Queued(u => u.Can(Ability.Found));
        if (settlers == 0 && c.Pop >= 3 && garrison > 0 && !threat && BestUnit(u => u.Can(Ability.Found) ? u.Cost : 0) is { } band && BestSite(c.X, c.Y) != null) return band;

        if (BestUnit(u => u.Can(Ability.SeaWork) ? 1 : 0) is { } raft && units.All(u => !g.D(u).Can(Ability.SeaWork)) && SeaJobs(c).Any()) return raft;

        // Scale the army with the age, the neighbours and whether we are fighting.
        int army = units.Count(u => g.D(u).IsMilitary && g.D(u).Class != UnitClass.Recon);
        double wanted = cities.Count * (1.6 + 0.4 * (int)g.EraOf(p)) + (AnyWar ? 3 + cities.Count : 0);
        double rival = g.Civs.Where(o => o.Alive && p.Met.Contains(o.Id)).Select(g.Power).DefaultIfEmpty(0).Max();
        if (g.Power(p) < rival * 0.7) wanted += 2;
        if (army < wanted && g.Rand() < (AnyWar ? 0.75 : 0.45) && BestUnit(AnyWar ? Offence : Defence) is { } soldier) return soldier;

        if (g.Rand() < 0.15 && units.All(u => !g.D(u).Can(Ability.Spread)) && p.StateReligion != null && c.Religions.Contains(p.StateReligion)
            && cities.Any(o => !o.Religions.Contains(p.StateReligion)) && BestUnit(u => u.Can(Ability.Spread) ? u.Cost : 0) is { } priest) return priest;

        if (g.Rand() < 0.06 && g.S.Turn < 260 && units.All(u => g.D(u).Domain != Domain.Sea) && BestUnit(u => u.Domain == Domain.Sea && u.IsMilitary ? u.Moves : 0) is { } ship) return ship;
        if (g.Rand() < 0.2 && cities.Any(o => o != c && o.Queue.FirstOrDefault() is { } q && Game.IsBuilding(q) && R.Buildings[q[2..]].Kind == BuildingKind.World)
            && BestUnit(u => u.Can(Ability.Caravan) ? 1 : 0) is { } caravan) return caravan;

        var best = options.Where(Game.IsBuilding).Select(o => (o, v: BuildingValue(c, R.Buildings[o[2..]]) / Math.Pow(g.ItemCost(o) / g.ProductionFor(c, o) + 3, 0.7)))
            .OrderByDescending(x => x.v).FirstOrDefault();
        if (best.o != null && best.v > 0) return best.o;
        if (army < wanted * 1.5 && BestUnit(Defence) is { } extra) return extra;
        return options.FirstOrDefault(Game.IsProcess) ?? BestUnit(Defence);
    }

    bool Knowledgeable => R.Improvements.Values.Any(i => i.Turns > 0 && !i.Sea && g.Knows(p, i.Tech));

    double BuildingValue(City c, BuildingDef b)
    {
        double v = OwnValue(c, b);
        // Tearing down a rival must be clearly worth it, or cities would rebuild for ever.
        return g.Rival(c, b) is { } rival && b.Id != rival.ReplacedBy ? v - 1.6 * OwnValue(c, rival) - 4 : v;
    }

    double OwnValue(City c, BuildingDef b)
    {
        var e = g.Of(p); var s = g.Stats(c);
        double v = EffectValue(b.Effects) + EffectValue(b.PerPop) * (c.Pop + 1) + EffectValue(b.Empire) * g.CitiesOf(p).Count();
        foreach (var bonus in b.Tiles)
            v += Math.Min(g.TilesFor(c, bonus), c.Pop + 1) * 0.8 * (bonus.Yield.Food * 4 + bonus.Yield.Production * 4 + bonus.Yield.Commerce * 2.5);
        foreach (var (r, fx) in b.With) if (e.HasResource(r)) v += EffectValue(fx);
        foreach (var r in b.Provides)
        {
            if (e.HasResource(r)) { if (!c.Buildings.Contains(b.Id)) v += 0.5; continue; }
            v += 5 + EffectValue(R.Resources[r].Effects) * g.CitiesOf(p).Count();
            v += R.Units.Values.Any(u => g.Knows(p, u.Tech) && (u.All.Contains(r) || u.Any.Contains(r))) ? 8 : 0;
            v += 2 * R.Buildings.Values.Count(o => g.Knows(p, o.Tech) && (o.All.Contains(r) || o.Any.Contains(r)));
        }
        v += b.Slots.Values.Sum() * 2.5;
        if (b.Effects.Get(Fx.Happiness) + b.PerPop.Get(Fx.Happiness) > 0 && g.Has(p, Mechanic.Happiness) && s.Happy <= s.Unhappy + 1) v += 12;
        if (b.Effects.Get(Fx.Health) + b.PerPop.Get(Fx.Health) > 0 && s.Health <= s.Unhealth + 1) v += 6;
        if (b.Kind == BuildingKind.World) v += 8 + (s.Production >= g.CitiesOf(p).Max(x => g.Stats(x).Production) ? 6 : -10);
        return v;
    }

    // ───────────── units ─────────────
    string? PickPromotion(Unit u)
    {
        var d = g.D(u);
        double Score(PromotionDef x) => x.Strength * 1.5 + (d.Class == UnitClass.Recon ? x.Vs.GetValueOrDefault(UnitClass.Animal) + x.Terrain.Values.Sum() * 0.2 : 0)
            + (d.CityDefense > 0 ? x.CityDefense * 1.3 : x.CityAttack * 1.1) + x.Heal * 0.5 + x.Moves * 10 + x.Vs.GetValueOrDefault(UnitClass.Melee) * 0.6;
        return g.PromotionsFor(u).MaxBy(Score)?.Id;
    }

    readonly Dictionary<int, City> _guards = [];

    /// <summary>The nearest, best suited soldiers are told which city to hold; the rest are free to fight.</summary>
    void AssignGarrisons()
    {
        var free = g.UnitsOf(p).Where(u => g.D(u).IsMilitary && g.D(u).Domain == Domain.Land && g.D(u).Class != UnitClass.Recon && u.Cargo < 0).ToList();
        for (int round = 0; round < 3; round++)
            foreach (var c in g.CitiesOf(p).OrderByDescending(Threatened))
            {
                if (round == 2 && !Threatened(c) || free.Count == 0 || round == 1 && AnyWar && !Threatened(c)) continue;
                var best = free.MinBy(u => Map.Dist(u.X, u.Y, c.X, c.Y) * 2 - g.D(u).CityDefense / 25.0)!;
                _guards[best.Id] = c; free.Remove(best);
            }
    }

    void Act(Unit u)
    {
        var d = g.D(u);
        if (d.Can(Ability.Found)) Settle(u);
        else if (d.Can(Ability.Work)) g.AutoWork(u);
        else if (d.Can(Ability.SeaWork)) SeaWork(u);
        else if (d.Can(Ability.Spread)) Missionary(u);
        else if (d.Can(Ability.Great)) { if (!GoToCity(u, g.Capital(p))) return; g.UseGreat(u, settle: d.Great is "sage" or "prophet" && g.Rand() < 0.5); if (g.FindUnit(u.Id) != null) g.UseGreat(u, true); }
        else if (d.Can(Ability.Herd)) Herd(u);
        else if (d.Can(Ability.Caravan)) { if (GoToCity(u, g.CitiesOf(p).MaxBy(c => c.Queue.Count > 0 && Game.IsBuilding(c.Queue[0]) ? g.ItemCost(c.Queue[0]) : 0))) g.DeliverCaravan(u); }
        else if (d.Domain == Domain.Sea) g.AutoExplore(u);
        else if (_guards.TryGetValue(u.Id, out var city)) Guard(u, city);
        else if (d.Class == UnitClass.Recon) Scout(u);
        else Fight(u);
    }

    /// <summary>Walks towards a city; true once the unit stands in it with moves left.</summary>
    bool GoToCity(Unit u, City? c)
    {
        if (c == null) return false;
        if (u.X != c.X || u.Y != c.Y) g.OrderGoto(u, c.X, c.Y);
        return u.X == c.X && u.Y == c.Y && u.Moves > 0;
    }

    /// <summary>Attacks an adjacent enemy if the odds are good enough.</summary>
    bool Strike(Unit u, double minOdds)
    {
        if (u.Moves <= 0 || g.D(u).Strength <= 0) return false;
        var best = Map.Neighbors(g.TileOf(u)).Where(t => g.HasEnemy(t, u.Owner) && g.WhyNotEnter(u, t) == null)
            .Select(t => (t, d: g.BestDefender(t, u))).Select(x => (x.t, w: x.d == null ? 1.0 : g.Preview(u, x.d, x.t).WinChance)).OrderByDescending(x => x.w).FirstOrDefault();
        return best.t != null && best.w >= minOdds && g.TryMove(u, best.t) != MoveResult.Blocked;
    }

    void Guard(Unit u, City c)
    {
        if (u.X != c.X || u.Y != c.Y)
        {
            Strike(u, 0.8);
            if (g.FindUnit(u.Id) != null) g.OrderGoto(u, c.X, c.Y);
            return;
        }
        if (Garrison(c) > 1 && Strike(u, 0.75)) return;
        u.Order = Order.Fortify;
    }

    void Scout(Unit u)
    {
        if (u.Hp < 55) { u.Order = Order.Heal; return; }
        u.Order = Order.None;
        if (Strike(u, 0.72) && (g.FindUnit(u.Id) == null || u.Moves <= 0)) return;
        // Once hunting is known, go after game that is close to home.
        if (g.Has(p, Mechanic.Hunting) && g.Capital(p) is { } cap
            && g.FindNearest(u, t => Map.Dist(t.X, t.Y, cap.X, cap.Y) <= 9 && g.UnitsAt(t.X, t.Y).Any(a => g.IsWild(a.Owner)) && g.BestDefender(t, u) is { } prey && g.Preview(u, prey, t).WinChance > 0.72, 8) is { } hunt)
        {
            if (g.TryMove(u, hunt[0]) == MoveResult.Moved && g.FindUnit(u.Id) != null) Strike(u, 0.72);
            return;
        }
        g.AutoExplore(u);
        if (u.Moves > 0 && u.Order == Order.None && g.Capital(p) is { } home && Map.Dist(u.X, u.Y, home.X, home.Y) > 3) g.OrderGoto(u, home.X, home.Y);
    }

    void Fight(Unit u)
    {
        if (u.Hp < 60 && g.TileOf(u).Owner == p.Id) { u.Order = Order.Heal; return; }
        u.Order = Order.None;
        if (Strike(u, 0.62) && (g.FindUnit(u.Id) == null || u.Moves <= 0)) return;
        // Clear raiders out of our land first.
        if (g.FindNearest(u, t => (t.Owner == p.Id || Map.Neighbors(t).Any(n => n.Owner == p.Id)) && g.HasEnemy(t, p.Id) && !g.IsWaterOrAnimalOnly(t, p.Id), 10) is { Count: > 1 } chase)
        {
            g.TryMove(u, chase[0], attack: false);
            return;
        }
        var front = g.CitiesOf(p).ToList();
        if (front.Count == 0) { g.AutoExplore(u); return; }
        var target = g.S.Cities.Where(c => p.AtWar.Contains(c.Owner) && g.Explored(p, c.X, c.Y)).MinBy(c => front.Min(f => Map.Dist(f.X, f.Y, c.X, c.Y)) + c.Pop * 0.2);
        if (target != null)
        {
            var troops = g.UnitsOf(p).Where(x => !_guards.ContainsKey(x.Id) && g.D(x).IsMilitary && g.D(x).Class != UnitClass.Recon && g.D(x).Domain == Domain.Land).ToList();
            int gathered = troops.Count(x => Map.Dist(x.X, x.Y, u.X, u.Y) <= 2);
            int dist = Map.Dist(u.X, u.Y, target.X, target.Y);
            if (dist == 1 && gathered >= 3) { if (!Strike(u, 0.35)) g.Pillage(u); return; }
            if (gathered >= Math.Min(4, Math.Max(3, troops.Count * 2 / 3)) || dist <= 3 && gathered >= 3)
            {
                if (g.FindPath(u, target.X, target.Y, 60) is { Count: > 1 } path) g.TryMove(u, path[0], attack: false);
                return;
            }
            // Assemble in the city closest to the enemy.
            var camp = front.MinBy(f => Map.Dist(f.X, f.Y, target.X, target.Y))!;
            if (Map.Dist(u.X, u.Y, camp.X, camp.Y) > 1) g.OrderGoto(u, camp.X, camp.Y); else u.Order = Order.Fortify;
            return;
        }
        var home = front.MinBy(f => Map.Dist(f.X, f.Y, u.X, u.Y))!;
        if (u.X != home.X || u.Y != home.Y) g.OrderGoto(u, home.X, home.Y); else u.Order = Order.Fortify;
    }

    void Settle(Unit u)
    {
        if (g.CitiesOf(p).Any() is false && g.S.Turn == 0 && g.FoundCity(u) != null) return;
        if (g.CitiesOf(p).Count() >= g.CityLimit(p)) { GoToCity(u, g.Capital(p)); return; }
        var site = BestSite(u.X, u.Y, u);
        if (site == null) { if (g.FoundCity(u) == null) GoToCity(u, g.Capital(p)); return; }
        if (u.X != site.X || u.Y != site.Y) g.OrderGoto(u, site.X, site.Y);
        if (u.X == site.X && u.Y == site.Y) g.FoundCity(u);
    }

    Tile? BestSite(int x, int y, Unit? u = null)
    {
        int range = g.CitiesOf(p).Any() ? 10 : 5;
        var sites = Map.Around(x, y, range).Where(t => g.Explored(p, t.X, t.Y) && !t.IsWater && t.Passable && (t.Owner < 0 || t.Owner == p.Id)
                && g.S.Cities.All(c => Map.Dist(c.X, c.Y, t.X, t.Y) >= Game.MinCityDistance))
            .Select(t => (t, v: SiteValue(t) - Map.Dist(x, y, t.X, t.Y) * 1.1)).Where(s => s.v > 7).OrderByDescending(s => s.v).Take(6);
        // Without a unit we only need to know whether a site exists; with one it must also be reachable.
        foreach (var (t, _) in sites)
            if (u == null ? SameLand(x, y, t) : t.X == u.X && t.Y == u.Y || g.FindPath(u, t.X, t.Y, 40) != null) return t;
        return null;
    }

    bool SameLand(int x, int y, Tile goal)
    {
        var seen = new HashSet<Tile> { Map[x, y] }; var q = new Queue<Tile>(seen);
        while (q.TryDequeue(out var t) && seen.Count < 900)
        {
            if (t == goal) return true;
            foreach (var n in Map.Neighbors(t)) if (!n.IsWater && n.Passable && g.Explored(p, n.X, n.Y) && seen.Add(n)) q.Enqueue(n);
        }
        return false;
    }

    double SiteValue(Tile c)
    {
        double v = c.River ? 3 : 0;
        if (Map.Neighbors(c).Any(n => n.Terrain == Terrain.Coast)) v += 1.5;
        foreach (var t in Map.CityRadius(c.X, c.Y))
        {
            if (!g.Explored(p, t.X, t.Y)) { v += 0.3; continue; }
            if (t.Owner >= 0) { v -= 0.6; continue; }
            var y = g.TileYield(p, t);
            v += (y.Food * 1.2 + y.Production + y.Commerce * 0.6) * 0.45 - 0.5;
            if (g.ResourceVisible(p, t)) v += g.Of(p).HasResource(t.Resource!) ? 1 : 2.5;
        }
        return v;
    }

    void Missionary(Unit u)
    {
        var target = g.CitiesOf(p).Where(c => u.Carries != null && !c.Religions.Contains(u.Carries)).MinBy(c => Map.Dist(c.X, c.Y, u.X, u.Y));
        if (target != null && GoToCity(u, target)) g.Spread(u);
        else if (target == null) u.Order = Order.Sleep;
    }

    void Herd(Unit u)
    {
        if (g.WhyNotHerd(u) == null) { g.ReleaseHerd(u); return; }
        var path = u.Carries == null || g.Of(p).HasResource(u.Carries) ? null : g.FindNearest(u, t => t.Owner == p.Id && t.CityId < 0 && t.Resource == null && MapTokens.AnyStrict(t, R.Resources[u.Carries].On), 25);
        if (path != null) g.OrderGoto(u, path[^1].X, path[^1].Y);
        else if (GoToCity(u, g.CitiesOf(p).MinBy(c => Map.Dist(c.X, c.Y, u.X, u.Y)))) g.Slaughter(u);
    }

    IEnumerable<Tile> SeaJobs(City c) => Map.CityRadius(c.X, c.Y).Where(t => t.IsWater && t.Improvement == null && g.WorkOptions(p, t, true).Any());

    void SeaWork(Unit u)
    {
        if (g.TileOf(u) is { IsWater: true } here && g.WorkOptions(p, here, true).FirstOrDefault() is { } job) { g.StartWork(u, job); return; }
        var path = g.FindNearest(u, t => t.IsWater && t.Improvement == null && g.WorkOptions(p, t, true).Any(), 20);
        if (path == null) { u.Order = Order.Sleep; return; }
        g.OrderGoto(u, path[^1].X, path[^1].Y);
        if (g.FindUnit(u.Id) != null && u.Moves > 0 && g.TileOf(u).IsWater && g.WorkOptions(p, g.TileOf(u), true).FirstOrDefault() is { } j) g.StartWork(u, j);
    }
}

public partial class Game
{
    /// <summary>True if nothing on the tile threatens settlements (only animals, or nobody).</summary>
    internal bool IsWaterOrAnimalOnly(Tile t, int owner) => t.IsWater || EnemiesAt(t, owner).All(u => D(u).Class == UnitClass.Animal);

    /// <summary>Automated worker: improves what the cities need most, then connects them with roads.</summary>
    public void AutoWork(Unit u)
    {
        var p = P(u.Owner);
        u.Order = Order.AutoWork;
        bool Danger(Tile t) => Map.Around(t.X, t.Y, 1).Any(n => EnemiesAt(n, u.Owner).Any(e => D(e).Class != UnitClass.Animal || D(e).Aggression > 0.3 && t.Owner != u.Owner));
        if (Danger(TileOf(u)) && UnitsAt(u.X, u.Y).All(o => D(o).Strength <= 0))
        {
            TileOf(u).Project = null;
            if (CitiesOf(p).MinBy(c => Map.Dist(c.X, c.Y, u.X, u.Y)) is { } refuge && OwnCityUnder(u) == null) { OrderGoto(u, refuge.X, refuge.Y); u.Order = Order.AutoWork; }
            return;
        }
        if (TileOf(u).Project != null) return;
        var busy = UnitsOf(p).Where(o => o != u && D(o).Can(Ability.Work)).Select(o => o.Order == Order.AutoWork && TileOf(o).Project == null ? Map[o.GotoX, o.GotoY] : TileOf(o)).ToHashSet();
        (Tile t, string job, double v) best = default;
        foreach (var t in CitiesOf(p).SelectMany(c => Map.CityRadius(c.X, c.Y)).Distinct())
        {
            if (t.Owner != p.Id || t.IsWater || busy.Contains(t) || Danger(t)) continue;
            foreach (var job in WorkOptions(p, t, false))
            {
                double v = JobValue(p, t, job);
                if (v <= 0) continue;
                v /= ProjectTurns(t, job) + 1.5 + Map.Dist(u.X, u.Y, t.X, t.Y) * 1.2;
                if (v > best.v) best = (t, job, v);
            }
        }
        if (best.t == null) { if (OwnCityUnder(u) == null && Capital(p) is { } cap) { OrderGoto(u, cap.X, cap.Y); u.Order = Order.AutoWork; } return; }
        if (u.X != best.t.X || u.Y != best.t.Y) { OrderGoto(u, best.t.X, best.t.Y); if (FindUnit(u.Id) == null) return; u.Order = Order.AutoWork; u.GotoX = best.t.X; u.GotoY = best.t.Y; }
        if (u.X == best.t.X && u.Y == best.t.Y) StartWork(u, best.job!);
    }

    double JobValue(Player p, Tile t, string job)
    {
        bool worked = S.Cities.Any(c => c.Owner == p.Id && c.Worked.Contains(Map.Index(t)));
        if (job == "@clear") return t.Feature == Feature.Jungle && t.Improvement == null ? 1.5 : 0;
        if (job is "@trail" or "@road") return (worked && t.Improvement != null ? 1.2 : 0.15) * (t.Route == Route.None ? 1 : 0.5);
        var old = t.Improvement; var feature = t.Feature;
        var before = TileYield(p, t); bool connected = IsConnected(p, t);
        t.Improvement = job; if (R.Improvements[job].Clears && t.IsWooded) t.Feature = Feature.None;
        var after = TileYield(p, t); bool connects = IsConnected(p, t);
        t.Improvement = old; t.Feature = feature;
        double gain = (after.Food - before.Food) * 3 + (after.Production - before.Production) * 2.4 + (after.Commerce - before.Commerce) * 1.6;
        if (R.Improvements[job].GrowsTo != null) gain += 1.2;
        if (connects && !connected) gain += Of(p).HasResource(t.Resource!) ? 3 : 9;
        if (connected && !connects) return 0;                                          // never give up a resource
        return gain * (worked ? 1.5 : 0.8);
    }
}

namespace Civ2.Core;

public partial class Game
{
    public bool IsOver => S.Winner >= 0;

    /// <summary>Ends the human turn, lets everyone else play and starts the next turn.</summary>
    public void EndTurn()
    {
        foreach (var p in Civs)
        {
            if (!p.Alive) continue;
            if (!p.Human) new AiPlayer(this, p).TakeTurn();
            ProcessPlayer(p);
        }
        WildTurn();
        S.Turn++;
        UpdateBorders();
        UpdateDeals();
        SpreadReligions();
        GrowImprovements();
        foreach (var u in S.Units.ToList()) RefreshUnit(u);
        foreach (var p in Civs) CheckAlive(p);
        CheckVictory();
        if (S.Log.Count > 400) S.Log.RemoveRange(0, S.Log.Count - 400);
        Invalidate();
        if (Human.Human) foreach (var u in UnitsOf(Human).ToList()) if (FindUnit(u.Id) != null) ContinueOrder(u);
        Invalidate();
    }

    void ProcessPlayer(Player p)
    {
        AdvanceWork(p);
        Invalidate();
        double science = SciencePerTurn(p), gold = GoldPerTurn(p);
        foreach (var c in CitiesOf(p).ToList()) ProcessCity(p, c);
        Research(p, science);
        if (Has(p, Mechanic.Treasury))
        {
            p.Gold += gold;
            if (p.Gold < 0) Bankrupt(p); else p.Strikes = 0;
        }
        if (p.Anarchy > 0) p.Anarchy--;
        Invalidate();
    }

    void Bankrupt(Player p)
    {
        p.Gold = 0; p.Strikes++;
        Log(p, LogKind.Bad, "Our treasury is empty! Lower the science rate or our warriors will leave.");
        if (p.Strikes < 3) return;
        var leaver = UnitsOf(p).Where(u => D(u).IsMilitary && u.Cargo < 0).MinBy(u => D(u).Strength);
        if (leaver == null) return;
        Log(p, LogKind.Bad, $"Unpaid, our {D(leaver).Name} have deserted.", leaver.X, leaver.Y);
        Remove(leaver);
    }

    void Research(Player p, double science)
    {
        if (p.Researching == null) NextResearch(p);
        if (p.Researching == null && !p.Human) return;
        if (p.Researching == null)
        {
            // Nothing chosen: keep the insight for whatever is picked next.
            p.Progress["@saved"] = p.Progress.GetValueOrDefault("@saved") + science;
            return;
        }
        if (p.Progress.Remove("@saved", out var saved)) science += saved;
        double have = p.Progress.GetValueOrDefault(p.Researching) + science, cost = TechCost(p, p.Researching);
        if (have < cost) { p.Progress[p.Researching] = have; return; }
        GrantTech(p, p.Researching);
        if (have > cost) p.Progress["@saved"] = Math.Min(have - cost, cost);
    }

    void ProcessCity(Player p, City c)
    {
        var s = Stats(c);
        // growth
        c.Food += s.Surplus;
        double need = GrowthNeeded(c);
        if (c.Food < 0)
        {
            c.Food = 0;
            if (c.Pop > 1) { c.Pop--; Log(p, LogKind.Bad, $"{c.Name} starves.", c.X, c.Y); }
        }
        else if (c.Pop >= s.MaxPop || s.Angry > 0) c.Food = Math.Min(c.Food, need);
        else if (c.Food >= need)
        {
            c.Food = Math.Min(c.Food - need + need * Math.Min(80, s.Fx.Get(Fx.FoodKept)) / 100, need);
            c.Pop++;
            Log(p, LogKind.City, $"{c.Name} grows to size {c.Pop}.", c.X, c.Y);
            if (c.Pop == s.MaxPop && p.Human) Log(p, LogKind.Info, $"{c.Name} is as large as we can manage ({s.MaxPop}). Better shelter and food raise the limit, and {TechFor(Mechanic.PermanentSettlement)} removes it.", c.X, c.Y);
        }
        c.Culture += s.Culture;
        if (c.RushAnger > 0) c.RushAnger--;
        if (s.GreatPoints > 0) GreatPeople(p, c, s);
        Build(p, c, s);
    }

    public double GreatPersonCost(Player p) => (60 + 60 * p.GreatPeople) * Pace;

    void GreatPeople(Player p, City c, CityStats s)
    {
        c.GreatPoints += s.GreatPoints;
        foreach (var (k, n) in c.Specialists) Add(R.Specialists[k].Great, 3 * n);
        foreach (var b in c.Buildings) if (R.Buildings[b].Great is { } g) Add(g, 1);
        void Add(string type, double v) => c.GreatByType[type] = c.GreatByType.GetValueOrDefault(type) + v;
        if (c.GreatPoints < GreatPersonCost(p) || c.GreatByType.Count == 0) return;
        c.GreatPoints -= GreatPersonCost(p);
        p.GreatPeople++;
        double roll = Rand() * c.GreatByType.Values.Sum();
        string born = c.GreatByType.Keys.Last();
        foreach (var (type, v) in c.GreatByType) if ((roll -= v) < 0) { born = type; break; }
        c.GreatByType.Clear();
        var unit = R.Units.Values.First(u => u.Great == born);
        Spawn(unit.Id, p.Id, c.X, c.Y);
        LogAll(LogKind.World, $"A {unit.Name} was born in {c.Name}.", c.X, c.Y);
    }

    void Build(Player p, City c, CityStats s)
    {
        if (c.Queue.Count > 0 && IsProcess(c.Queue[0]))
        {
            if (c.Queue[0] == "p:culture") c.Culture += s.Production * 0.5;            // science and gold are added to the empire totals
            if (c.Queue.Count > 1) c.Queue.RemoveAt(0);
            return;
        }
        while (c.Queue.Count > 0 && !CanBuild(c, c.Queue[0]))
        {
            var item = c.Queue[0];
            c.Queue.RemoveAt(0);
            Log(p, LogKind.Bad, $"{c.Name} can no longer build {ItemName(item)}: {WhyNotBuild(c, item)}.", c.X, c.Y);
        }
        if (c.Queue.Count == 0) { c.Production = Math.Min(c.Production + s.Production, 60 * Pace); return; }
        c.Production += ProductionFor(c, c.Queue[0]);
        double cost = ItemCost(c.Queue[0]);
        if (c.Production < cost) return;
        c.Production -= cost;
        var done = c.Queue[0];
        c.Queue.RemoveAt(0);
        Complete(p, c, done);
        if (c.Queue.Count == 0 && c.AutoBuild && new AiPlayer(this, p).ChooseProduction(c) is { } next) c.Queue.Add(next);
    }

    void Complete(Player p, City c, string item)
    {
        if (IsUnit(item))
        {
            var d = R.Units[item[2..]];
            var spot = TileOf(c);
            if (d.Domain == Domain.Sea && Map.Neighbors(spot).FirstOrDefault(t => t.Terrain == Terrain.Coast) == null) return;
            var u = Spawn(d.Id, p.Id, c.X, c.Y);
            var fx = Stats(c).Fx;
            if (d.Strength > 0)
                u.Xp = (int)(fx.Get(Fx.UnitXp) + d.Class switch { UnitClass.Recon => fx.Get(Fx.HunterXp), UnitClass.Mounted => fx.Get(Fx.MountedXp), UnitClass.Naval => fx.Get(Fx.NavalXp), _ => 0 });
            if (d.NeedsReligion) u.Carries = p.StateReligion != null && c.Religions.Contains(p.StateReligion) ? p.StateReligion : c.Religions.First();
            c.Pop -= d.PopCost;
            Log(p, LogKind.City, $"{c.Name} has trained {d.Name}.", c.X, c.Y);
        }
        else
        {
            var b = R.Buildings[item[2..]];
            if (b.Group != null) c.Buildings.RemoveWhere(o => R.Buildings[o].Group == b.Group);
            c.Buildings.Add(b.Id);
            foreach (var old in R.Buildings.Values.Where(o => o.ReplacedBy == b.Id)) c.Buildings.Remove(old.Id);
            if (b.Kind == BuildingKind.World)
            {
                S.WondersBuilt[b.Id] = c.Id;
                LogAll(LogKind.World, $"{Cap(NameOf(p.Id))} have completed {b.Name} in {c.Name}!", c.X, c.Y);
                // Everyone else gets half of their effort back as knowledge gained along the way.
                foreach (var o in S.Cities.Where(o => o != c && o.Queue.FirstOrDefault() == item))
                {
                    var op = P(o.Owner);
                    op.Progress["@saved"] = op.Progress.GetValueOrDefault("@saved") + o.Production / 2;
                    o.Production = 0;
                }
            }
            else Log(p, LogKind.City, $"{c.Name} has built {b.Name}.", c.X, c.Y);
        }
        Invalidate();
    }

    void RefreshUnit(Unit u)
    {
        bool rested = !u.Acted;
        if (rested && u.Hp < 100)
        {
            var t = TileOf(u); int heal = 5;
            if (t.Owner == u.Owner) heal = 10;
            if (OwnCityUnder(u) is { } c) heal = 15 + (int)Stats(c).Fx.Get(Fx.HealRate);
            heal += UnitsAt(u.X, u.Y).Where(o => o.Owner == u.Owner).Select(o => o.Promotions.Sum(p => R.Promotions[p].Heal)).DefaultIfEmpty().Max();
            u.Hp = Math.Min(100, u.Hp + heal);
        }
        u.FortifyTurns = rested && u.Order is Order.Fortify or Order.Heal ? Math.Min(5, u.FortifyTurns + 1) : 0;
        u.Moves = MaxMoves(u); u.Acted = false; u.Skipped = false;
    }

    // ───────────── borders ─────────────
    /// <summary>Every tile belongs to the city with the strongest pull on it.</summary>
    public void UpdateBorders()
    {
        var pull = new double[Map.Tiles.Length];
        var owner = new int[Map.Tiles.Length]; Array.Fill(owner, -1);
        foreach (var c in S.Cities)
        {
            int r = BorderRadius(c);
            foreach (var t in Map.Around(c.X, c.Y, r))
            {
                int dx = t.X - c.X, dy = t.Y - c.Y;
                if (r > 1 && dx * dx + dy * dy > (r + 0.5) * (r + 0.5)) continue;
                int i = Map.Index(t);
                double d = Math.Max(Math.Abs(dx), Math.Abs(dy));
                double v = d == 0 ? double.MaxValue : (c.Culture + 20) / ((d + 1) * (d + 1)) * (d <= 1 ? 4 : 1) * (t.Owner == c.Owner ? 1.4 : 1);
                if (v > pull[i]) { pull[i] = v; owner[i] = c.Owner; }
            }
        }
        for (int i = 0; i < owner.Length; i++)
        {
            var t = Map.Tiles[i];
            if (t.Owner == owner[i]) continue;
            t.Owner = owner[i];
            if (owner[i] >= 0) P(owner[i]).Explored[i] = 1;
        }
        // People caught inside newly closed borders are led out politely.
        foreach (var u in S.Units.Where(u => !IsWild(u.Owner) && u.Cargo < 0).ToList())
        {
            int o = TileOf(u).Owner;
            if (o >= 0 && o != u.Owner && BordersClosed(u.Owner, o)) { Meet(P(u.Owner), P(o)); ExpelTrespassers(P(u.Owner), P(o)); }
        }
        Invalidate();
    }

    void GrowImprovements()
    {
        var worked = S.Cities.SelectMany(c => c.Worked).ToHashSet();
        foreach (var t in Map.Tiles)
        {
            if (t.Improvement == null || R.Improvements[t.Improvement].GrowsTo is not { } next || !worked.Contains(Map.Index(t))) continue;
            if (++t.ImprovementAge < R.Improvements[t.Improvement].GrowTurns * Pace) continue;
            t.Improvement = next; t.ImprovementAge = 0;
        }
    }

    void SpreadReligions()
    {
        foreach (var c in S.Cities.ToList())
            foreach (var faith in S.ReligionsFounded.Keys)
            {
                if (c.Religions.Contains(faith)) continue;
                double chance = S.Cities.Where(o => o.Religions.Contains(faith)).Select(o => 0.02 / Math.Max(2, Map.Dist(o.X, o.Y, c.X, c.Y)) * (S.ReligionsFounded[faith] == o.Id ? 3 : 1)).DefaultIfEmpty().Max();
                if (P(c.Owner).StateReligion == faith) chance *= 3;
                if (Rand() >= chance / (1 + c.Religions.Count)) continue;
                c.Religions.Add(faith);
                Log(P(c.Owner), LogKind.World, $"{R.Religions[faith].Name} has spread to {c.Name}.", c.X, c.Y);
            }
    }

    // ───────────── victory ─────────────
    void CheckVictory()
    {
        if (IsOver) return;
        var alive = Civs.Where(p => p.Alive).ToList();
        if (Human.Human && !Human.Alive) { Win(alive.MaxBy(Score) ?? Human, "Our people have vanished from history"); return; }
        if (alive.Count == 1 && Civs.Count() > 1) { Win(alive[0], "Conquest"); return; }
        int land = Map.Tiles.Count(t => !t.IsWater && t.Passable);
        foreach (var p in alive)
            if (Map.Tiles.Count(t => !t.IsWater && t.Passable && t.Owner == p.Id) > land * 0.55) { Win(p, "Domination"); return; }
        if (S.Turn >= S.Settings.TurnLimit) Win(alive.MaxBy(Score)!, "Legacy (highest score)");
    }

    void Win(Player p, string how)
    {
        S.Winner = p.Id; S.Victory = how;
        LogAll(LogKind.World, $"{Cap(NameOf(p.Id))} have won: {how}.");
    }

    // ───────────── what needs the player's attention ─────────────
    public IEnumerable<Unit> IdleUnits(Player p) => UnitsOf(p).Where(u => u.Order == Order.None && u.Moves > 0 && !u.Skipped && u.Cargo < 0);
}

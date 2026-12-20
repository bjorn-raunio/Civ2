namespace Civ2.Core;

/// <summary>Strengths of both sides with a readable list of what went into them.</summary>
public record CombatPreview(double Attack, double Defense, double WinChance, List<string> AttackMods, List<string> DefenseMods);

public partial class Game
{
    double AttackStrength(Unit a, Unit d, Tile at, List<string>? why = null)
    {
        var def = D(a); double pct = 0;
        void Add(double v, string what) { if (v != 0) { pct += v; why?.Add($"{(v > 0 ? "+" : "")}{v:0}% {what}"); } }
        foreach (var p in a.Promotions.Select(p => R.Promotions[p]))
        {
            Add(p.Strength, p.Name);
            Add(p.Vs.GetValueOrDefault(D(d).Class), p.Name);
            if (at.CityId >= 0) Add(p.CityAttack, p.Name);
        }
        Add(def.Vs.GetValueOrDefault(D(d).Class), "against " + D(d).Class.ToString().ToLower());
        if (at.CityId >= 0) Add(def.CityAttack, "city attack");
        return def.Strength * Math.Max(0.1, 1 + pct / 100) * a.Hp / 100;
    }

    double DefenseStrength(Unit d, Unit a, Tile at, List<string>? why = null)
    {
        var def = D(d); double pct = 0;
        void Add(double v, string what) { if (v != 0) { pct += v; why?.Add($"{(v > 0 ? "+" : "")}{v:0}% {what}"); } }
        foreach (var p in d.Promotions.Select(p => R.Promotions[p]))
        {
            Add(p.Strength, p.Name);
            Add(p.Vs.GetValueOrDefault(D(a).Class), p.Name);
            foreach (var (k, v) in p.Terrain) if (MapTokens.Loose(at, k)) Add(v, p.Name);
            if (at.CityId >= 0) Add(p.CityDefense, p.Name);
        }
        Add(def.Vs.GetValueOrDefault(D(a).Class), "against " + D(a).Class.ToString().ToLower());
        foreach (var (k, v) in def.Terrain) if (MapTokens.Loose(at, k)) Add(v, "in " + k);
        if (at.Elevation == Elevation.Hills) Add(25, "hills");
        if (at.IsWooded) Add(50, "woods");
        Add(5 * d.FortifyTurns, "fortified");
        if (at.CityId >= 0 && CityAt(at) is { } c && c.Owner == d.Owner)
        {
            Add(def.CityDefense, "city defender");
            Add(Math.Round(Stats(c).Defense * (1 - Math.Min(100, D(a).Breach) / 100.0)), "city defences");
        }
        return def.Strength * Math.Max(0.1, 1 + pct / 100) * d.Hp / 100;
    }

    public Unit? BestDefender(Tile t, Unit attacker) =>
        EnemiesAt(t, attacker.Owner).Where(u => D(u).Strength > 0 && (D(u).Domain == Domain.Sea) == t.IsWater)
            .MaxBy(u => DefenseStrength(u, attacker, t));

    static (int toDefender, int toAttacker) Damage(double a, double d) =>
        (Math.Clamp((int)Math.Round(20 * (3 * a + d) / (3 * d + a)), 6, 60), Math.Clamp((int)Math.Round(20 * (3 * d + a) / (3 * a + d)), 6, 60));

    int NetFirstStrikes(Unit a, Unit d) => D(a).FirstStrikes - D(d).FirstStrikes;

    public CombatPreview Preview(Unit a, Unit d, Tile at)
    {
        List<string> am = [], dm = [];
        double sa = AttackStrength(a, d, at, am), sd = DefenseStrength(d, a, at, dm);
        double p = sa / (sa + sd);
        var (dmgD, dmgA) = Damage(sa, sd);
        int needA = (d.Hp + dmgD - 1) / dmgD, needD = (a.Hp + dmgA - 1) / dmgA;

        // Chance to land needA hits before taking needD, after the free first strikes.
        double Win(int na, int nd)
        {
            if (na <= 0) return 1;
            if (nd <= 0) return 0;
            double sum = 0, term = Math.Pow(p, na);
            for (int k = 0; k < nd; k++) { sum += term; term *= (1 - p) * (na + k) / (k + 1); }
            return sum;
        }
        int fs = NetFirstStrikes(a, d), n = Math.Abs(fs);
        double hit = fs > 0 ? p : 1 - p, total = 0, binom = Math.Pow(1 - hit, n);
        for (int j = 0; j <= n; j++)
        {
            total += binom * (fs > 0 ? Win(needA - j, needD) : Win(needA, needD - j));
            if (j < n) binom *= hit / (1 - hit) * (n - j) / (j + 1);
        }
        return new(sa, sd, Math.Clamp(total, 0, 1), am, dm);
    }

    void Attack(Unit a, Unit d, Tile at)
    {
        double sa = AttackStrength(a, d, at), sd = DefenseStrength(d, a, at), p = sa / (sa + sd);
        var (dmgD, dmgA) = Damage(sa, sd);
        int fs = NetFirstStrikes(a, d);
        bool withdrew = false;
        a.Acted = true; a.FortifyTurns = 0; a.Moves = Math.Max(0, a.Moves - 1); a.Order = Order.None;
        while (a.Hp > 0 && d.Hp > 0)
        {
            bool hit = Rand() < p;
            if (hit) { if (fs >= 0) d.Hp -= dmgD; }
            else if (fs <= 0)
            {
                if (a.Hp <= dmgA && Rand(100) < D(a).Withdraw) { withdrew = true; break; }
                a.Hp -= dmgA;
            }
            fs -= Math.Sign(fs);
        }
        string an = D(a).Name, dn = D(d).Name;
        var pa = P(a.Owner); var pd = P(d.Owner);
        if (withdrew)
        {
            Log(pa, LogKind.Info, $"Our {an} withdrew from battle with {dn}.", a.X, a.Y);
            Log(pd, LogKind.Info, $"Enemy {an} attacked our {dn} and withdrew.", at.X, at.Y);
            GainXp(a, d, 1); GainXp(d, a, 1);
        }
        else if (a.Hp > 0)
        {
            Log(pa, LogKind.Good, $"Our {an} defeated {dn}.", at.X, at.Y);
            Log(pd, LogKind.Bad, $"Our {dn} was defeated by {an} of {NameOf(a.Owner)}.", at.X, at.Y);
            GainXp(a, d, Math.Clamp((int)Math.Round(3 * sd / sa), 1, 8));
            if (!IsWild(a.Owner)) { if (D(d).Class == UnitClass.Animal) pa.AnimalsHunted++; else pa.Kills++; }
            if (D(d).Class == UnitClass.Animal && !IsWild(a.Owner)) HuntReward(pa, d, at);
            Remove(d);
            // The victor advances if nobody is left to stop it.
            if (D(a).Domain == Domain.Land && BestDefender(at, a) == null && WhyNotEnter(a, at) == null
                && !(at.CityId >= 0 && D(a).Class == UnitClass.Animal)
                && (at.CityId < 0 || AtWar(at.Owner, a.Owner)))
            {
                double m = a.Moves; Step(a, at); if (FindUnit(a.Id) != null) a.Moves = Math.Max(0, m - 1);
            }
        }
        else
        {
            Log(pa, LogKind.Bad, $"Our {an} was defeated while attacking {dn}.", at.X, at.Y);
            Log(pd, LogKind.Good, $"Our {dn} repelled {an} of {NameOf(a.Owner)}.", at.X, at.Y);
            GainXp(d, a, Math.Clamp((int)Math.Round(2 * sa / sd), 1, 6));
            if (!IsWild(d.Owner)) { if (D(a).Class == UnitClass.Animal) { pd.AnimalsHunted++; HuntReward(pd, a, at); } else pd.Kills++; }
            Remove(a);
        }
        Invalidate();
    }

    void GainXp(Unit u, Unit foe, int xp)
    {
        if (IsWild(u.Owner)) return;
        // Beasts teach only so much.
        if (D(foe).Class == UnitClass.Animal) xp = Math.Min(xp, Math.Max(0, 17 - u.Xp));
        u.Xp += xp;
    }

    /// <summary>Meat and hides from a kill, or a live capture once taming is known.</summary>
    void HuntReward(Player p, Unit beast, Tile at)
    {
        var d = D(beast);
        if (!Has(p, Mechanic.Hunting)) return;
        if (d.Tames != null && Has(p, Mechanic.Taming) && !at.IsWater && Rand() < 0.4)
        {
            var captive = Spawn("captive_animal", p.Id, at.X, at.Y);
            captive.Carries = d.Tames; captive.Moves = 0;
            Log(p, LogKind.Good, $"We captured live {R.Resources[d.Tames].Name}! Release them inside our borders to start a herd.", at.X, at.Y);
            return;
        }
        var city = CitiesOf(p).MinBy(c => Map.Dist(c.X, c.Y, at.X, at.Y));
        if (city == null) return;
        int dist = Map.Dist(city.X, city.Y, at.X, at.Y);
        double k = (1 + Of(p).Fx.Get(Fx.HuntPct) / 100) * (dist <= 4 ? 1 : dist <= 8 ? 0.7 : 0.4) * Pace;
        double food = Math.Round(d.Hunt.Food * k), prod = Math.Round(d.Hunt.Production * k);
        city.Food += food; city.Production += prod;
        Log(p, LogKind.Good, $"The hunt brings {food} food and {prod} production to {city.Name}.", at.X, at.Y);
    }

    void CaptureCity(Unit by, City c)
    {
        var old = P(c.Owner);
        if (IsWild(by.Owner)) { Sack(by, c); return; }
        var p = P(by.Owner);
        double loot = Math.Min(old.Gold, 15 + 5 * c.Pop);
        old.Gold -= loot; p.Gold += loot;
        bool wasCapital = old.CapitalId == c.Id;
        if (c.Pop <= 1 && !c.Buildings.Any(b => R.Buildings[b].Kind == BuildingKind.World))
        {
            LogAll(LogKind.War, $"{c.Name} was razed by {NameOf(p.Id)}.", c.X, c.Y);
            DestroyCity(c);
        }
        else
        {
            LogAll(LogKind.War, $"{c.Name} was captured by {NameOf(p.Id)}.", c.X, c.Y);
            c.Pop = Math.Max(1, c.Pop - 1); c.Culture = Math.Min(c.Culture / 2, 60 * Pace); c.Queue.Clear(); c.Production = 0; c.Locked.Clear(); c.Worked.Clear(); c.Specialists.Clear();
            c.Buildings.RemoveWhere(b => R.Buildings[b].Kind == BuildingKind.National || R.Buildings[b].Kind == BuildingKind.Normal && Rand() < 0.35);
            c.Owner = p.Id; c.AutoBuild = false;
            if (Capital(p) == null) { p.CapitalId = c.Id; c.Buildings.Add("palace"); }
        }
        if (wasCapital) MoveCapital(old);
        UpdateBorders();
        CheckAlive(old);
    }

    /// <summary>Raiders do not hold cities: they kill, steal and disappear.</summary>
    void Sack(Unit raider, City c)
    {
        var p = P(c.Owner);
        double gold = Math.Min(p.Gold, 20 + 5 * c.Pop); p.Gold -= gold;
        if (c.Pop > 1 || p.CapitalId == c.Id)
        {
            c.Pop = Math.Max(1, c.Pop - 1); c.Production = 0; c.Food = 0;
            Log(p, LogKind.War, $"Raiders sacked {c.Name}!", c.X, c.Y);
        }
        else
        {
            LogAll(LogKind.War, $"{c.Name} was destroyed by raiders.", c.X, c.Y);
            DestroyCity(c);
        }
        Remove(raider);
        UpdateBorders();
    }

    void DestroyCity(City c)
    {
        TileOf(c).CityId = -1;
        S.Cities.Remove(c); _cities.Remove(c.Id);
        Invalidate();
    }

    void MoveCapital(Player p)
    {
        var next = CitiesOf(p).MaxBy(c => c.Pop + c.Culture / 100);
        p.CapitalId = next?.Id ?? -1;
        next?.Buildings.Add("palace");
    }

    void CheckAlive(Player p)
    {
        if (!p.Alive || CitiesOf(p).Any() || UnitsOf(p).Any(u => D(u).Can(Ability.Found))) return;
        p.Alive = false;
        foreach (var u in UnitsOf(p).ToList()) Remove(u);
        S.Deals.RemoveAll(d => d.A == p.Id || d.B == p.Id);
        S.Offers.RemoveAll(o => o.From == p.Id);
        LogAll(LogKind.World, $"{char.ToUpper(NameOf(p.Id)[0])}{NameOf(p.Id)[1..]} are no more.");
    }
}

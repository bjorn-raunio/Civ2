namespace Civ2.Core;

public partial class Game
{
    public double Power(Player p) => 1 + UnitsOf(p).Sum(u => Math.Pow(D(u).Strength, 1.3) * u.Hp / 100);

    public bool CanTalk(Player a, Player b) => a.Alive && b.Alive && a.Met.Contains(b.Id) && Has(a, Mechanic.Diplomacy) && Has(b, Mechanic.Diplomacy);

    public string? WhyNotWar(Player a, Player b)
    {
        if (!a.Met.Contains(b.Id) || !b.Alive) return "We have not met them";
        if (!Has(a, Mechanic.War)) return "Needs " + TechFor(Mechanic.War);
        if (AtWar(a.Id, b.Id)) return "Already at war";
        if (a.PeaceUntil.GetValueOrDefault(b.Id) > S.Turn) return $"Peace treaty for {a.PeaceUntil[b.Id] - S.Turn} more turns";
        return null;
    }

    public bool DeclareWar(Player a, Player b)
    {
        if (WhyNotWar(a, b) != null) return false;
        a.AtWar.Add(b.Id); b.AtWar.Add(a.Id);
        a.WarSince[b.Id] = b.WarSince[a.Id] = S.Turn;
        a.OpenBorders.Remove(b.Id); b.OpenBorders.Remove(a.Id);
        b.Attitude[a.Id] = b.Attitude.GetValueOrDefault(a.Id) - 4;
        S.Deals.RemoveAll(d => d.A == a.Id && d.B == b.Id || d.A == b.Id && d.B == a.Id);
        S.Offers.RemoveAll(o => o.From == a.Id || o.From == b.Id);
        Invalidate();
        LogAll(LogKind.War, $"War! {Cap(NameOf(a.Id))} have attacked {NameOf(b.Id)}.");
        return true;
    }
    static string Cap(string s) => char.ToUpper(s[0]) + s[1..];

    public void MakePeace(Player a, Player b)
    {
        if (!AtWar(a.Id, b.Id)) return;
        a.AtWar.Remove(b.Id); b.AtWar.Remove(a.Id);
        a.PeaceUntil[b.Id] = b.PeaceUntil[a.Id] = S.Turn + 15;
        LogAll(LogKind.World, $"{Cap(NameOf(a.Id))} and {NameOf(b.Id)} have made peace.");
        ExpelTrespassers(a, b); ExpelTrespassers(b, a);
        Invalidate();
    }

    /// <summary>Moves units out of borders that have just closed to them.</summary>
    void ExpelTrespassers(Player guest, Player host)
    {
        if (!BordersClosed(guest.Id, host.Id)) return;
        foreach (var u in UnitsOf(guest).Where(u => u.Cargo < 0 && TileOf(u).Owner == host.Id).ToList())
        {
            var spot = Enumerable.Range(1, 12).SelectMany(r => Map.Around(u.X, u.Y, r).Where(t => Map.Dist(t.X, t.Y, u.X, u.Y) == r))
                .FirstOrDefault(t => WhyNotEnter(u, t) == null && !HasEnemy(t, u.Owner) && t.IsWater == (D(u).Domain == Domain.Sea));
            if (spot == null) continue;
            SetPos(u, spot.X, spot.Y);
            foreach (var c in S.Units.Where(c => c.Cargo == u.Id).ToList()) SetPos(c, spot.X, spot.Y);
        }
    }

    // ───────────── what the AI thinks ─────────────
    public double AttitudeOf(Player ai, Player to)
    {
        double a = ai.Attitude.GetValueOrDefault(to.Id);
        if (ai.StateReligion != null && to.StateReligion != null) a += ai.StateReligion == to.StateReligion ? 2 : -1.5;
        if (ai.OpenBorders.Contains(to.Id)) a += 1;
        a += Math.Min(2, S.Deals.Count(d => d.A == ai.Id && d.B == to.Id || d.A == to.Id && d.B == ai.Id));
        int friction = CitiesOf(ai).Count(c => CitiesOf(to).Any(o => Map.Dist(c.X, c.Y, o.X, o.Y) <= 6));
        a -= Math.Min(3, friction);
        return a;
    }
    public string AttitudeText(Player ai, Player to) => AttitudeOf(ai, to) switch { <= -4 => "Furious", <= -1.5 => "Annoyed", < 1.5 => "Cautious", < 4 => "Pleased", _ => "Friendly" };

    public bool AcceptsPeace(Player ai, Player from)
    {
        int length = S.Turn - ai.WarSince.GetValueOrDefault(from.Id);
        return length >= 8 && (Power(ai) < Power(from) * 1.3 || length > 35);
    }
    public bool AcceptsBorders(Player ai, Player from) => Has(ai, Mechanic.OpenBorders) && !AtWar(ai.Id, from.Id) && AttitudeOf(ai, from) > -1.5;

    public bool SignBorders(Player a, Player b)
    {
        if (!Has(a, Mechanic.OpenBorders) || !Has(b, Mechanic.OpenBorders) || AtWar(a.Id, b.Id)) return false;
        a.OpenBorders.Add(b.Id); b.OpenBorders.Add(a.Id);
        Invalidate();
        return true;
    }

    /// <summary>How much gold per turn one copy of a resource is worth to a player.</summary>
    public double ResourceWorth(Player p, string id)
    {
        var e = Of(p); var r = R.Resources[id];
        if (e.HasResource(id)) return 0.2;
        double v = 0.5;
        foreach (var (fx, n) in r.Effects) v += n * fx switch { Fx.Happiness => Has(p, Mechanic.Happiness) ? 2 : 0.5, Fx.Health => 1, _ => 0.3 };
        // Does it open up units or workshops we already know how to use?
        v += Math.Min(3, R.Units.Values.Count(u => u.IsBuildable && Knows(p, u.Tech) && (u.All.Contains(id) || u.Any.Contains(id) && !u.Any.Any(e.HasResource))) * 1.5);
        v += Math.Min(3, R.Buildings.Values.Count(b => Knows(p, b.Tech) && (b.All.Contains(id) || b.Any.Contains(id) && !b.Any.Any(e.HasResource))) * 0.8);
        return v;
    }

    /// <summary>Spare copies a player could give away.</summary>
    public IEnumerable<string> Tradeable(Player p, Player to) =>
        Of(p).Resources.Where(r => r.Value > 0 && (R.Resources[r.Key].Reveal == null || Knows(to, R.Resources[r.Key].Reveal))).Select(r => r.Key).Order();

    public string? WhyNotDeal(Deal d)
    {
        var a = P(d.A); var b = P(d.B);
        if (!CanTalk(a, b)) return "We cannot speak with them yet";
        if (AtWar(d.A, d.B)) return "We are at war";
        if (!Has(a, Mechanic.ResourceTrade) || !Has(b, Mechanic.ResourceTrade)) return "Both sides need " + TechFor(Mechanic.ResourceTrade);
        if (d.FromA == null && d.FromB == null) return "Nothing to trade";
        if (d.FromA != null && !Of(a).HasResource(d.FromA)) return "We no longer have that";
        if (d.FromB != null && !Of(b).HasResource(d.FromB)) return "They no longer have that";
        if (d.GoldFromA > 0 && (!Has(a, Mechanic.Treasury) || a.Gold <= 0 && GoldPerTurn(a) < d.GoldFromA)) return "We cannot pay that";
        if (d.GoldFromB > 0 && (!Has(b, Mechanic.Treasury) || GoldPerTurn(b) < d.GoldFromB)) return "They cannot pay that";
        return null;
    }

    /// <summary>The AI (side B) weighs what it gets against what it loses.</summary>
    public double DealBalanceForB(Deal d)
    {
        var b = P(d.B); var a = P(d.A);
        double gets = (d.FromA == null ? 0 : ResourceWorth(b, d.FromA)) + d.GoldFromA;
        double loses = d.GoldFromB;
        if (d.FromB != null)
        {
            int copies = Of(b).Resources.GetValueOrDefault(d.FromB);
            double full = 1.5 + R.Resources[d.FromB].Effects.Sum(x => x.Value * (x.Key == Fx.Happiness ? 2 : 1));
            loses += copies > 1 ? 0.8 : full * 1.8;
        }
        return gets * (1 + 0.06 * Math.Clamp(AttitudeOf(b, a), -5, 5)) - loses;
    }
    public bool AcceptsDeal(Deal d) => WhyNotDeal(d) == null && DealBalanceForB(d) >= 0;

    public bool SignDeal(Deal d)
    {
        if (WhyNotDeal(d) != null) return false;
        d.Until = S.Turn + 25;
        S.Deals.Add(d);
        var a = P(d.A); var b = P(d.B);
        b.Attitude[a.Id] = Math.Min(4, b.Attitude.GetValueOrDefault(a.Id) + 0.5);
        a.Attitude[b.Id] = Math.Min(4, a.Attitude.GetValueOrDefault(b.Id) + 0.5);
        Invalidate();
        return true;
    }
    public void CancelDeal(Deal d) { S.Deals.Remove(d); Invalidate(); }

    public string DescribeSide(string? res, int gold) =>
        string.Join(" + ", new[] { res == null ? null : R.Resources[res].Name, gold > 0 ? $"{gold} gold/turn" : null }.Where(x => x != null)) is { Length: > 0 } s ? s : "nothing";

    void UpdateDeals()
    {
        foreach (var d in S.Deals.ToList())
        {
            var a = P(d.A); var b = P(d.B);
            bool broken = !a.Alive || !b.Alive || d.FromA != null && Of(a).Resources.GetValueOrDefault(d.FromA) < 0 || d.FromB != null && Of(b).Resources.GetValueOrDefault(d.FromB) < 0;
            if (!broken && S.Turn < d.Until) continue;
            CancelDeal(d);
            string text = broken ? "could no longer be honoured" : "has run out";
            Log(a, LogKind.Info, $"Our trade with {NameOf(b.Id)} ({DescribeSide(d.FromA, d.GoldFromA)} for {DescribeSide(d.FromB, d.GoldFromB)}) {text}.");
            Log(b, LogKind.Info, $"Our trade with {NameOf(a.Id)} ({DescribeSide(d.FromB, d.GoldFromB)} for {DescribeSide(d.FromA, d.GoldFromA)}) {text}.");
        }
    }

    /// <summary>The human answers an offer made by an AI.</summary>
    public bool AnswerOffer(Offer o, bool accept)
    {
        if (!S.Offers.Remove(o)) return false;
        var from = P(o.From);
        if (!accept) { from.Attitude[Human.Id] = from.Attitude.GetValueOrDefault(Human.Id) - 0.2; return true; }
        switch (o.Kind)
        {
            case OfferKind.Peace: MakePeace(from, Human); return true;
            case OfferKind.OpenBorders: return SignBorders(from, Human);
            default: return o.Deal != null && SignDeal(o.Deal);
        }
    }
}

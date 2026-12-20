namespace Civ2.Core;

/// <summary>Animals roam the unclaimed land; raiders come for the settlements.</summary>
public partial class Game
{
    void WildTurn()
    {
        foreach (var u in UnitsOf(Wild).ToList())
        {
            if (FindUnit(u.Id) == null) continue;
            if (D(u).Class == UnitClass.Animal) AnimalTurn(u); else RaiderTurn(u);
        }
        SpawnAnimals();
        SpawnRaiders();
    }

    bool SeenByAnyone(Tile t) => Map.Around(t.X, t.Y, 2).Any(n => UnitsAt(n.X, n.Y).Any(u => !IsWild(u.Owner)) || n.Owner >= 0);

    void SpawnAnimals()
    {
        var free = Map.Tiles.Where(t => !t.IsWater && t.Passable && t.Owner < 0 && UnitsAt(t.X, t.Y).Count == 0).ToList();
        int target = free.Count / 16, have = UnitsOf(Wild).Count(u => D(u).Class == UnitClass.Animal);
        int tries = Math.Min(Math.Max(0, target - have), 2 + free.Count / 300);
        for (int i = 0; i < tries && free.Count > 0; i++)
        {
            var t = free[Rand(free.Count)];
            if (SeenByAnyone(t)) continue;
            var fits = R.Units.Values.Where(u => u.Class == UnitClass.Animal && MapTokens.AnyLoose(t, u.Habitat)).ToList();
            // The great beasts of the ice age slowly die out.
            if (S.Turn > 200) fits.RemoveAll(u => u.Id is "a_mammoth" or "a_rhino" or "a_sabertooth" or "a_sloth");
            if (fits.Count == 0) continue;
            int roll = Rand(fits.Sum(u => u.Weight));
            foreach (var u in fits) if ((roll -= u.Weight) < 0) { Spawn(u.Id, Wild.Id, t.X, t.Y); break; }
        }
    }

    void AnimalTurn(Unit u)
    {
        var d = D(u);
        for (int step = 0; step < d.Moves && u.Moves > 0; step++)
        {
            var around = Map.Neighbors(TileOf(u)).Where(t => WhyNotEnter(u, t) == null).ToList();
            double aggression = d.Aggression * (S.Settings.Difficulty switch { 0 => 0.6, 1 => 1, 2 => 1.2, _ => 1.4 }) * (S.Turn < 10 ? 0.3 : 1);
            // Animals keep away from settled land, and only hunt what they think they can beat.
            var prey = around.Where(t => t.Owner < 0 && EnemiesAt(t, u.Owner).Any())
                .Select(t => (t, d: BestDefender(t, u))).Where(p => p.d == null || Preview(u, p.d, p.t).WinChance > 0.3).ToList();
            if (prey.Count > 0 && Rand() < aggression)
            {
                TryMove(u, prey[Rand(prey.Count)].t);
                return;
            }
            if (u.Hp < 60 || Rand() > 0.55) return;
            var go = around.Where(t => t.Owner < 0 && UnitsAt(t.X, t.Y).Count == 0 && MapTokens.AnyLoose(t, d.Habitat)).ToList();
            if (go.Count == 0) go = around.Where(t => t.Owner < 0 && UnitsAt(t.X, t.Y).Count == 0).ToList();
            if (go.Count == 0) { if (TileOf(u).Owner >= 0 && Rand() < 0.1) Remove(u); return; }
            TryMove(u, go[Rand(go.Count)], attack: false);
        }
    }

    void SpawnRaiders()
    {
        var civs = Civs.Where(p => p.Alive).ToList();
        if (S.Turn < 35 || civs.Count == 0) return;
        double avg = civs.Average(p => p.Techs.Count);
        int tier = avg < 32 ? 1 : avg < 68 ? 2 : 3;
        int max = (int)(Map.Tiles.Count(t => !t.IsWater && t.Passable && t.Owner < 0) / 130.0 * (0.6 + 0.35 * S.Settings.Difficulty)) + 1;
        if (UnitsOf(Wild).Count(u => D(u).Raider > 0) >= max || Rand() > 0.16) return;
        var spots = Map.Tiles.Where(t => !t.IsWater && t.Passable && t.Owner < 0 && UnitsAt(t.X, t.Y).Count == 0 && !SeenByAnyone(t)).ToList();
        if (spots.Count == 0) return;
        var s = spots[Rand(spots.Count)];
        var def = R.Units.Values.First(u => u.Raider == tier);
        int group = tier == 1 ? 1 : 1 + Rand(2);
        for (int i = 0; i < group; i++) Spawn(def.Id, Wild.Id, s.X, s.Y);
    }

    void RaiderTurn(Unit u)
    {
        while (u.Moves > 0 && FindUnit(u.Id) != null)
        {
            var target = Map.Neighbors(TileOf(u)).Where(t => WhyNotEnter(u, t) == null && HasEnemy(t, u.Owner))
                .Select(t => (t, d: BestDefender(t, u))).Select(p => (p.t, win: p.d == null ? 1 : Preview(u, p.d, p.t).WinChance))
                .OrderByDescending(p => p.win + (p.t.CityId >= 0 ? 0.15 : 0)).FirstOrDefault();
            if (target.t != null && target.win > 0.35) { TryMove(u, target.t); return; }
            if (Pillage(u) || u.Hp < 60) return;
            var city = S.Cities.Where(c => Map.Dist(c.X, c.Y, u.X, u.Y) <= 14).MinBy(c => Map.Dist(c.X, c.Y, u.X, u.Y));
            var path = city == null ? null : FindPath(u, city.X, city.Y, 40);
            if (path is { Count: > 1 }) { if (TryMove(u, path[0], attack: false) != MoveResult.Moved) return; }
            else
            {
                var go = Map.Neighbors(TileOf(u)).Where(t => WhyNotEnter(u, t) == null && !HasEnemy(t, u.Owner)).ToList();
                if (go.Count == 0 || city != null) return;
                TryMove(u, go[Rand(go.Count)], attack: false);
            }
        }
    }
}

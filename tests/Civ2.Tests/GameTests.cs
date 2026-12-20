using Civ2.Core;

namespace Civ2.Tests;

public class RulesTests
{
    static Rules R => Rules.Default;

    [Fact]
    public void Data_is_consistent() => Assert.Empty(R.Validate());

    [Fact]
    public void Every_mechanic_is_unlocked_by_exactly_one_tech()
    {
        foreach (var m in Enum.GetValues<Mechanic>())
            Assert.Single(R.Techs.Values, t => t.Mechanics.Contains(m));
    }

    [Fact]
    public void The_whole_tree_leads_to_the_classical_age_or_to_something_useful()
    {
        foreach (var t in R.Techs.Values.Where(t => !t.Start && t.Era != Era.Classical))
            Assert.True(R.UnlocksOf(t.Id).Count > 0, $"{t.Id} unlocks nothing");
    }

    [Fact]
    public void Prehistoric_techs_never_depend_on_later_ages()
    {
        foreach (var t in R.Techs.Values)
            foreach (var r in t.Parents) Assert.True(R.Techs[r].Era <= t.Era, $"{t.Id} ({t.Era}) requires {r}");
    }

    /// <summary>No single technology may be the only door between the ages, and alternatives must be real ones.</summary>
    [Fact]
    public void The_ancient_age_can_be_entered_from_several_sides()
    {
        // What can still be learned if one technology never is?
        HashSet<string> Without(string? banned)
        {
            var have = new HashSet<string>();
            for (bool more = true; more;)
            {
                more = false;
                foreach (var t in R.Techs.Values.Where(t => t.Id != banned && t.Requires.All(have.Contains) && (t.AnyOf.Length == 0 || t.AnyOf.Any(have.Contains)))) more |= have.Add(t.Id);
            }
            return have;
        }
        Assert.Equal(R.Techs.Count, Without(null).Count);
        foreach (var late in R.Techs.Values.Where(t => t.Era == Era.Prehistoric && t.Depth >= 4))
            Assert.True(Without(late.Id).Count(id => R.Techs[id].Era == Era.Ancient) > 0, $"{late.Id} blocks the whole Ancient Age");
        foreach (var t in R.Techs.Values)
            foreach (var way in t.AnyOf)
            {
                Assert.True(t.Requires.All(Without(way).Contains), $"{t.Id}: its other requirements already include {way}");
                Assert.All(t.AnyOf.Where(o => o != way), o => Assert.True(Without(o).Contains(way), $"{t.Id}: {way} needs {o}, so it is no alternative"));
            }
    }

    [Fact]
    public void Tech_tree_lines_never_hide_each_other_or_run_behind_boxes()
    {
        var plan = R.TechLayout; const double w = TechLayout.BoxW, h = TechLayout.BoxH;
        var boxes = R.Techs.Keys.Select(id => (id, at: plan.At(id))).ToList();
        foreach (var (a, p) in boxes)
            foreach (var (b, q) in boxes.Where(x => x.id != a)) Assert.False(Math.Abs(p.X - q.X) < w && Math.Abs(p.Y - q.Y) < h + 10, $"{a} and {b} are too close");
        var lines = plan.Pieces.SelectMany(p => p.Points.Zip(p.Points.Skip(1), (s, e) => (p.From, x1: Math.Min(s.X, e.X), x2: Math.Max(s.X, e.X), y1: Math.Min(s.Y, e.Y), y2: Math.Max(s.Y, e.Y)))).ToList();
        foreach (var l in lines)
        {
            foreach (var (id, p) in boxes) Assert.False(l.x2 > p.X + 1 && l.x1 < p.X + w - 1 && l.y2 > p.Y - 3 && l.y1 < p.Y + h + 3, $"the line from {l.From} runs behind {id}");
            foreach (var m in lines.Where(m => string.CompareOrdinal(m.From, l.From) > 0))
            {
                bool flat = l.y1 == l.y2 && m.y1 == m.y2 && Math.Abs(l.y1 - m.y1) < 4 && Math.Min(l.x2, m.x2) - Math.Max(l.x1, m.x1) > 1;
                bool steep = l.x1 == l.x2 && m.x1 == m.x2 && Math.Abs(l.x1 - m.x1) < 4 && Math.Min(l.y2, m.y2) - Math.Max(l.y1, m.y1) > 1;
                Assert.False(flat || steep, $"the lines from {l.From} and {m.From} overlap at {l.x1:0},{l.y1:0}");
            }
        }
        foreach (var t in R.Techs.Values) foreach (var r in plan.DrawnParents(t.Id)) Assert.True(plan.PathOf(r, t.Id).Length >= 2);
    }

    /// <summary>Nothing may need goods that can only be made with later technology than everything it is meant to be used with.</summary>
    [Fact]
    public void Production_chains_can_be_completed_with_all_map_resources()
    {
        var have = R.Resources.Values.Where(r => r.Kind != ResourceKind.Manufactured).Select(r => r.Id).ToHashSet();
        for (bool more = true; more;)
        {
            more = false;
            foreach (var b in R.Buildings.Values.Where(b => b.All.All(have.Contains) && (b.Any.Length == 0 || b.Any.Any(have.Contains))))
                foreach (var p in b.Provides) more |= have.Add(p);
        }
        Assert.Empty(R.Resources.Keys.Except(have));
    }
}

public class GameTests
{
    static Game NewGame(int seed = 7, bool human = true, string map = "Pangaea", int opponents = 3) =>
        Game.New(new GameSettings { Seed = seed, Width = 48, Height = 32, MapType = map, Opponents = opponents, HumanPlayer = human });

    /// <summary>A human player with a capital, surrounded by nobody.</summary>
    static (Game g, Player p, City c) Settled(int seed = 7)
    {
        var g = NewGame(seed);
        foreach (var wild in g.UnitsOf(g.Wild).ToList()) g.Remove(wild);
        var c = g.FoundCity(g.UnitsOf(g.Human).First(u => u.DefId == "band"));
        Assert.NotNull(c);
        return (g, g.Human, c!);
    }

    static void Learn(Game g, Player p, params string[] techs)
    {
        void Visit(string t) { foreach (var r in g.R.Techs[t].Requires.Concat(g.R.Techs[t].AnyOf.Take(1))) Visit(r); g.GrantTech(p, t); }
        foreach (var t in techs) Visit(t);
    }

    static Tile OwnTile(Game g, City c, Func<Tile, bool>? where = null) =>
        g.Map.Neighbors(g.TileOf(c)).First(t => !t.IsWater && t.Passable && (where == null || where(t)));

    [Theory]
    [InlineData("Pangaea")]
    [InlineData("Continents")]
    [InlineData("Islands")]
    public void Maps_have_valid_starts_and_every_resource(string type)
    {
        for (int seed = 1; seed <= 5; seed++)
        {
            var g = Game.New(new GameSettings { Seed = seed, MapType = type });
            foreach (var p in g.Civs)
            {
                var band = g.UnitsOf(p).Single(u => u.DefId == "band");
                Assert.Null(g.WhyNotFound(band));
                Assert.Contains(g.Map.CityRadius(band.X, band.Y), t => t.Resource is "flint" or "obsidian");
            }
            var missing = g.R.Resources.Values.Where(r => r.On.Length > 0 && g.Map.Tiles.All(t => t.Resource != r.Id)).Select(r => r.Id).ToList();
            Assert.True(missing.Count <= 3, $"{type} {seed}: {string.Join(", ", missing)}");
        }
    }

    [Fact]
    public void Mechanics_stay_locked_until_researched()
    {
        var (g, p, c) = Settled();
        Assert.Equal(0, g.Stats(c).Culture);
        Assert.False(g.Adopt(p, ["chiefdom_civic"]));
        Assert.Equal(6, g.Stats(c).MaxPop + 2);                         // a camp without shelters holds four
        Learn(g, p, "oral_tradition");
        Assert.True(g.Stats(c).Culture > 0);
        Learn(g, p, "chiefdom");
        Assert.True(g.Adopt(p, ["chiefdom_civic"]));
        Assert.Equal("chiefdom_civic", p.Civics["Government"]);
        int camp = g.Stats(c).MaxPop;
        Learn(g, p, "pottery", "agriculture");
        Assert.InRange(g.Stats(c).MaxPop, camp + 5, 30);                // the limit rises step by step...
        Learn(g, p, "mudbrick");
        Assert.Equal(99, g.Stats(c).MaxPop);                            // ...and is gone once there are towns
    }

    [Fact]
    public void Resources_flow_from_tile_to_workshop_to_unit()
    {
        var (g, p, c) = Settled();
        Learn(g, p, "stone_knapping", "spear_making");
        foreach (var t in g.Map.Tiles) t.Resource = null;
        g.Invalidate();
        Assert.StartsWith("Needs", g.WhyNotBuild(c, "b:knappers_site"));
        Assert.StartsWith("Needs", g.WhyNotBuild(c, "u:stone_spearman"));

        var tile = OwnTile(g, c);
        tile.Resource = "stone"; tile.Improvement = null; g.Invalidate();
        Assert.False(g.Of(p).HasResource("stone"));                     // not connected yet
        tile.Improvement = "stone_pit"; g.Invalidate();
        Assert.True(g.CanBuild(c, "b:knappers_site"));

        c.Buildings.Add("knappers_site"); g.Invalidate();
        Assert.True(g.Of(p).HasResource("stone_tools"));
        Assert.True(g.CanBuild(c, "u:stone_spearman"));

        tile.Improvement = null; g.Invalidate();                        // the pit is pillaged: the workshop falls idle
        Assert.False(g.Of(p).HasResource("stone_tools"));
        Assert.Contains("knappers_site", g.Stats(c).Idle);
    }

    [Fact]
    public void Tile_bonuses_only_count_on_matching_worked_tiles()
    {
        var (g, p, c) = Settled();
        Learn(g, p, "persistence_hunting");
        foreach (var t in g.Map.Tiles) t.Resource = null;
        var tile = OwnTile(g, c); var other = g.Map.Neighbors(g.TileOf(c)).First(t => t != tile && t.Passable);
        tile.Resource = "deer"; g.Invalidate();
        var before = g.TileYield(c, tile); var plain = g.TileYield(c, other);
        c.Locked.Clear(); c.Locked.Add(g.Map.Index(tile)); g.Invalidate();
        double food = g.Stats(c).Food;

        c.Buildings.Add("hunters_lodge"); g.Invalidate();
        Assert.Equal(before + new Yield(1, 0, 0), g.TileYield(c, tile));
        Assert.Equal(plain, g.TileYield(c, other));
        Assert.Contains(g.Map.Index(tile), c.Worked);
        Assert.True(g.Stats(c).Food > food);
        Assert.Equal(1, g.TilesFor(c, g.R.Buildings["hunters_lodge"].Tiles[0]));
    }

    [Fact]
    public void Cooking_pit_turns_meat_into_health_everywhere()
    {
        var (g, p, c) = Settled();
        Learn(g, p, "cooking");
        foreach (var t in g.Map.Tiles) t.Resource = null;
        c.Buildings.Add("hearth"); g.Invalidate();
        Assert.StartsWith("Needs", g.WhyNotBuild(c, "b:cooking_pit"));
        var tile = OwnTile(g, c); tile.Resource = "deer"; tile.Improvement = "hunting_camp"; g.Invalidate();
        Assert.True(g.CanBuild(c, "b:cooking_pit"));
        int health = g.Stats(c).Health;
        c.Buildings.Add("cooking_pit"); g.Invalidate();
        Assert.True(g.Of(p).HasResource("cooked_meat"));
        Assert.Equal(health + 1, g.Stats(c).Health);
    }

    [Fact]
    public void Only_one_building_of_a_group_fits_in_a_city()
    {
        var (g, p, c) = Settled();
        Learn(g, p, "proto_language", "oral_tradition");
        c.Buildings.Add("talking_stone"); g.Invalidate();
        Assert.Equal("talking_stone", g.Rival(c, g.R.Buildings["story_circle"])!.Id);
        c.Queue.Clear();
        Assert.True(g.Enqueue(c, "b:story_circle"));
        c.Production = g.ItemCost("b:story_circle");
        g.EndTurn();
        Assert.Contains("story_circle", c.Buildings);
        Assert.DoesNotContain("talking_stone", c.Buildings);
        Assert.True(g.Enqueue(c, "b:talking_stone"));                   // changing one's mind is allowed, at full price
    }

    [Fact]
    public void A_building_that_others_depend_on_cannot_be_replaced_and_alternatives_cannot_both_be_queued()
    {
        var (g, p, c) = Settled();
        Learn(g, p, "shamanism", "ritual_burial");
        c.Queue.Clear();
        Assert.True(g.Enqueue(c, "b:spirit_totem"));
        Assert.False(g.Enqueue(c, "b:burial_ground"));
        c.Queue.Clear(); c.Buildings.Add("spirit_totem"); g.Invalidate();
        Assert.True(g.CanBuild(c, "b:burial_ground"));
        c.Buildings.Add("shamans_lodge"); g.Invalidate();
        Assert.Contains("depends on", g.WhyNotBuild(c, "b:burial_ground"));
    }

    /// <summary>Every group must be a real choice, and workshops must not slip back into plain "always build" bonuses.</summary>
    [Fact]
    public void Buildings_offer_choices()
    {
        foreach (var group in Rules.Default.Buildings.Values.Where(b => b.Group != null).GroupBy(b => b.Group)) Assert.True(group.Count() > 1, group.Key);
        foreach (var b in Rules.Default.Buildings.Values.Where(b => b.Provides.Length > 0))
            foreach (var fx in new[] { Fx.Food, Fx.Production, Fx.Commerce, Fx.Science, Fx.Gold, Fx.Culture }) Assert.True(b.Effects.Get(fx) == 0, $"{b.Id}: {fx}");
    }

    [Fact]
    public void Deep_chain_bronze_needs_copper_tin_and_charcoal()
    {
        var (g, p, c) = Settled();
        Learn(g, p, "bronze_working");
        foreach (var t in g.Map.Tiles) t.Resource = null;
        var spots = g.Map.Neighbors(g.TileOf(c)).Where(t => t.Passable).Take(2).ToList();
        spots[0].Resource = "copper"; spots[1].Resource = "tin";
        foreach (var s in spots) s.Improvement = "mine";
        c.Buildings.Add("bronze_foundry"); g.Invalidate();
        Assert.False(g.Of(p).HasResource("bronze"));
        c.Buildings.Add("charcoal_kiln"); g.Invalidate();
        Assert.True(g.Of(p).HasResource("bronze"));
    }

    [Fact]
    public void Hunting_feeds_the_nearest_settlement_only_once_known()
    {
        var (g, p, c) = Settled();
        double Hunt()
        {
            var t = g.Map.Neighbors(g.TileOf(c)).First(x => !x.IsWater && x.Passable && g.UnitsAt(x.X, x.Y).Count == 0);
            var hunter = g.Spawn("iron_swordsman", p.Id, c.X, c.Y);
            g.Spawn("a_mouflon", g.Wild.Id, t.X, t.Y).Hp = 1;
            double before = c.Food;
            Assert.Equal(MoveResult.Fought, g.TryMove(hunter, t));
            g.Remove(hunter);
            return c.Food - before;
        }
        Assert.Equal(0, Hunt());
        Learn(g, p, "persistence_hunting");
        Assert.True(Hunt() > 0);
    }

    [Fact]
    public void Captured_animals_become_a_herd()
    {
        var (g, p, c) = Settled();
        var t = OwnTile(g, c);
        t.Resource = null; t.Terrain = Terrain.Plains; t.Elevation = Elevation.Flat; t.Feature = Feature.None;
        var captive = g.Spawn("captive_animal", p.Id, t.X, t.Y);
        captive.Carries = "horse";
        Assert.True(g.ReleaseHerd(captive));
        Assert.Equal("horse", t.Resource);
    }

    [Fact]
    public void Workers_build_improvements_and_clear_forest()
    {
        var (g, p, c) = Settled();
        Learn(g, p, "agriculture");
        var t = OwnTile(g, c);
        t.Resource = null; t.Terrain = Terrain.Grassland; t.Elevation = Elevation.Flat; t.Feature = Feature.Forest;
        var w = g.Spawn("gatherer", p.Id, t.X, t.Y);
        Assert.True(g.StartWork(w, "farm"));
        for (int i = 0; i < 12; i++) g.EndTurn();
        Assert.Equal("farm", t.Improvement);
        Assert.Equal(Feature.None, t.Feature);
        Assert.Equal(Order.None, w.Order);
    }

    [Fact]
    public void Displayed_odds_match_actual_combat()
    {
        var (g, p, c) = Settled();
        var at = OwnTile(g, c);
        at.Terrain = Terrain.Plains; at.Elevation = Elevation.Flat; at.Feature = Feature.None;
        foreach (var (attacker, defender) in new[] { ("stone_spearman", "r_neanderthal"), ("archer", "r_raider"), ("clubman", "a_wolf") })
        {
            double predicted = 0; int wins = 0; const int n = 3000;
            for (int i = 0; i < n; i++)
            {
                foreach (var u in g.UnitsAt(at.X, at.Y).ToList()) g.Remove(u);
                var a = g.Spawn(attacker, p.Id, c.X, c.Y);
                var d = g.Spawn(defender, g.Wild.Id, at.X, at.Y);
                predicted = g.Preview(a, d, at).WinChance;
                g.TryMove(a, at);
                if (g.FindUnit(a.Id) != null) { wins++; g.Remove(a); }
            }
            Assert.InRange(wins / (double)n, predicted - 0.035, predicted + 0.035);
        }
    }

    [Fact]
    public void Settlement_limit_and_distance_are_enforced()
    {
        var (g, p, c) = Settled();
        var near = OwnTile(g, c);
        Assert.Equal("Too close to another settlement", g.WhyNotFound(g.Spawn("band", p.Id, near.X, near.Y)));
        var far = g.Map.Tiles.Where(t => !t.IsWater && t.Passable && t.Owner < 0 && g.S.Cities.All(o => Map.Dist(o.X, o.Y, t.X, t.Y) >= 3)).ToList();
        Assert.NotNull(g.FoundCity(g.Spawn("band", p.Id, far[0].X, far[0].Y)));
        var last = far.First(t => g.S.Cities.All(o => Map.Dist(o.X, o.Y, t.X, t.Y) >= 3));
        Assert.StartsWith("Settlement limit", g.WhyNotFound(g.Spawn("band", p.Id, last.X, last.Y)));
        Learn(g, p, "tribalism");
        Assert.Null(g.WhyNotFound(g.UnitsOf(p).Last()));
    }

    [Fact]
    public void Research_queue_includes_prerequisites_and_overflow_is_kept()
    {
        var (g, p, _) = Settled();
        g.SetResearch(p, "spear_making");
        Assert.Equal("persistence_hunting", p.Researching);
        Assert.Equal(3, p.ResearchQueue.Count);
        p.Progress["persistence_hunting"] = 1000;
        g.EndTurn();
        Assert.Contains("persistence_hunting", p.Techs);
        Assert.Equal("stone_knapping", p.Researching);
        Assert.True(p.Progress["@saved"] > 0);
    }

    [Fact]
    public void Alternatives_open_a_technology_and_plans_take_the_cheapest_way()
    {
        var (g, p, _) = Settled();
        Learn(g, p, "animal_taming", "pottery", "tribalism");
        Assert.False(g.CanResearch(p, "animal_husbandry"));              // needs dogs or seeds as well
        Assert.False(g.CanResearch(p, "mudbrick"));
        g.SetResearch(p, "animal_husbandry");
        Assert.Equal(["dog_domestication", "animal_husbandry"], p.ResearchQueue);
        Learn(g, p, "dog_domestication");
        Assert.True(g.CanResearch(p, "animal_husbandry"));
        g.GrantTech(p, "animal_husbandry");
        Assert.True(g.CanResearch(p, "mudbrick"));                       // herders build towns without farming
        Assert.DoesNotContain("agriculture", p.Techs);

        var (g2, p2, _) = Settled();
        g2.SetResearch(p2, "classical_dawn");
        var known = new HashSet<string>(p2.Techs);
        foreach (var t in p2.ResearchQueue.Select(t => g2.R.Techs[t]))
        {
            Assert.True(t.Requires.All(known.Contains) && (t.AnyOf.Length == 0 || t.AnyOf.Any(known.Contains)), t.Id);
            known.Add(t.Id);
        }
        Assert.Contains("classical_dawn", known);
    }

    /// <summary>Unrest begins while camps are small, so that no people wakes up to a mutiny it could not prevent.</summary>
    [Fact]
    public void Unrest_starts_before_settlements_can_outgrow_it()
    {
        var (g, p, c) = Settled();
        Learn(g, p, "tribalism");
        Assert.True(g.Has(p, Mechanic.Happiness));
        c.Pop = g.Stats(c).MaxPop; g.Invalidate();
        Assert.Equal(0, g.Stats(c).Angry);
        Assert.Contains("tribalism", g.R.Techs["mudbrick"].Requires);    // the size limit never goes before unrest has begun
    }

    [Fact]
    public void Old_saves_with_sedentary_lifestyle_still_load()
    {
        var (g, p, c) = Settled();
        p.Techs.Add("sedentary_lifestyle"); p.ResearchQueue = ["sedentary_lifestyle"]; p.Researching = "sedentary_lifestyle"; p.Progress["sedentary_lifestyle"] = 5;
        var old = Game.FromJson(g.ToJson());
        Assert.DoesNotContain("sedentary_lifestyle", old.ToJson());
        Assert.Equal(99, old.Stats(old.Capital(old.Human)!).MaxPop);
        old.EndTurn();
    }

    [Fact]
    public void Trading_moves_a_resource_between_players()
    {
        var (g, p, c) = Settled();
        var o = g.Civs.First(x => x != p);
        g.FoundCity(g.UnitsOf(o).First(u => u.DefId == "band"));
        Learn(g, p, "barter"); Learn(g, o, "barter");
        p.Met.Add(o.Id); o.Met.Add(p.Id);
        foreach (var t in g.Map.Tiles) t.Resource = null;
        g.TileOf(c).Resource = "deer"; g.Invalidate();
        var deal = new Deal { A = p.Id, B = o.Id, FromA = "deer" };
        Assert.True(g.AcceptsDeal(deal));
        Assert.True(g.SignDeal(deal));
        Assert.False(g.Of(p).HasResource("deer"));
        Assert.True(g.Of(o).HasResource("deer"));
        Assert.False(g.AcceptsDeal(new Deal { A = p.Id, B = o.Id, FromB = "deer" }));   // the AI gives nothing away
        Learn(g, p, "tribal_warfare");
        Assert.True(g.DeclareWar(p, o));
        Assert.Empty(g.S.Deals);
    }

    [Fact]
    public void Cities_can_be_captured_and_a_player_eliminated()
    {
        var (g, p, _) = Settled();
        var o = g.Civs.First(x => x != p);
        var city = g.FoundCity(g.UnitsOf(o).First(u => u.DefId == "band"))!;
        city.Pop = 4;
        foreach (var u in g.UnitsOf(o).ToList()) g.Remove(u);
        Learn(g, p, "tribal_warfare");
        p.Met.Add(o.Id); o.Met.Add(p.Id);
        Assert.True(g.DeclareWar(p, o));
        var side = g.Map.Neighbors(g.TileOf(city)).First(t => !t.IsWater && t.Passable);
        Assert.Equal(MoveResult.Moved, g.TryMove(g.Spawn("tribal_warrior", p.Id, side.X, side.Y), g.TileOf(city)));
        Assert.Equal(p.Id, city.Owner);
        Assert.Equal(3, city.Pop);
        Assert.False(o.Alive);
    }

    [Fact]
    public void Ships_carry_land_units()
    {
        var (g, p, _) = Settled();
        var sea = g.Map.Tiles.First(t => t.Terrain == Terrain.Coast && g.Map.Neighbors(t).Any(n => n.Terrain == Terrain.Coast) && g.Map.Neighbors(t).Any(n => !n.IsWater && n.Passable && n.Owner < 0));
        var shore = g.Map.Neighbors(sea).First(n => !n.IsWater && n.Passable && n.Owner < 0);
        var man = g.Spawn("clubman", p.Id, shore.X, shore.Y);
        Assert.Equal(MoveResult.Blocked, g.TryMove(man, sea));
        var raft = g.Spawn("raft", p.Id, sea.X, sea.Y);
        Assert.Equal(MoveResult.Moved, g.TryMove(man, sea));
        Assert.Equal(raft.Id, man.Cargo);
        var next = g.Map.Neighbors(sea).First(n => n.Terrain == Terrain.Coast);
        Assert.Equal(MoveResult.Moved, g.TryMove(raft, next));
        Assert.Equal((next.X, next.Y), (man.X, man.Y));
    }

    [Fact]
    public void Save_and_load_continue_identically()
    {
        var a = NewGame(human: false);
        for (int i = 0; i < 60; i++) a.EndTurn();
        var b = Game.FromJson(a.ToJson());
        Assert.Equal(a.ToJson(), b.ToJson());
        for (int i = 0; i < 25; i++) { a.EndTurn(); b.EndTurn(); }
        Assert.Equal(a.ToJson(), b.ToJson());
    }

    /// <summary>Plays a whole game and checks after every turn that the world still makes sense.</summary>
    [Theory]
    [InlineData(3, "Pangaea")]
    [InlineData(4, "Islands")]
    public void Full_ai_game_keeps_its_invariants(int seed, string map)
    {
        var g = NewGame(seed, human: false, map: map);
        for (int turn = 0; turn < 260 && !g.IsOver; turn++)
        {
            g.EndTurn();
            foreach (var u in g.S.Units)
            {
                Assert.Contains(u, g.UnitsAt(u.X, u.Y));
                Assert.InRange(u.Hp, 1, 100);
                var t = g.TileOf(u);
                Assert.True(t.Passable);
                if (g.D(u).Domain == Domain.Land) Assert.True(!t.IsWater || u.Cargo >= 0);
                Assert.True(u.Cargo < 0 || g.FindUnit(u.Cargo) is { } ship && ship.X == u.X && ship.Y == u.Y);
            }
            foreach (var c in g.S.Cities)
            {
                Assert.True(c.Pop >= 1 && c.Food >= 0 && c.Production >= 0);
                Assert.Equal(c.Owner, g.TileOf(c).Owner);
                Assert.Equal(c.Id, g.TileOf(c).CityId);
            }
            var worked = g.S.Cities.SelectMany(c => { g.Stats(c); return c.Worked; }).ToList();
            Assert.Equal(worked.Count, worked.Distinct().Count());
            foreach (var p in g.Civs.Where(p => p.Alive && g.CitiesOf(p).Any())) Assert.Contains("palace", g.Capital(p)!.Buildings);
        }
        Assert.True(g.Civs.Where(p => p.Alive).Max(p => p.Techs.Count) > 70);
    }
}

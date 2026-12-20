// Plays complete AI-only games and prints statistics. Usage: Civ2.Sim [games] [turns] [detail]
using System.Collections.Concurrent;
using System.Diagnostics;
using Civ2.Core;

Console.OutputEncoding = System.Text.Encoding.UTF8;
int games = args.Length > 0 ? int.Parse(args[0]) : 4, turns = args.Length > 1 ? int.Parse(args[1]) : 400;
bool detail = args.Contains("detail");
string[] maps = ["Continents", "Pangaea", "Islands"];
var output = new ConcurrentDictionary<int, string>();
var built = new ConcurrentDictionary<string, int>();
var standing = new ConcurrentDictionary<string, int>();   // buildings per city at the end
Rules.Default.ToString();

Parallel.For(0, games, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) }, i =>
{
    var w = new StringWriter();
    var clock = Stopwatch.StartNew();
    var g = Game.New(new GameSettings { Seed = i + 1, MapType = maps[i % 3], HumanPlayer = false, CivId = Rules.Default.Civs.Keys.ElementAt(i % Rules.Default.Civs.Count), TurnLimit = turns });
    var seen = new HashSet<string>();
    int ancient = -1, towns = -1, bronze = -1, dawn = -1, wars = 0;
    w.WriteLine($"── game {i + 1} ({g.S.Settings.MapType}) ──");
    for (int t = 0; t < turns && !g.IsOver; t++)
    {
        int before = g.Civs.Sum(p => p.AtWar.Count);
        g.EndTurn();
        wars += Math.Max(0, g.Civs.Sum(p => p.AtWar.Count) - before) / 2;
        if (ancient < 0 && g.Civs.Any(p => g.EraOf(p) == Era.Ancient)) ancient = t;
        if (towns < 0 && g.Civs.Any(p => p.Techs.Contains("mudbrick"))) towns = t;
        if (bronze < 0 && g.Civs.Any(p => p.Techs.Contains("bronze_working"))) bronze = t;
        if (dawn < 0 && g.Civs.Any(p => p.Techs.Contains("classical_dawn"))) dawn = t;
        foreach (var c in g.S.Cities) foreach (var b in c.Buildings) seen.Add("b:" + b);
        foreach (var u in g.S.Units) seen.Add("u:" + u.DefId);
        foreach (var p in g.Civs) foreach (var (r, n) in g.Of(p).Resources) if (n > 0) seen.Add("r:" + r);
        foreach (var p in g.Civs) foreach (var c in p.Civics.Values) seen.Add("c:" + c);
        if (t % 50 == 49)
        {
            var alive = g.Civs.Where(p => p.Alive).ToList();
            w.WriteLine($"  t{t + 1,3} alive {alive.Count} techs {alive.Min(p => p.Techs.Count)}-{alive.Max(p => p.Techs.Count)} cities {alive.Average(p => g.CitiesOf(p).Count()):0.0} pop {alive.Average(p => g.CitiesOf(p).Sum(c => c.Pop)):0.0} maxcity {g.S.Cities.Max(c => c.Pop)} units {alive.Average(p => g.UnitsOf(p).Count()):0.0} " +
                $"sci {alive.Average(g.SciencePerTurn):0.0} gold {alive.Average(p => p.Gold):0} (+{alive.Average(g.GoldPerTurn):0.0}) res {alive.Average(p => g.Of(p).Resources.Count(r => r.Value > 0)):0.0} bld {alive.Average(p => g.CitiesOf(p).Sum(c => c.Buildings.Count)):0} wonders {g.S.WondersBuilt.Count} deals {g.S.Deals.Count} wars {wars} animals {g.UnitsOf(g.Wild).Count()}");
        }
    }
    w.WriteLine($"  ancient t{ancient}, towns t{towns}, bronze t{bronze}, classical t{dawn}; winner {(g.IsOver ? g.NameOf(g.S.Winner) + " by " + g.S.Victory : "-")}; {clock.Elapsed.TotalSeconds:0.0}s");
    if (detail) foreach (var p in g.Civs)
        w.WriteLine($"    {g.Civ(p).Name,-12} score {(p.Alive ? g.Score(p) : 0)} techs {p.Techs.Count} hunted {p.AnimalsHunted} kills {p.Kills} great {p.GreatPeople} cities {string.Join(", ", g.CitiesOf(p).Select(c => $"{c.Name}:{c.Pop}"))}");
    foreach (var c in g.S.Cities) foreach (var b in c.Buildings) standing.AddOrUpdate(b, 1, (_, n) => n + 1);
    foreach (var s in seen) built.AddOrUpdate(s, 1, (_, n) => n + 1);
    output[i] = w.ToString();
});

foreach (var (_, text) in output.OrderBy(o => o.Key)) Console.Write(text);
void Unseen(string prefix, string label, IEnumerable<string> ids) => Console.WriteLine($"never seen {label}: {string.Join(", ", ids.Where(x => !built.ContainsKey(prefix + x)))}");
var R = Rules.Default;
Console.WriteLine($"content: {R.Techs.Count} techs, {R.Resources.Count} resources ({R.Resources.Values.Count(r => r.Kind == ResourceKind.Manufactured)} manufactured), {R.Buildings.Count} buildings ({R.Buildings.Values.Count(b => b.Kind == BuildingKind.World)} wonders), {R.Units.Count} units, {R.Civics.Count} civics, {R.Improvements.Count} improvements");
foreach (var group in R.Buildings.Values.Where(b => b.Group != null).GroupBy(b => b.Group))
    Console.WriteLine($"choice {group.Key}: {string.Join(", ", group.Select(b => $"{b.Name} {standing.GetValueOrDefault(b.Id)}"))}");
Unseen("b:", "buildings", R.Buildings.Keys);
Unseen("u:", "units", R.Units.Keys);
Unseen("r:", "resources", R.Resources.Keys);
Unseen("c:", "civics", R.Civics.Keys);

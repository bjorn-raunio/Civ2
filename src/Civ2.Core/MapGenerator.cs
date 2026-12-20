namespace Civ2.Core;

/// <summary>Builds a world: heights, climate, rivers, resources and starting positions.</summary>
public class MapGenerator(GameSettings settings, Rules rules)
{
    readonly Random _rnd = new(settings.Seed);
    int W => settings.Width;
    int H => settings.Height;

    public Map Map { get; } = new();
    double[] _height = [];

    public (Map map, List<(int x, int y)> starts) Generate(int players)
    {
        Map.Width = W; Map.Height = H;
        Map.Tiles = new Tile[W * H];
        for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) Map.Tiles[y * W + x] = new Tile { X = x, Y = y };
        MakeLand();
        MakeClimate();
        MakeRivers();
        PlaceResources();
        var starts = FindStarts(players);
        foreach (var s in starts) EnrichStart(s.x, s.y);
        return (Map, starts);
    }

    // ── noise ──
    Func<double, double, double> Noise(int octaves, double scale)
    {
        int seed = _rnd.Next();
        double Lattice(int x, int y, int o)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263 + seed * 69069 + o * 1274126177);
                h = (h ^ (h >> 13)) * 1274126177;
                h ^= h >> 16;
                return h / (double)uint.MaxValue;
            }
        }
        double Value(double x, double y, int o)
        {
            int xi = (int)Math.Floor(x), yi = (int)Math.Floor(y);
            double fx = x - xi, fy = y - yi;
            fx = fx * fx * (3 - 2 * fx); fy = fy * fy * (3 - 2 * fy);
            double a = Lattice(xi, yi, o) * (1 - fx) + Lattice(xi + 1, yi, o) * fx;
            double b = Lattice(xi, yi + 1, o) * (1 - fx) + Lattice(xi + 1, yi + 1, o) * fx;
            return a * (1 - fy) + b * fy;
        }
        return (x, y) =>
        {
            double sum = 0, amp = 1, total = 0, f = 1 / scale;
            for (int o = 0; o < octaves; o++) { sum += Value(x * f, y * f, o) * amp; total += amp; amp *= 0.5; f *= 2; }
            return sum / total;
        };
    }

    static double Percentile(IEnumerable<double> values, double p)
    {
        var a = values.Order().ToArray();
        return a[Math.Clamp((int)(a.Length * p), 0, a.Length - 1)];
    }

    void MakeLand()
    {
        var (scale, landShare) = settings.MapType switch { "Pangaea" => (16.0, 0.42), "Islands" => (7.0, 0.32), _ => (11.0, 0.40) };
        var n = Noise(5, scale);
        _height = new double[W * H];
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                double nx = 2.0 * x / (W - 1) - 1, ny = 2.0 * y / (H - 1) - 1;
                double h = n(x, y);
                double edge = Math.Max(Math.Abs(nx), Math.Abs(ny));
                h -= Math.Pow(edge, 6) * 0.6;                                         // water around the rim
                if (settings.MapType == "Pangaea") h -= (nx * nx + ny * ny) * 0.28;
                if (settings.MapType == "Continents") h -= Math.Exp(-Math.Pow((nx + 0.08 * Math.Sin(ny * 4)) / 0.13, 2)) * 0.22;
                _height[y * W + x] = h;
            }
        double sea = Percentile(_height, 1 - landShare);
        var rough = Noise(4, 5);
        var roughness = Map.Tiles.Select(t => rough(t.X, t.Y) + 0.35 * (_height[Map.Index(t)] - sea)).ToArray();
        var land = Map.Tiles.Where(t => _height[Map.Index(t)] >= sea).ToList();
        double hill = Percentile(land.Select(t => roughness[Map.Index(t)]), 0.68), mountain = Percentile(land.Select(t => roughness[Map.Index(t)]), 0.95);
        foreach (var t in Map.Tiles)
        {
            int i = Map.Index(t);
            if (_height[i] < sea) { t.Terrain = Terrain.Ocean; continue; }
            t.Terrain = Terrain.Grassland;
            t.Elevation = roughness[i] >= mountain ? Elevation.Mountain : roughness[i] >= hill ? Elevation.Hills : Elevation.Flat;
        }
        foreach (var t in Map.Tiles)
            if (t.Terrain == Terrain.Ocean && Map.Neighbors(t).Any(n2 => !n2.IsWater)) t.Terrain = Terrain.Coast;
    }

    void MakeClimate()
    {
        var wet = Noise(4, 9); var warm = Noise(3, 10); var veg = Noise(3, 4);
        var moist = new double[W * H];
        foreach (var t in Map.Tiles)
        {
            double lat = Math.Abs(2.0 * t.Y / (H - 1) - 1);
            double belt = Math.Exp(-Math.Pow((lat - 0.38) / 0.14, 2)) * 0.16;          // dry subtropics
            moist[Map.Index(t)] = wet(t.X, t.Y) - belt + (lat < 0.18 ? 0.1 : 0);
        }
        var land = Map.Tiles.Where(t => !t.IsWater).ToList();
        double Cut(double p) => Percentile(land.Select(t => moist[Map.Index(t)]), p);
        double desert = Cut(0.16), plains = Cut(0.52), marsh = Cut(0.93);
        foreach (var t in land)
        {
            double lat = Math.Abs(2.0 * t.Y / (H - 1) - 1), m = moist[Map.Index(t)];
            double temp = 1 - lat + (warm(t.X, t.Y) - 0.5) * 0.35;
            t.Terrain = temp < 0.13 ? Terrain.Snow : temp < 0.27 ? Terrain.Tundra
                : m < desert && temp > 0.42 ? Terrain.Desert : m < plains ? Terrain.Plains
                : m > marsh && t.Elevation == Elevation.Flat ? Terrain.Marsh : Terrain.Grassland;
            if (t.Elevation == Elevation.Mountain) continue;
            double v = veg(t.X, t.Y) + (m - 0.5) * 0.5;
            if (t.Terrain == Terrain.Grassland && temp > 0.78 && v > 0.44) t.Feature = Feature.Jungle;
            else if (t.Terrain is Terrain.Grassland or Terrain.Plains or Terrain.Tundra && v > 0.5) t.Feature = Feature.Forest;
            else if (t.Terrain == Terrain.Desert && t.Elevation == Elevation.Flat && _rnd.NextDouble() < 0.06) t.Feature = Feature.Oasis;
        }
    }

    void MakeRivers()
    {
        // Dijkstra from the sea over height gives every land tile a downhill route to the coast.
        var cost = new double[W * H]; Array.Fill(cost, double.MaxValue);
        var down = new int[W * H]; Array.Fill(down, -1);
        var q = new PriorityQueue<Tile, double>();
        foreach (var t in Map.Tiles.Where(t => t.IsWater)) { cost[Map.Index(t)] = 0; q.Enqueue(t, 0); }
        while (q.TryDequeue(out var t, out double c))
        {
            if (c > cost[Map.Index(t)]) continue;
            for (int d = 0; d < 8; d++)
            {
                var (dx, dy) = Map.Dirs[d];
                if (!Map.In(t.X + dx, t.Y + dy)) continue;
                var n = Map[t.X + dx, t.Y + dy];
                if (n.IsWater) continue;
                double nc = c + 1 + _height[Map.Index(n)] * 3 + (n.Elevation == Elevation.Flat ? 0 : 2) + (dx != 0 && dy != 0 ? 0.6 : 0);
                if (nc >= cost[Map.Index(n)]) continue;
                cost[Map.Index(n)] = nc; down[Map.Index(n)] = (d + 4) % 8; q.Enqueue(n, nc);
            }
        }
        var land = Map.Tiles.Where(t => !t.IsWater).ToList();
        var sources = land.Where(t => t.Elevation != Elevation.Flat && cost[Map.Index(t)] > 7).OrderBy(_ => _rnd.Next()).ToList();
        int wanted = Math.Max(3, land.Count / 45);
        foreach (var s in sources)
        {
            if (wanted == 0) break;
            if (Map.Around(s.X, s.Y, 2).Any(t => t.River)) continue;
            wanted--;
            for (var t = s; !t.IsWater && !t.River;)
            {
                t.River = true; t.RiverTo = down[Map.Index(t)];
                if (t.Elevation == Elevation.Flat && t.Feature == Feature.None && (t.Terrain == Terrain.Desert || t.Terrain == Terrain.Grassland && _rnd.NextDouble() < 0.2))
                    t.Feature = Feature.Floodplain;
                var (dx, dy) = Map.Dirs[t.RiverTo];
                t = Map[t.X + dx, t.Y + dy];
            }
        }
    }

    void PlaceResources()
    {
        var spawnable = rules.Resources.Values.Where(r => r.On.Length > 0).ToList();
        foreach (var t in Map.Tiles.OrderBy(_ => _rnd.Next()))
        {
            if (!t.Passable) continue;
            if (_rnd.NextDouble() > (t.IsWater ? 0.20 : 0.24)) continue;
            PlaceAny(t, spawnable);
        }
        // Every resource should exist somewhere if the terrain allows it at all.
        foreach (var r in spawnable)
        {
            int have = Map.Tiles.Count(t => t.Resource == r.Id);
            int want = Math.Max(2, settings.Opponents / 2 + 1);
            foreach (var t in Map.Tiles.Where(t => t.Resource == null && MapTokens.AnyStrict(t, r.On)).OrderBy(_ => _rnd.Next()).Take(Math.Max(0, want - have)).ToList())
                t.Resource = r.Id;
        }
    }

    void PlaceAny(Tile t, List<ResourceDef> from)
    {
        var options = from.Where(r => MapTokens.AnyStrict(t, r.On)).ToList();
        int total = options.Sum(r => r.Freq);
        if (total == 0) return;
        int roll = _rnd.Next(total);
        foreach (var r in options) if ((roll -= r.Freq) < 0) { t.Resource = r.Id; return; }
    }

    static double StartValue(Map map, Tile c)
    {
        double v = 0;
        foreach (var t in map.CityRadius(c.X, c.Y))
        {
            if (!t.Passable) { v -= 0.5; continue; }
            v += t.Terrain switch { Terrain.Grassland => 2, Terrain.Plains => 1.8, Terrain.Coast => 1, Terrain.Marsh => 0.5, Terrain.Tundra => 0.3, _ => -0.6 };
            if (t.Resource != null) v += 1.2;
            if (t.River) v += 0.6;
            if (t.Feature is Feature.Forest or Feature.Floodplain) v += 0.6;
            if (t.Feature == Feature.Jungle) v -= 0.4;
            if (t.Elevation == Elevation.Hills) v += 0.3;
        }
        return v;
    }

    List<(int x, int y)> FindStarts(int players)
    {
        // Label landmasses so nobody starts on a tiny rock.
        var mass = new Dictionary<Tile, int>(); var sizes = new List<int>();
        foreach (var t in Map.Tiles.Where(t => !t.IsWater && t.Passable))
        {
            if (mass.ContainsKey(t)) continue;
            var q = new Queue<Tile>(); q.Enqueue(t); mass[t] = sizes.Count; int n = 0;
            while (q.TryDequeue(out var c))
            {
                n++;
                foreach (var m in Map.Neighbors(c)) if (!m.IsWater && m.Passable && mass.TryAdd(m, sizes.Count)) q.Enqueue(m);
            }
            sizes.Add(n);
        }
        int minSize = Math.Min(60, sizes.Max());
        var candidates = mass.Where(p => sizes[p.Value] >= minSize && p.Key.Terrain is Terrain.Grassland or Terrain.Plains)
            .Select(p => p.Key).Where(t => t.X > 2 && t.Y > 2 && t.X < W - 3 && t.Y < H - 3)
            .Select(t => (t, v: StartValue(Map, t))).OrderByDescending(p => p.v).ToList();
        if (candidates.Count < players) throw new InvalidOperationException("The map has too little fertile land for this many players.");
        var pool = candidates.Take(Math.Max(players * 12, candidates.Count / 2)).ToList();
        var starts = new List<Tile> { pool[_rnd.Next(Math.Min(10, pool.Count))].t };
        while (starts.Count < players)
        {
            var best = pool.Where(p => !starts.Contains(p.t))
                .MaxBy(p => Math.Min(16, starts.Min(s => Map.Dist(s.X, s.Y, p.t.X, p.t.Y))) * 3 + p.v * 0.5);
            starts.Add(best.t);
        }
        return starts.Select(t => (t.X, t.Y)).ToList();
    }

    /// <summary>Guarantees a toolstone, game animals and wild food close to a starting position.</summary>
    void EnrichStart(int x, int y)
    {
        var start = Map[x, y];
        start.Resource = null;
        if (start.IsWooded) start.Feature = Feature.None;
        var near = Map.CityRadius(x, y).Where(t => t != start && t.Passable && !t.IsWater).OrderBy(_ => _rnd.Next()).ToList();
        void Ensure(params string[] any)
        {
            if (near.Any(t => any.Contains(t.Resource))) return;
            foreach (var id in any.OrderBy(_ => _rnd.Next()))
                if (near.FirstOrDefault(t => t.Resource == null && MapTokens.AnyStrict(t, rules.Resources[id].On)) is { } spot) { spot.Resource = id; return; }
            if (near.FirstOrDefault(t => t.Resource == null) is { } any1) any1.Resource = any[0];
        }
        Ensure("flint", "obsidian");
        Ensure("deer", "bison", "cattle", "goat", "pig");
        Ensure("berries", "nuts", "wheat", "maize", "barley", "rice");
    }
}

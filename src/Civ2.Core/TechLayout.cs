namespace Civ2.Core;

/// <summary>
/// Places the tech tree on a plane. Every column holds the technologies of one depth. A line that must pass a column gets
/// its own lane between the boxes, and every technology's lines get their own vertical track in the gap between two columns,
/// so that lines of different technologies may cross but never run on top of each other or behind a box.
/// </summary>
public class TechLayout
{
    public const double BoxW = 178, BoxH = 56;
    const double TechGap = 26, LaneGap = 12, TrackGap = 9, Side = 18, MinGap = 64, Left = 20, Top = 44;

    public readonly record struct Pt(double X, double Y);
    /// <summary>Part of the line that leaves <paramref name="From"/>. Dashed when it only serves alternatives.</summary>
    public record Piece(string From, bool Dashed, Pt[] Points);

    class Node
    {
        public required TechDef Tech;                  // the box, or the technology whose line passes here
        public bool Lane;
        public int Column;
        public double Y;                               // centre
        public List<Node> In = [], Out = [];
        public double Half => Lane ? 0 : BoxH / 2;
    }

    readonly Dictionary<string, Node> _box = [];
    readonly Dictionary<(string, int), Node> _lane = [];
    readonly Dictionary<(Node, Node), Pt[]> _wires = [];
    readonly List<Node>[] _columns;
    readonly double[] _x;

    public double Width { get; }
    public double Height { get; }
    public List<Piece> Pieces { get; } = [];
    public Pt At(string tech) => new(_x[_box[tech].Column], _box[tech].Y - BoxH / 2);
    public double ColumnX(int column) => _x[Math.Min(column, _x.Length - 1)] + (column >= _x.Length ? BoxW + Side : 0);

    /// <summary>Parents worth drawing: a requirement that another requirement already implies only adds clutter.</summary>
    public IReadOnlyList<string> DrawnParents(string tech) => _parents[tech];
    readonly Dictionary<string, List<string>> _parents = [];

    public TechLayout(IReadOnlyDictionary<string, TechDef> techs)
    {
        var implied = new Dictionary<string, HashSet<string>>();
        HashSet<string> Implied(string t) => implied.TryGetValue(t, out var s) ? s
            : implied[t] = techs[t].Requires.SelectMany(r => Implied(r).Append(r)).ToHashSet();
        foreach (var t in techs.Values)
            _parents[t.Id] = t.Requires.Where(r => !t.Requires.Any(o => o != r && Implied(o).Contains(r))).Concat(t.AnyOf).ToList();

        _columns = Enumerable.Range(0, techs.Values.Max(t => t.Depth) + 1).Select(_ => new List<Node>()).ToArray();
        _x = new double[_columns.Length];
        foreach (var t in techs.Values) Add(_box[t.Id] = new Node { Tech = t, Column = t.Depth });
        foreach (var t in techs.Values)
            foreach (var r in _parents[t.Id])
            {
                var at = _box[r];
                for (int c = at.Column + 1; c < t.Depth; c++)
                {
                    if (!_lane.TryGetValue((r, c), out var lane))
                    {
                        Add(_lane[(r, c)] = lane = new Node { Tech = techs[r], Lane = true, Column = c });
                        Link(at, lane);
                    }
                    at = lane;
                }
                Link(at, _box[t.Id]);
            }
        Order();
        Align();
        Height = _columns.SelectMany(c => c).Max(n => n.Y + n.Half) + 30;
        double x = Left;
        for (int c = 0; c < _columns.Length; c++)
        {
            _x[c] = x;
            x += BoxW + (c + 1 < _columns.Length ? Route(c, x + BoxW) : 0);
        }
        Width = x + 30;
        foreach (var lane in _lane.Values) Pieces.Add(new(lane.Tech.Id, Alternative(lane), Through(lane)));

        void Add(Node n) => _columns[n.Column].Add(n);
        static void Link(Node a, Node b) { a.Out.Add(b); b.In.Add(a); }
    }

    Pt[] Through(Node lane) => [new(_x[lane.Column], lane.Y), new(_x[lane.Column] + BoxW, lane.Y)];
    static bool Alternative(Node n) => n.Out.All(o => o.Lane ? Alternative(o) : o.Tech.AnyOf.Contains(n.Tech.Id));

    /// <summary>The whole line from a technology to one that builds on it.</summary>
    public Pt[] PathOf(string from, string to)
    {
        var path = new List<Pt>(); var at = _box[from]; var end = _box[to];
        for (int c = at.Column + 1; c <= end.Column; c++)
        {
            var next = c == end.Column ? end : _lane[(from, c)];
            path.AddRange(_wires[(at, next)]);
            at = next;
        }
        return [.. path];
    }

    // ───────────── order within the columns: as few crossings as possible ─────────────
    void Order()
    {
        var best = _columns.Select(c => c.ToList()).ToArray();
        int fewest = int.MaxValue;
        for (int round = 0; round < 60; round++)
        {
            bool forward = round % 2 == 0;
            foreach (int c in forward ? Enumerable.Range(1, _columns.Length - 1) : Enumerable.Range(0, _columns.Length - 1).Reverse())
            {
                var place = Places(_columns[c + (forward ? -1 : 1)]);
                var self = Places(_columns[c]);
                double Key(Node n) { var l = forward ? n.In : n.Out; return l.Count == 0 ? self[n] : l.Average(o => (double)place[o]); }
                _columns[c] = _columns[c].OrderBy(Key).ToList();
            }
            for (bool better = true; better;)
            {
                better = false;
                for (int c = 0; c < _columns.Length; c++)
                {
                    var before = c > 0 ? Places(_columns[c - 1]) : []; var after = c + 1 < _columns.Length ? Places(_columns[c + 1]) : [];
                    var col = _columns[c];
                    for (int i = 0; i + 1 < col.Count; i++)
                    {
                        int Cross(Node a, Node b) => a.In.Sum(p => b.In.Count(q => before[p] > before[q])) + a.Out.Sum(p => b.Out.Count(q => after[p] > after[q]));
                        if (Cross(col[i + 1], col[i]) >= Cross(col[i], col[i + 1])) continue;
                        (col[i], col[i + 1]) = (col[i + 1], col[i]); better = true;
                    }
                }
            }
            int total = Crossings();
            if (total < fewest) { fewest = total; best = _columns.Select(c => c.ToList()).ToArray(); }
        }
        for (int c = 0; c < best.Length; c++) _columns[c] = best[c];
    }

    static Dictionary<Node, int> Places(List<Node> column) => column.Select((n, i) => (n, i)).ToDictionary(p => p.n, p => p.i);

    int Crossings()
    {
        int total = 0;
        for (int c = 0; c + 1 < _columns.Length; c++)
        {
            var place = Places(_columns[c + 1]);
            var ends = _columns[c].Select(n => n.Out.Select(o => place[o]).ToList()).ToList();
            for (int i = 0; i < ends.Count; i++) for (int j = i + 1; j < ends.Count; j++) total += ends[i].Sum(a => ends[j].Count(b => a > b));
        }
        return total;
    }

    // ───────────── heights: boxes near their relatives, lanes as straight as possible ─────────────
    static double Apart(Node a, Node b) => a.Half + b.Half + (a.Lane || b.Lane ? LaneGap : TechGap);

    void Align()
    {
        foreach (var col in _columns) Spread(col, col.Select(_ => 0.0).ToList());
        for (int round = 0; round < 80; round++)
        {
            bool forward = round % 2 == 0;
            foreach (var col in forward ? _columns : Enumerable.Reverse(_columns))
                Spread(col, col.Select(n =>
                {
                    var near = round >= 70 ? n.In.Concat(n.Out).ToList() : forward ? n.In : n.Out;
                    return near.Count == 0 ? n.Y : near.Average(o => o.Y);
                }).ToList());
        }
        double top = _columns.SelectMany(c => c).Min(n => n.Y - n.Half);
        foreach (var n in _columns.SelectMany(c => c)) n.Y = Math.Round(n.Y - top + Top);
        // Where there is room, a lane continues exactly at the height it comes from.
        foreach (var col in _columns)
            for (int i = 0; i < col.Count; i++)
            {
                if (!col[i].Lane) continue;
                double lo = i > 0 ? col[i - 1].Y + Apart(col[i - 1], col[i]) : Top, hi = i + 1 < col.Count ? col[i + 1].Y - Apart(col[i], col[i + 1]) : double.MaxValue;
                if (lo <= hi) col[i].Y = Math.Clamp(col[i].In[0].Y, lo, hi);
            }
    }

    static void Spread(List<Node> col, List<double> wish)
    {
        var gaps = col.Select((n, i) => i == 0 ? 0 : Apart(col[i - 1], n)).ToList();
        var y = Separate(wish, gaps, col.Select(n => n.Lane ? 2.0 : 1.0).ToList());
        for (int i = 0; i < col.Count; i++) col[i].Y = y[i];
    }

    /// <summary>The positions closest to the wishes that keep the order and the given distances (isotonic regression).</summary>
    static double[] Separate(List<double> wish, List<double> gaps, List<double> weight)
    {
        var offset = new double[wish.Count];
        for (int i = 1; i < offset.Length; i++) offset[i] = offset[i - 1] + gaps[i];
        var blocks = new List<(double Mean, double Weight, int Count)>();
        for (int i = 0; i < wish.Count; i++)
        {
            var b = (Mean: wish[i] - offset[i], Weight: weight[i], Count: 1);
            while (blocks.Count > 0 && blocks[^1].Mean > b.Mean)
            {
                var a = blocks[^1]; blocks.RemoveAt(blocks.Count - 1);
                b = ((a.Mean * a.Weight + b.Mean * b.Weight) / (a.Weight + b.Weight), a.Weight + b.Weight, a.Count + b.Count);
            }
            blocks.Add(b);
        }
        return blocks.SelectMany(b => Enumerable.Repeat(b.Mean, b.Count)).Select((m, i) => m + offset[i]).ToArray();
    }

    // ───────────── the gap between two columns ─────────────
    class Net { public required Node From; public double Lo, Hi; public List<(Node To, double Y)> Ends = []; public int Track; }

    /// <summary>Wires the gap to the right of a column and returns how wide it has to be.</summary>
    double Route(int c, double x, int attempt = 0)
    {
        var nets = _columns[c].Where(n => n.Out.Count > 0).Select(n => new Net { From = n }).ToList();
        var byNode = nets.ToDictionary(n => n.From);
        foreach (var to in _columns[c + 1])
        {
            var from = to.In.OrderBy(n => n.Y).ToList();
            double[] y = [.. from.Select(_ => to.Y)];
            if (!to.Lane && from.Count > 0)
            {
                // Each line enters the box at a height of its own, where possible not at one where another line sets out.
                double room = BoxH - 12, step = from.Count == 1 ? 0 : Math.Min(9, room / (from.Count - 1)), low = to.Y - room / 2;
                for (int i = 0; i < y.Length; i++)
                {
                    double lo = i == 0 ? low : y[i - 1] + step, hi = to.Y + room / 2 - step * (from.Count - 1 - i);
                    var spots = Enumerable.Range(0, (int)Math.Max(0, hi - lo) + 1).Select(k => lo + k).Append(Math.Clamp(from[i].Y, lo, Math.Max(lo, hi)));
                    y[i] = spots.MinBy(s => Math.Abs(s - from[i].Y) + (nets.Any(n => n.From != from[i] && Math.Abs(n.From.Y - s) < 5) ? 1000 : 0));
                }
            }
            for (int i = 0; i < from.Count; i++) byNode[from[i]].Ends.Add((to, y[i]));
        }
        foreach (var n in nets) { n.Lo = Math.Min(n.From.Y, n.Ends.Min(e => e.Y)); n.Hi = Math.Max(n.From.Y, n.Ends.Max(e => e.Y)); }

        var bent = nets.Where(n => n.Hi - n.Lo > 0.01).OrderBy(n => n.Ends.Average(e => e.Y) > n.From.Y ? -n.From.Y : n.From.Y - 1e6).ToList();
        // Move single lines to the place in the order where they cause the least trouble.
        for (int pass = 0, moved = 1; pass < 50 && moved > 0; pass++)
        {
            moved = 0;
            foreach (var n in bent.ToList())
            {
                int old = bent.IndexOf(n); bent.RemoveAt(old);
                int Trouble(int at) => bent.Select((o, k) => k < at ? Cost(o, n) : Cost(n, o)).Sum();
                int best = Enumerable.Range(0, bent.Count + 1).MinBy(Trouble);
                if (Trouble(best) < Trouble(old)) moved++; else best = old;
                bent.Insert(best, n);
            }
        }
        // Two lines that swap heights cannot be told apart by their tracks: shift the lane one of them leads to.
        var clash = bent.SelectMany((a, k) => bent.Skip(k + 1).SelectMany(b => a.Ends.Where(e => e.To.Lane && Math.Abs(e.Y - b.From.Y) < 4))).FirstOrDefault().To;
        if (clash != null && attempt < 30)
        {
            var col = _columns[c + 1]; int at = col.IndexOf(clash); double was = clash.Y;
            bool Free(double y) => (at == 0 || y - col[at - 1].Y >= col[at - 1].Half + 6) && (at + 1 == col.Count || col[at + 1].Y - y >= col[at + 1].Half + 6)
                && nets.All(n => n.From == clash.In[0] || Math.Abs(n.From.Y - y) >= 5);
            var spot = Enumerable.Range(1, 60).SelectMany(d => new[] { was - d, was + d }).Where(Free).Select(y => (double?)y).FirstOrDefault();
            if (spot is { } y2) { clash.Y = y2; return Route(c, x, attempt + 1); }
        }
        for (int i = 0; i < bent.Count; i++)
            bent[i].Track = bent.Take(i).Where(o => o.Lo < bent[i].Hi + TrackGap && bent[i].Lo < o.Hi + TrackGap).Select(o => o.Track + 1).DefaultIfEmpty(0).Max();
        int tracks = bent.Count == 0 ? 0 : bent.Max(n => n.Track) + 1;
        double width = Math.Max(MinGap, 2 * Side + (tracks - 1) * TrackGap), first = x + (width - Math.Max(0, tracks - 1) * TrackGap) / 2;
        foreach (var n in nets)
            foreach (var (to, y) in n.Ends)
            {
                double tx = first + n.Track * TrackGap;
                Pt[] wire = Math.Abs(y - n.From.Y) < 0.01 ? [new(x, y), new(x + width, y)] : [new(x, n.From.Y), new(tx, n.From.Y), new(tx, y), new(x + width, y)];
                _wires[(n.From, to)] = wire;
                Pieces.Add(new(n.From.Tech.Id, to.Lane ? Alternative(to) : to.Tech.AnyOf.Contains(n.From.Tech.Id), wire));
            }
        return width;

        // Crossings when a's track lies left of b's; running on top of each other is as good as forbidden.
        static int Cost(Net a, Net b)
        {
            int cost = 0;
            foreach (var (_, y) in a.Ends) cost += (y > b.Lo && y < b.Hi ? 1 : 0) + (Math.Abs(y - b.From.Y) < 4 ? 1000 : 0);
            return cost + (b.From.Y > a.Lo && b.From.Y < a.Hi ? 1 : 0);
        }
    }
}

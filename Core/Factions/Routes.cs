using System.Text.Json;
using System.Text.Json.Serialization;

namespace Zone.Factions;

/// <summary>A place squads travel between (D31): a settlement of the recipe, with its landmark if it has one.</summary>
public sealed record RouteNode(string Id, double X, double Z, string? Landmark);

/// <summary>
/// The way between two neighbouring places (D31), as a squad walks it: around water (over bridges), along roads where
/// they help, around the steepest slopes. <see cref="Hours"/> is game time on foot; <see cref="Points"/> are [x, z].
/// </summary>
public sealed record RouteEdge(string A, string B, double LengthM, double Hours, IReadOnlyList<double[]> Points);

/// <summary>Every place and the ways between them: BadFactions' map of the basin, baked into <c>routes.json</c>.</summary>
public sealed record RouteMap(IReadOnlyList<RouteNode> Nodes, IReadOnlyList<RouteEdge> Edges)
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public void Write(string path) => File.WriteAllText(path, JsonSerializer.Serialize(this, Options));
    public static RouteMap Read(string path) => JsonSerializer.Deserialize<RouteMap>(File.ReadAllText(path), Options)
                                                ?? throw new InvalidDataException($"{path} is empty.");

    /// <summary>The way from <paramref name="a"/> to <paramref name="b"/>, in that direction, or null.</summary>
    public IReadOnlyList<double[]>? Way(string a, string b)
    {
        foreach (var e in Edges)
        {
            if (e.A == a && e.B == b) return e.Points;
            if (e.A == b && e.B == a) return e.Points.Reverse().ToList();
        }
        return null;
    }
}

/// <summary>
/// Finds the ways between places (D31) on a coarse grid over the map. What BadFactions doesn't do (maps, navigation)
/// stays in the game: the simulation only learns the places, which are neighbours, and how many hours apart.
/// </summary>
public static class Routes
{
    /// <summary>A squad on foot, across country, in game time.</summary>
    public const double WalkMetresPerHour = 4500;

    /// <param name="cost">Effort per metre at a point: 1 open ground, less on roads, more in forest and on slopes;
    /// infinity where nobody walks (water away from bridges, cliffs).</param>
    /// <param name="size">The map's side, centred on the origin.</param>
    /// <param name="snap">Where a point near a road really is on it (null: not near one). Road cells are wide on the
    /// coarse grid; snapping puts the way back on the road, so squads cross on the bridge and not beside it.</param>
    public static RouteMap Build(IReadOnlyList<RouteNode> nodes, Func<double, double, double> cost, double size,
                                 double cell = 32, int neighbours = 4, double maxLink = 3500,
                                 Func<double, double, (double X, double Z)?>? snap = null)
    {
        var grid = new CostGrid(cost, size, cell, snap);
        // Each place links to its nearest few; then the pieces are joined until everything is reachable.
        var pairs = new SortedSet<(int, int)>();
        for (int i = 0; i < nodes.Count; i++)
            foreach (var j in Enumerable.Range(0, nodes.Count).Where(j => j != i)
                         .OrderBy(j => Dist(nodes[i], nodes[j])).ThenBy(j => nodes[j].Id, StringComparer.Ordinal)
                         .Take(neighbours).Where(j => Dist(nodes[i], nodes[j]) <= maxLink))
                pairs.Add((Math.Min(i, j), Math.Max(i, j)));

        var edges = new List<RouteEdge>();
        var tried = new HashSet<(int, int)>();
        void Link(int i, int j)
        {
            if (!tried.Add((Math.Min(i, j), Math.Max(i, j)))) return;
            if (grid.Path(nodes[i].X, nodes[i].Z, nodes[j].X, nodes[j].Z) is { } way)
                edges.Add(new RouteEdge(nodes[i].Id, nodes[j].Id, way.Length, way.Length * way.MeanCost / WalkMetresPerHour, way.Points));
        }
        foreach (var (i, j) in pairs) Link(i, j);

        // Join the pieces: the closest pair between the first piece and any other, until one piece or no way.
        while (true)
        {
            var piece = Piece(nodes, edges);
            if (piece.All(p => p == 0)) break;
            var best = (I: -1, J: -1, D: double.MaxValue);
            for (int i = 0; i < nodes.Count; i++)
                for (int j = 0; j < nodes.Count; j++)
                    if (piece[i] == 0 && piece[j] != 0 && !tried.Contains((Math.Min(i, j), Math.Max(i, j))) && Dist(nodes[i], nodes[j]) < best.D)
                        best = (i, j, Dist(nodes[i], nodes[j]));
            if (best.I < 0) break;   // nothing left to try: some place can't be reached on foot
            Link(best.I, best.J);
        }
        return new RouteMap(nodes, edges);
    }

    /// <summary>For each node, which connected piece it is in (0: the first node's).</summary>
    public static int[] Piece(IReadOnlyList<RouteNode> nodes, IReadOnlyList<RouteEdge> edges)
    {
        var index = nodes.Select((n, i) => (n.Id, i)).ToDictionary(p => p.Id, p => p.i);
        var piece = Enumerable.Repeat(-1, nodes.Count).ToArray();
        int next = 0;
        for (int s = 0; s < nodes.Count; s++)
        {
            if (piece[s] >= 0) continue;
            var stack = new Stack<int>([s]);
            piece[s] = next;
            while (stack.Count > 0)
            {
                int k = stack.Pop();
                foreach (var e in edges)
                {
                    int o = e.A == nodes[k].Id ? index[e.B] : e.B == nodes[k].Id ? index[e.A] : -1;
                    if (o >= 0 && piece[o] < 0) { piece[o] = next; stack.Push(o); }
                }
            }
            next++;
        }
        return piece;
    }

    private static double Dist(RouteNode a, RouteNode b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));

    private sealed record Way(List<double[]> Points, double Length, double MeanCost);

    /// <summary>Cost per cell, sampled once; A* over eight neighbours.</summary>
    private sealed class CostGrid
    {
        private readonly int _n;
        private readonly double _cell, _origin;
        private readonly double[] _c;
        private readonly Func<double, double, (double X, double Z)?>? _snap;

        public CostGrid(Func<double, double, double> cost, double size, double cell, Func<double, double, (double X, double Z)?>? snap)
        {
            _cell = cell;
            _snap = snap;
            _n = (int)Math.Ceiling(size / cell);
            _origin = -size / 2 + cell / 2;
            _c = new double[_n * _n];
            Parallel.For(0, _n, j =>
            {
                for (int i = 0; i < _n; i++) _c[j * _n + i] = cost(_origin + i * cell, _origin + j * cell);
            });
        }

        private (int I, int J) CellOf(double x, double z) =>
            (Math.Clamp((int)Math.Round((x - _origin) / _cell), 0, _n - 1), Math.Clamp((int)Math.Round((z - _origin) / _cell), 0, _n - 1));

        private bool Open(int k) => double.IsFinite(_c[k]);

        /// <summary>The nearest walkable cell (a place's centre may stand on a pond's edge).</summary>
        private int Nearest(double x, double z)
        {
            var (ci, cj) = CellOf(x, z);
            for (int r = 0; r < 8; r++)
                for (int dj = -r; dj <= r; dj++)
                    for (int di = -r; di <= r; di++)
                    {
                        if (Math.Max(Math.Abs(di), Math.Abs(dj)) != r) continue;
                        int i = ci + di, j = cj + dj;
                        if (i >= 0 && j >= 0 && i < _n && j < _n && Open(j * _n + i)) return j * _n + i;
                    }
            return -1;
        }

        public Way? Path(double ax, double az, double bx, double bz)
        {
            int start = Nearest(ax, az), goal = Nearest(bx, bz);
            if (start < 0 || goal < 0) return null;
            double minCost = _c.Where(double.IsFinite).DefaultIfEmpty(1).Min();
            var g = new Dictionary<int, double> { [start] = 0 };
            var from = new Dictionary<int, int>();
            var open = new PriorityQueue<int, double>();
            open.Enqueue(start, 0);
            int gi = goal % _n, gj = goal / _n;
            var done = new HashSet<int>();
            while (open.TryDequeue(out int k, out _))
            {
                if (k == goal) break;
                if (!done.Add(k)) continue;
                int i = k % _n, j = k / _n;
                for (int dj = -1; dj <= 1; dj++)
                    for (int di = -1; di <= 1; di++)
                    {
                        if (di == 0 && dj == 0) continue;
                        int ni = i + di, nj = j + dj;
                        if (ni < 0 || nj < 0 || ni >= _n || nj >= _n) continue;
                        int nk = nj * _n + ni;
                        if (!Open(nk)) continue;
                        // no cutting a blocked corner diagonally (a bank between two water cells)
                        if (di != 0 && dj != 0 && (!Open(j * _n + ni) || !Open(nj * _n + i))) continue;
                        double step = (di != 0 && dj != 0 ? Math.Sqrt(2) : 1) * _cell * (_c[k] + _c[nk]) / 2;
                        double ng = g[k] + step;
                        if (g.TryGetValue(nk, out var old) && old <= ng) continue;
                        g[nk] = ng;
                        from[nk] = k;
                        double h = Math.Sqrt((ni - gi) * (ni - gi) + (nj - gj) * (nj - gj)) * _cell * minCost;
                        open.Enqueue(nk, ng + h);
                    }
            }
            if (!g.ContainsKey(goal)) return null;
            var cells = new List<int> { goal };
            while (cells[^1] != start) cells.Add(from[cells[^1]]);
            cells.Reverse();
            var pts = cells.Select(k => new[] { _origin + k % _n * _cell, _origin + k / _n * _cell }).ToList();
            if (_snap is not null)
                for (int k = 1; k < pts.Count - 1; k++)
                    if (_snap(pts[k][0], pts[k][1]) is { } on) pts[k] = [on.X, on.Z];
            pts[0] = [ax, az];
            pts[^1] = [bx, bz];
            var simple = Simplify(pts, 0, pts.Count - 1);
            double len = 0;
            for (int s = 1; s < simple.Count; s++) len += Math.Sqrt(Sq(simple[s][0] - simple[s - 1][0]) + Sq(simple[s][1] - simple[s - 1][1]));
            return new Way(simple.Select(p => new[] { Math.Round(p[0], 1), Math.Round(p[1], 1) }).ToList(), len,
                           g[goal] / Math.Max(1, PathLength(pts)));
        }

        private static double Sq(double v) => v * v;

        private static double PathLength(List<double[]> p)
        {
            double l = 0;
            for (int s = 1; s < p.Count; s++) l += Math.Sqrt(Sq(p[s][0] - p[s - 1][0]) + Sq(p[s][1] - p[s - 1][1]));
            return l;
        }

        /// <summary>Douglas–Peucker to ~0.4 cell, keeping a corner wherever the straight cut would cross a blocked cell.</summary>
        private List<double[]> Simplify(List<double[]> p, int a, int b)
        {
            double worst = 0; int at = -1;
            double ax = p[a][0], az = p[a][1], dx = p[b][0] - ax, dz = p[b][1] - az, len = Math.Max(1e-6, Math.Sqrt(dx * dx + dz * dz));
            for (int k = a + 1; k < b; k++)
            {
                double d = Math.Abs((p[k][0] - ax) * dz - (p[k][1] - az) * dx) / len;
                if (d > worst) { worst = d; at = k; }
            }
            if (at >= 0 && (worst > _cell * 0.4 || !Clear(p[a], p[b])))
            {
                var left = Simplify(p, a, at);
                var right = Simplify(p, at, b);
                return [.. left, .. right.Skip(1)];
            }
            return [p[a], p[b]];
        }

        private bool Clear(double[] a, double[] b)
        {
            double len = Math.Sqrt(Sq(b[0] - a[0]) + Sq(b[1] - a[1]));
            int steps = Math.Max(1, (int)(len / (_cell * 0.25)));
            for (int s = 0; s <= steps; s++)
            {
                var (i, j) = CellOf(a[0] + (b[0] - a[0]) * s / steps, a[1] + (b[1] - a[1]) * s / steps);
                if (!Open(j * _n + i)) return false;
            }
            return true;
        }
    }
}

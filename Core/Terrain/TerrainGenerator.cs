using Zone.World;

namespace Zone.Terrain;

/// <summary>Knobs of the terrain derivation (D11). Metres unless stated.</summary>
public sealed record TerrainSettings
{
    public ulong Seed { get; init; } = 0x5A0E_7E77A1;
    public double Cell { get; init; } = 4.0;

    public double WiernaSource { get; init; } = 196;      // water level where the Wierna enters (north edge)
    public double WiernaMouth { get; init; } = 180;       // and where it leaves (east edge)
    public double BrookRise { get; init; } = 12;          // a brook's source above the point where it joins

    public double FloodplainStep { get; init; } = 2.5;    // bank rise over the first ~120 m from the water
    public double FloodplainSlope { get; init; } = 0.006; // then the valley floor rises 6 m per km
    public double HillBase { get; init; } = 35;           // hill height where forest is drawn...
    public double HillRidge { get; init; } = 120;         // ...plus up to this much along ridges
    public double HillWavelength { get; init; } = 1600;
    public double ForestBlur { get; init; } = 300;        // how far a drawn forest spreads into hill height
    public double LowlandRoll { get; init; } = 3;         // gentle undulation of fields and meadows

    public double CorridorFlat { get; init; } = 30;       // no hills within this of a road or the rail...
    public double CorridorReach { get; init; } = 450;     // ...full hills from this far away
    public double SettlementSmoothing { get; init; } = 0.7;
    public double RailMaxGrade { get; init; } = 0.012;    // 1.2 %
}

/// <summary>A place where a road crosses a carved river channel: the bridge's two ends, in world metres.</summary>
public sealed record Bridge(string RoadId, string RiverId, double[] From, double[] To, double Deck, string Kind);

/// <param name="Banks">The ground before the brooks were carved (D23): the game carves them again at 1 m from it.</param>
public sealed record TerrainResult(Grid Height, Grid Water, IReadOnlyList<Bridge> Bridges, Grid Debug, Grid? Banks = null, Brooks? Brooks = null);

/// <summary>
/// Derives the basin's terrain from the traced recipe (TECH_PLAN §2.2, D11): rivers are the lowest ground and fall
/// downstream, the floodplain is flat, drawn forest rises into hills, villages are smoothed, roads and rail are cut
/// and filled to smooth profiles, and channels and lakes are carved last. Pure and deterministic.
/// </summary>
public sealed class TerrainGenerator(WorldRecipe recipe, LandCover land, TerrainSettings? settings = null)
{
    private readonly TerrainSettings _s = settings ?? new TerrainSettings();

    public TerrainResult Generate()
    {
        int n = (int)Math.Round(recipe.SizeM / _s.Cell) + 1;
        var grid = new Grid(n, _s.Cell, -recipe.SizeM / 2);
        var noise = new Noise(_s.Seed);

        var river = RiverField(grid);
        var hill = HillFactor(grid);
        var h = BaseHeight(grid, river, hill, noise);
        SmoothSettlements(h);
        var roadCells = new HashSet<int>();
        foreach (var road in recipe.Roads)
            ApplyLine(h, road.Points, road.WidthM / 2 + 1, road.WidthM / 2 + 7, SmoothWindow(road.Class), 0.10, roadCells);
        foreach (var rail in recipe.Rail)
            ApplyLine(h, rail.Points, rail.WidthM / 2 + 1.5, rail.WidthM / 2 + 30, 300, _s.RailMaxGrade, null);
        var water = grid.CloneEmpty(float.NaN);
        var bridges = CarveRivers(h, water, river, roadCells);
        CarveLakes(h, water);
        // The brooks last (D23), from the ground as it is now, by their true distance (see Brooks).
        var banks = h.Clone();
        var brooks = Brooks.FromRivers(recipe.Rivers, (id, t) => _levelOf[id](t));
        Parallel.For(0, h.Size, j =>
        {
            for (int i = 0; i < h.Size; i++)
            {
                if (!brooks.Nearest(h.X(i), h.Z(j), out double d, out double level, out double half, out _, out _)) continue;
                int k = j * h.Size + i;
                h.Data[k] = (float)Brooks.Profile(banks.Data[k], d, level, half);
                if (d <= half && float.IsNaN(water.Data[k])) water.Data[k] = (float)level;
            }
        });
        return new TerrainResult(h, water, bridges, hill, banks, brooks);
    }

    // ---------------------------------------------------------------- rivers

    private sealed record RiverInfo(float[] Distance, int[] Nearest, float[] Level, float[] HalfWidth, string[] Id);
    private readonly Dictionary<string, Func<double, double>> _levelOf = new();
    private HashSet<string>? _brookIdsCache;
    private HashSet<string> _brookIds => _brookIdsCache ??= recipe.Rivers.Where(r => r.Points.Max(p => p.Length > 2 ? p[2] : 0) < Brooks.MaxWidth).Select(r => r.Id).ToHashSet();

    /// <summary>Rasterises every river centreline with its water level and half-width, then spreads them by distance.</summary>
    private RiverInfo RiverField(Grid g)
    {
        int n = g.Size;
        var feature = new bool[n * n];
        var level = new float[n * n];
        var half = new float[n * n];
        var id = new string[n * n];
        var levelOf = new Dictionary<string, Func<double, double>>();

        foreach (var r in recipe.Rivers.OrderBy(r => r.Joins is null ? 0 : 1))
        {
            Func<double, double> lv;
            if (r.Joins is null)
                lv = t => _s.WiernaSource + (_s.WiernaMouth - _s.WiernaSource) * t;
            else
            {
                double joinLevel = LevelNear(r.Points[^1], recipe.Rivers.Single(p => p.Id == r.Joins), levelOf[r.Joins]);
                lv = t => joinLevel + _s.BrookRise * (1 - t);
            }
            levelOf[r.Id] = lv;
            _levelOf[r.Id] = lv;
            var widths = r.Points.Select(p => p[2]).ToArray();
            Raster.Polyline(g, r.Points, (k, t) =>
            {
                // Tributaries never overwrite the main river's cells.
                if (feature[k] && id[k] != r.Id && r.Joins is not null) return;
                feature[k] = true;
                level[k] = (float)lv(t);
                half[k] = (float)(WidthAt(widths, t) / 2);
                id[k] = r.Id;
            });
        }
        var (dist, nearest) = DistanceField.Compute(feature, n);
        for (int k = 0; k < dist.Length; k++) dist[k] *= (float)g.Cell;
        return new RiverInfo(dist, nearest, level, half, id);
    }

    private static double WidthAt(double[] widths, double t)
    {
        double f = t * (widths.Length - 1);
        int i = Math.Min((int)f, widths.Length - 2);
        return widths[i] + (widths[i + 1] - widths[i]) * (f - i);
    }

    private static double LevelNear(double[] p, River parent, Func<double, double> level)
    {
        double total = 0, best = double.MaxValue, bestT = 0;
        var lens = new double[parent.Points.Count];
        for (int i = 1; i < parent.Points.Count; i++)
            lens[i] = total += Math.Sqrt(Sq(parent.Points[i][0] - parent.Points[i - 1][0]) + Sq(parent.Points[i][1] - parent.Points[i - 1][1]));
        for (int i = 0; i < parent.Points.Count; i++)
        {
            double d = Sq(parent.Points[i][0] - p[0]) + Sq(parent.Points[i][1] - p[1]);
            if (d < best) { best = d; bestT = lens[i] / total; }
        }
        return level(bestT);
    }

    // ---------------------------------------------------------------- base shape

    private Grid HillFactor(Grid g)
    {
        int forest = land.IndexOf("forest");
        var f = new float[g.Size * g.Size];
        Parallel.For(0, g.Size, j =>
        {
            for (int i = 0; i < g.Size; i++)
                f[j * g.Size + i] = land.At(g.X(i), g.Z(j), recipe.SizeM) == forest ? 1f : 0f;
        });
        var blurred = Blur.Gaussian(f, g.Size, _s.ForestBlur / g.Cell);
        var hill = g.CloneEmpty();
        for (int k = 0; k < blurred.Length; k++) hill.Data[k] = (float)SmoothStep(0.25, 0.85, blurred[k]);
        return hill;
    }

    private Grid BaseHeight(Grid g, RiverInfo r, Grid hill, Noise noise)
    {
        var h = g.CloneEmpty();
        // "Nearest river point" jumps where the nearest point switches (upper vs lower Wierna, a brook vs the river),
        // which drew straight seams across the valley. Away from the water, use blurred, continuous fields instead.
        var nearLevel = new float[g.Size * g.Size];
        var nearBank = new float[g.Size * g.Size];
        for (int k = 0; k < nearLevel.Length; k++)
        {
            int near = r.Nearest[k];
            nearLevel[k] = r.Level[near];
            nearBank[k] = Math.Max(0, r.Distance[k] - r.HalfWidth[near]);
        }
        // Rail and roads were built along valleys: hills fade out near them, or the drawn rail would need a 60 m cutting.
        var onLine = new bool[g.Size * g.Size];
        foreach (var line in recipe.Rail.Select(x => x.Points).Concat(recipe.Roads.Select(x => x.Points)))
            Raster.Polyline(g, line, (k, _) => onLine[k] = true);
        var (lineDist, _) = DistanceField.Compute(onLine, g.Size);
        var softLevel = Blur.Gaussian(nearLevel, g.Size, 250 / g.Cell);
        var softBank = Blur.Gaussian(nearBank, g.Size, 60 / g.Cell);
        Parallel.For(0, g.Size, j =>
        {
            for (int i = 0; i < g.Size; i++)
            {
                int k = j * g.Size + i;
                double x = g.X(i), z = g.Z(j);
                double exactBank = nearBank[k];
                double near = SmoothStep(0, 150, exactBank);   // 0 at the water, 1 from 150 m away
                double level = nearLevel[k] + (softLevel[k] - nearLevel[k]) * near;
                double bank = exactBank + (softBank[k] - exactBank) * near;

                double valley = level + 1.2 + _s.FloodplainStep * SmoothStep(0, 120, bank) + _s.FloodplainSlope * bank;
                double hf = hill.Data[k];
                double broad = 0.5 + 0.5 * noise.Fbm(x + 900, z - 400, _s.HillWavelength, 5);
                double ridge = noise.Ridged(x, z, _s.HillWavelength * 1.5, 3);
                double shape = Math.Clamp(0.65 * broad + 0.35 * ridge, 0, 1);
                double corridor = SmoothStep(_s.CorridorFlat, _s.CorridorReach, lineDist[k] * g.Cell);
                double hills = Math.Pow(hf, 1.3) * (_s.HillBase + _s.HillRidge * shape) * SmoothStep(40, 500, bank) * corridor;
                double roll = (1 - hf) * _s.LowlandRoll * noise.Fbm(x + 5000, z, 400, 3) * SmoothStep(20, 200, bank);
                double detail = 0.6 * noise.Fbm(x - 3000, z + 7000, 60, 3) * SmoothStep(5, 40, bank);
                h.Data[k] = (float)(valley + hills + roll + detail);
            }
        });
        return h;
    }

    // ---------------------------------------------------------------- settlements

    private void SmoothSettlements(Grid h)
    {
        var mask = new float[h.Data.Length];
        foreach (var p in recipe.Places.Where(p => p.Kind == "settlement"))
            Raster.Polygon(h, p.Outline, k => mask[k] = 1f);
        var soft = Blur.Gaussian(mask, h.Size, 20 / h.Cell);
        var smooth = Blur.Gaussian(h.Data, h.Size, 40 / h.Cell);
        for (int k = 0; k < h.Data.Length; k++)
            h.Data[k] += (float)((smooth[k] - h.Data[k]) * _s.SettlementSmoothing * Math.Min(1, soft[k] * 1.5));
    }

    // ---------------------------------------------------------------- roads and rail

    private const double MaxSideSlope = 60;   // widest cutting or embankment side, metres
    private const double MinCrossing = 2;     // shorter: the road only touches the bank
    private const double MinBridge = 12;      // shorter: a culvert, not a bridge

    private static double SmoothWindow(string roadClass) => roadClass switch { "main" => 120, "local" => 70, _ => 40 };

    /// <summary>
    /// Gives a line a smooth longitudinal profile (moving average of the ground, then a grade limit) and cuts or fills
    /// the ground to it: flat across <paramref name="flatHalf"/>, blending back to the ground by <paramref name="blendHalf"/>.
    /// </summary>
    private void ApplyLine(Grid h, IReadOnlyList<double[]> points, double flatHalf, double blendHalf, double window,
                           double maxGrade, HashSet<int>? cellsOut)
    {
        var samples = Resample(points, h.Cell);
        int m = samples.Count;
        var ground = samples.Select(p => (double)h.Sample(p[0], p[1])).ToArray();
        int w = Math.Max(1, (int)(window / h.Cell / 2));
        var profile = new double[m];
        for (int i = 0; i < m; i++)
        {
            double sum = 0; int c = 0;
            for (int d = -w; d <= w; d++) { sum += ground[Math.Clamp(i + d, 0, m - 1)]; c++; }
            profile[i] = sum / c;
        }
        double step = h.Cell;
        for (int i = 1; i < m; i++) profile[i] = Math.Clamp(profile[i], profile[i - 1] - maxGrade * step, profile[i - 1] + maxGrade * step);
        for (int i = m - 2; i >= 0; i--) profile[i] = Math.Clamp(profile[i], profile[i + 1] - maxGrade * step, profile[i + 1] + maxGrade * step);

        // Spread the profile sideways with a local distance field over the line's bounding box.
        int n = h.Size;
        double pad = blendHalf + MaxSideSlope + 2 * h.Cell;
        int i0 = Math.Max(0, (int)((samples.Min(p => p[0]) - pad - h.Origin) / h.Cell));
        int i1 = Math.Min(n - 1, (int)((samples.Max(p => p[0]) + pad - h.Origin) / h.Cell) + 1);
        int j0 = Math.Max(0, (int)((samples.Min(p => p[1]) - pad - h.Origin) / h.Cell));
        int j1 = Math.Min(n - 1, (int)((samples.Max(p => p[1]) + pad - h.Origin) / h.Cell) + 1);
        int bw = i1 - i0 + 1, bh = j1 - j0 + 1, size = Math.Max(bw, bh);
        var feature = new bool[size * size];
        var value = new double[size * size];
        for (int s = 0; s < m; s++)
        {
            int i = (int)Math.Round((samples[s][0] - h.Origin) / h.Cell) - i0, j = (int)Math.Round((samples[s][1] - h.Origin) / h.Cell) - j0;
            if ((uint)i >= (uint)size || (uint)j >= (uint)size) continue;
            feature[j * size + i] = true;
            value[j * size + i] = profile[s];
        }
        var (dist, nearest) = DistanceField.Compute(feature, size);
        for (int j = 0; j < bh; j++)
        for (int i = 0; i < bw; i++)
        {
            int lk = j * size + i;
            if (nearest[lk] < 0) continue;
            double d = dist[lk] * h.Cell;
            int k = (j + j0) * n + (i + i0);
            // Cuttings and embankments slope about 1:2, so a deep cut blends over a wider band.
            double cut = Math.Abs(value[nearest[lk]] - h.Data[k]);
            double reach = Math.Max(blendHalf, flatHalf + Math.Min(2 * cut, MaxSideSlope));
            if (d >= reach) continue;
            double weight = d <= flatHalf ? 1 : 1 - SmoothStep(flatHalf, reach, d);
            h.Data[k] += (float)((value[nearest[lk]] - h.Data[k]) * weight);
            if (d <= flatHalf) cellsOut?.Add(k);
        }
    }

    private static List<double[]> Resample(IReadOnlyList<double[]> pts, double step)
    {
        var outp = new List<double[]> { pts[0] };
        for (int i = 1; i < pts.Count; i++)
        {
            double[] a = pts[i - 1], b = pts[i];
            double len = Math.Sqrt(Sq(b[0] - a[0]) + Sq(b[1] - a[1]));
            int k = Math.Max(1, (int)Math.Ceiling(len / step));
            for (int s = 1; s <= k; s++)
                outp.Add([a[0] + (b[0] - a[0]) * s / k, a[1] + (b[1] - a[1]) * s / k]);
        }
        return outp;
    }

    // ---------------------------------------------------------------- carving

    private List<Bridge> CarveRivers(Grid h, Grid water, RiverInfo r, HashSet<int> roadCells)
    {
        var crossings = new Dictionary<(string Road, string River), List<int>>();
        var roadOf = RoadIndex(h);
        for (int k = 0; k < h.Data.Length; k++)
        {
            int near = r.Nearest[k];
            if (_brookIds.Contains(r.Id[near])) continue;   // the brooks are carved last, finer (D23)
            double half = r.HalfWidth[near], d = r.Distance[k];
            if (d > half + 2 * h.Cell) continue;
            double level = r.Level[near];
            double depthScale = Math.Clamp(half / 20, 0.3, 1.0);
            if (d <= half)
            {
                double u = d / half;
                double bed = level - (0.6 + 2.8 * (1 - u * u)) * depthScale;
                if (roadCells.Contains(k) && roadOf.TryGetValue(k, out var road))
                {
                    var key = (road, r.Id[near]);
                    if (!crossings.TryGetValue(key, out var list)) crossings[key] = list = [];
                    list.Add(k);
                }
                h.Data[k] = (float)Math.Min(h.Data[k], bed);
                water.Data[k] = (float)level;
            }
            else
            {
                // Bank: from just above the water up to the ground.
                double u = (d - half) / (2 * h.Cell);
                double bank = level + 0.3 + u * 1.0;
                if (h.Data[k] > bank && !roadCells.Contains(k)) h.Data[k] = (float)(bank + (h.Data[k] - bank) * u);
            }
        }

        var bridges = new List<Bridge>();
        foreach (var ((roadId, riverId), cells) in crossings)
        {
            var road = recipe.Roads.Single(x => x.Id == roadId);
            var pts = cells.Select(k => new[] { h.X(k % h.Size), h.Z(k / h.Size) }).ToList();
            // Ends: the two crossing cells furthest apart along the road.
            double[] a = pts[0], b = pts[0];
            double best = -1;
            foreach (var p in pts)
            foreach (var q in pts)
            {
                double d = Sq(p[0] - q[0]) + Sq(p[1] - q[1]);
                if (d > best) { best = d; a = p; b = q; }
            }
            double deck = Math.Max(h.Sample(a[0], a[1]), h.Sample(b[0], b[1]));
            deck = Math.Max(deck, r.Level[r.Nearest[cells[0]]] + 4);
            double span = Math.Sqrt(Sq(b[0] - a[0]) + Sq(b[1] - a[1]));
            // A road that only touches a bank is no crossing; a short one over a brook is a culvert.
            if (span < MinCrossing) continue;
            bridges.Add(new Bridge(road.Id, riverId, a, b, Math.Round(deck, 2), span < MinBridge ? "culvert" : "bridge"));
        }
        return bridges;
    }

    private Dictionary<int, string> RoadIndex(Grid h)
    {
        var map = new Dictionary<int, string>();
        foreach (var road in recipe.Roads)
            Raster.Polyline(h, road.Points, (k, _) =>
            {
                for (int dj = -2; dj <= 2; dj++)
                for (int di = -2; di <= 2; di++)
                {
                    int kk = k + dj * h.Size + di;
                    if ((uint)kk < (uint)h.Data.Length) map.TryAdd(kk, road.Id);
                }
            });
        return map;
    }

    private void CarveLakes(Grid h, Grid water)
    {
        int n = h.Size;
        foreach (var lake in recipe.Lakes)
        {
            var cells = new List<int>();
            Raster.Polygon(h, lake.Outline, cells.Add);
            if (cells.Count == 0) continue;
            var inside = new HashSet<int>(cells);
            // The water stands a little below the lowest ground on the rim.
            double rim = double.MaxValue;
            foreach (int k in cells)
            {
                int i = k % n, j = k / n;
                foreach (var (di, dj) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                {
                    int ii = i + di, jj = j + dj;
                    if ((uint)ii >= (uint)n || (uint)jj >= (uint)n) continue;
                    int kk = jj * n + ii;
                    if (!inside.Contains(kk) && float.IsNaN(water.Data[kk])) rim = Math.Min(rim, h.Data[kk]);
                }
            }
            if (rim == double.MaxValue) continue;
            double level = rim - 0.3;
            foreach (int k in cells)
            {
                int i = k % n, j = k / n;
                int edge = 0;   // cells to the shore, capped
                for (int d = 1; d <= 4; d++)
                    if (inside.Contains(j * n + Math.Min(i + d, n - 1)) && inside.Contains(j * n + Math.Max(i - d, 0)) &&
                        inside.Contains(Math.Min(j + d, n - 1) * n + i) && inside.Contains(Math.Max(j - d, 0) * n + i)) edge = d;
                double depth = 0.5 + 2.5 * edge / 4.0;
                h.Data[k] = (float)Math.Min(h.Data[k], level - depth);
                water.Data[k] = (float)level;
            }
        }
    }

    private static double SmoothStep(double a, double b, double x)
    {
        double t = Math.Clamp((x - a) / (b - a), 0, 1);
        return t * t * (3 - 2 * t);
    }

    private static double Sq(double v) => v * v;
}

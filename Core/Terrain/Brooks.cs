using System.Text.Json;

namespace Zone.Terrain;

/// <summary>One point of a brook's centreline: position, water level and half-width (m).</summary>
public readonly record struct BrookPoint(double X, double Z, double Level, double Half);

/// <summary>
/// The brooks as continuous lines (D23). A brook is only a few metres wide, so carving it cell by cell at 4 m left a
/// stair-stepped channel two or three cells across. Here the channel is a function of the true distance to the
/// centreline, so the generator samples it at 4 m and the game samples the very same function at 1 m near the
/// brooks: the two agree wherever they meet. Carving works on the ground as it was before the brooks
/// (<see cref="TerrainResult.Banks"/>).
/// </summary>
public sealed class Brooks
{
    /// <summary>Rivers narrower than this everywhere are brooks (the Wierna is 25–220 m).</summary>
    public const double MaxWidth = 20;
    /// <summary>How far beyond the water the bank is reshaped.</summary>
    public const double BankReach = 8;
    /// <summary>Spacing of the stored centreline points.</summary>
    public const double Step = 2;

    public IReadOnlyList<IReadOnlyList<BrookPoint>> Lines { get; }
    private readonly List<(int Line, int Seg)> _segs = [];
    private readonly Dictionary<(int, int), List<int>> _buckets = [];
    private const double Bucket = 32;

    public Brooks(IReadOnlyList<IReadOnlyList<BrookPoint>> lines)
    {
        Lines = lines;
        for (int l = 0; l < lines.Count; l++)
            for (int s = 0; s + 1 < lines[l].Count; s++)
            {
                var a = lines[l][s]; var b = lines[l][s + 1];
                double reach = Math.Max(a.Half, b.Half) + BankReach + 4;
                int id = _segs.Count;
                _segs.Add((l, s));
                for (int i = (int)Math.Floor((Math.Min(a.X, b.X) - reach) / Bucket); i <= (int)Math.Floor((Math.Max(a.X, b.X) + reach) / Bucket); i++)
                for (int j = (int)Math.Floor((Math.Min(a.Z, b.Z) - reach) / Bucket); j <= (int)Math.Floor((Math.Max(a.Z, b.Z) + reach) / Bucket); j++)
                {
                    if (!_buckets.TryGetValue((i, j), out var list)) _buckets[(i, j)] = list = [];
                    list.Add(id);
                }
            }
    }

    /// <summary>
    /// The nearest brook within its reach of (x, z): distance to its centreline, its water level and half-width there,
    /// and its downstream direction. False when no brook reshapes the ground here.
    /// </summary>
    public bool Nearest(double x, double z, out double distance, out double level, out double half, out double dirX, out double dirZ)
    {
        distance = double.MaxValue; level = half = dirX = dirZ = 0;
        if (!_buckets.TryGetValue(((int)Math.Floor(x / Bucket), (int)Math.Floor(z / Bucket)), out var list)) return false;
        bool found = false;
        foreach (int id in list)
        {
            var (l, s) = _segs[id];
            var a = Lines[l][s]; var b = Lines[l][s + 1];
            double ux = b.X - a.X, uz = b.Z - a.Z, len2 = ux * ux + uz * uz;
            if (len2 < 1e-12) continue;
            double t = Math.Clamp(((x - a.X) * ux + (z - a.Z) * uz) / len2, 0, 1);
            double px = a.X + t * ux - x, pz = a.Z + t * uz - z, d = Math.Sqrt(px * px + pz * pz);
            double hf = a.Half + (b.Half - a.Half) * t;
            if (d > hf + BankReach || d >= distance) continue;
            distance = d; half = hf; level = a.Level + (b.Level - a.Level) * t;
            double len = Math.Sqrt(len2); dirX = ux / len; dirZ = uz / len;
            found = true;
        }
        return found;
    }

    /// <summary>
    /// The ground at (x, z) with the brooks carved into <paramref name="ground"/> (the ground before the brooks): a
    /// rounded bed in the water, then a bank from just above the water up to the ground over <see cref="BankReach"/>.
    /// The profile is the generator's (D10), on the true distance instead of a 4 m one.
    /// </summary>
    public double Carve(double ground, double x, double z)
    {
        if (!Nearest(x, z, out double d, out double level, out double half, out _, out _)) return ground;
        return Profile(ground, d, level, half);
    }

    public static double Profile(double ground, double d, double level, double half)
    {
        double depthScale = Math.Clamp(half / 20, 0.3, 1.0);
        if (d <= half)
        {
            double u = d / half;
            return Math.Min(ground, level - (0.6 + 2.8 * (1 - u * u)) * depthScale);
        }
        // The bank rises from the bed's edge (no step at the waterline: at 1 m a 0.5 m step read as a little wall),
        // easing up to the old bank line (just above the water, then 1 m over the reach) within 3 m: gentle enough that
        // the terrain shader never takes it for rock (steeper than ~39°).
        double v = Math.Min(1, (d - half) / BankReach);
        double edge = level - 0.6 * depthScale;
        double ease = SmoothStep(0, 3.0 / BankReach, v);
        double bank = edge + (level + 0.3 + v * 1.0 - edge) * ease;
        return ground > bank ? bank + (ground - bank) * v : ground;
    }

    private static double SmoothStep(double a, double b, double x)
    {
        double t = Math.Clamp((x - a) / (b - a), 0, 1);
        return t * t * (3 - 2 * t);
    }

    /// <summary>The brooks of a recipe's rivers, with water levels from <paramref name="levelAt"/> (river id, fraction
    /// of its length).</summary>
    public static Brooks FromRivers(IEnumerable<World.River> rivers, Func<string, double, double> levelAt)
    {
        var lines = new List<IReadOnlyList<BrookPoint>>();
        foreach (var r in rivers)
        {
            if (r.Points.Count < 2 || r.Points.Max(p => p.Length > 2 ? p[2] : 0) >= MaxWidth) continue;
            double total = 0;
            for (int i = 1; i < r.Points.Count; i++) total += Dist(r.Points[i - 1], r.Points[i]);
            var line = new List<BrookPoint>();
            double walked = 0;
            for (int i = 1; i < r.Points.Count; i++)
            {
                var a = r.Points[i - 1]; var b = r.Points[i];
                double len = Dist(a, b);
                int steps = Math.Max(1, (int)Math.Ceiling(len / Step));
                for (int s = i == 1 ? 0 : 1; s <= steps; s++)
                {
                    double u = (double)s / steps, t = (walked + len * u) / total;
                    double w = (a.Length > 2 ? a[2] : 6) + ((b.Length > 2 ? b[2] : 6) - (a.Length > 2 ? a[2] : 6)) * u;
                    line.Add(new BrookPoint(a[0] + (b[0] - a[0]) * u, a[1] + (b[1] - a[1]) * u, levelAt(r.Id, t), w / 2));
                }
                walked += len;
            }
            lines.Add(line);
        }
        return new Brooks(lines);
    }

    private static double Dist(double[] a, double[] b) => Math.Sqrt((a[0] - b[0]) * (a[0] - b[0]) + (a[1] - b[1]) * (a[1] - b[1]));

    /// <summary>brooks.json: each brook as rows of [x, z, level, half].</summary>
    public void Write(string path) =>
        File.WriteAllText(path, JsonSerializer.Serialize(Lines.Select(l => l.Select(p =>
            new[] { Math.Round(p.X, 2), Math.Round(p.Z, 2), Math.Round(p.Level, 3), Math.Round(p.Half, 2) }))));

    public static Brooks Read(string path) =>
        new(JsonSerializer.Deserialize<double[][][]>(File.ReadAllText(path))!
            .Select(l => (IReadOnlyList<BrookPoint>)l.Select(p => new BrookPoint(p[0], p[1], p[2], p[3])).ToList()).ToList());
}

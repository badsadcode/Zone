using Zone.World;

namespace Zone.Terrain;

/// <summary>
/// What the ground is made of, for the terrain shader (D14): one RGB texel per terrain grid cell (4 m).
/// R: land-cover class (low 4 bits) and the nearest road's class (high bits: 1 main, 2 local, 3 track).
/// G: signed distance to the nearest road's edge, B: to the rail's edge; both 128 + metres × 4, so ±32 m at 0.25 m.
/// Distances filter well (the shader reads them linearly), so road edges stay crisp at 4 m texels.
/// </summary>
public static class SurfaceMap
{
    public const int DistanceZero = 128;
    public const float DistanceScale = 4f;

    public static byte[] Build(WorldRecipe recipe, LandCover land, Grid grid, out int size)
    {
        int s = size = grid.Size - 1;   // 2048: the last shared row and column are dropped
        int n = grid.Size;
        var rgb = new byte[s * s * 3];

        var (roadDist, roadNear, roadHalf, roadClass) = Lines(grid, recipe.Roads.Select(r => (r.Points, r.WidthM / 2, ClassCode(r.Class))));
        var (railDist, railNear, railHalf, _) = Lines(grid, recipe.Rail.Select(r => (r.Points, r.WidthM / 2, (byte)0)));

        Parallel.For(0, s, j =>
        {
            for (int i = 0; i < s; i++)
            {
                int k = j * n + i, o = (j * s + i) * 3;
                byte cls = land.At(grid.X(i), grid.Z(j), recipe.SizeM);
                int near = roadNear[k];
                byte rc = near >= 0 ? roadClass[near] : (byte)0;
                rgb[o] = (byte)(cls & 0x0F | rc << 4);
                rgb[o + 1] = Encode(roadDist[k] * grid.Cell - (near >= 0 ? roadHalf[near] : 0));
                int rn = railNear[k];
                rgb[o + 2] = Encode(railDist[k] * grid.Cell - (rn >= 0 ? railHalf[rn] : 0));
            }
        });
        return rgb;
    }

    private static byte ClassCode(string roadClass) => roadClass switch { "main" => 1, "local" => 2, _ => 3 };

    private static byte Encode(double metres) =>
        double.IsInfinity(metres) ? (byte)255 : (byte)Math.Clamp(Math.Round(DistanceZero + metres * DistanceScale), 0, 255);

    private static (float[] Dist, int[] Near, float[] Half, byte[] Class) Lines(Grid g, IEnumerable<(IReadOnlyList<double[]> Points, double Half, byte Class)> lines)
    {
        int n = g.Size;
        var feature = new bool[n * n];
        var half = new float[n * n];
        var cls = new byte[n * n];
        foreach (var (pts, h, c) in lines)
            Raster.Polyline(g, pts, (k, _) =>
            {
                // Where lines meet, the wider one wins (a main road through a junction stays a main road).
                if (feature[k] && half[k] >= h) return;
                feature[k] = true;
                half[k] = (float)h;
                cls[k] = c;
            });
        var (dist, near) = DistanceField.Compute(feature, n);

        // The grid distance steps in 4 m stairs at road edges. Near a line, measure exactly to its segments
        // (each line's own polyline, found through the nearest feature cell).
        var lineOf = new int[n * n];
        Array.Fill(lineOf, -1);
        var all = lines.ToList();
        for (int li = 0; li < all.Count; li++)
            Raster.Polyline(g, all[li].Points, (k, _) => { if (lineOf[k] < 0 || half[k] == (float)all[li].Half) lineOf[k] = li; });
        Parallel.For(0, n, j =>
        {
            for (int i = 0; i < n; i++)
            {
                int k = j * n + i;
                if (near[k] < 0 || dist[k] * g.Cell > ExactWithin) continue;
                int li = lineOf[near[k]];
                if (li < 0) continue;
                dist[k] = (float)(DistanceToPolyline(all[li].Points, g.X(i), g.Z(j)) / g.Cell);
            }
        });
        return (dist, near, half, cls);
    }

    private const double ExactWithin = 40;   // metres from a line where the exact distance is worth it

    private static double DistanceToPolyline(IReadOnlyList<double[]> pts, double x, double z)
    {
        double best = double.MaxValue;
        for (int s = 1; s < pts.Count; s++)
        {
            double ax = pts[s - 1][0], az = pts[s - 1][1], bx = pts[s][0] - ax, bz = pts[s][1] - az;
            double len2 = bx * bx + bz * bz;
            double t = len2 > 0 ? Math.Clamp(((x - ax) * bx + (z - az) * bz) / len2, 0, 1) : 0;
            double dx = x - (ax + t * bx), dz = z - (az + t * bz);
            best = Math.Min(best, dx * dx + dz * dz);
        }
        return Math.Sqrt(best);
    }
}

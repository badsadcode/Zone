using System.IO.Compression;
using Zone.World;

namespace Zone.Terrain;

/// <summary>
/// What the water does at each 4 m cell (D22), for the river shader and later for floating things:
/// the current (x, z in m/s), the signed distance to the shore (negative in the water) and how calm it is
/// (1 on lakes and backwaters, 0 in the main current). Rivers flow along their traced course, downstream, fastest in
/// the middle of the channel and slack at the banks; lakes are still.
/// </summary>
public sealed class WaterFlow
{
    /// <summary>Middle-of-channel speed (m/s) for a river this wide (m): the Wierna ~0.8, a brook ~0.4.</summary>
    public static double ChannelSpeed(double width) => Math.Clamp(0.25 + width * 0.012, 0.35, 0.9);

    public int Size { get; }
    public double Cell { get; }
    public double Origin { get; }
    public float[] VelX { get; }
    public float[] VelZ { get; }
    public float[] Shore { get; }
    public float[] Calm { get; }

    private WaterFlow(int size, double cell, double origin)
    {
        Size = size; Cell = cell; Origin = origin;
        VelX = new float[size * size]; VelZ = new float[size * size];
        Shore = new float[size * size]; Calm = new float[size * size];
    }

    public static WaterFlow Build(WorldRecipe recipe, Grid water, Brooks? brooks = null)
    {
        int n = water.Size;
        var f = new WaterFlow(n, water.Cell, water.Origin);
        var wet = new bool[n * n];
        var dry = new bool[n * n];
        for (int k = 0; k < wet.Length; k++) { wet[k] = !float.IsNaN(water.Data[k]); dry[k] = !wet[k]; }
        var (toWet, _) = DistanceField.Compute(wet, n);
        var (toDry, _) = DistanceField.Compute(dry, n);
        for (int k = 0; k < wet.Length; k++)
            f.Shore[k] = (float)((wet[k] ? -toDry[k] + 0.5 : toWet[k] - 0.5) * water.Cell);

        // River segments, bucketed by 64 m for the nearest-segment search.
        var segs = new List<(double Ax, double Az, double Bx, double Bz, double Width)>();
        foreach (var r in recipe.Rivers)
            for (int i = 0; i + 1 < r.Points.Count; i++)
            {
                var a = r.Points[i]; var b = r.Points[i + 1];
                segs.Add((a[0], a[1], b[0], b[1], a.Length > 2 ? (a[2] + (b.Length > 2 ? b[2] : a[2])) / 2 : 10));
            }
        const double bucket = 64;
        var grid = new Dictionary<(int, int), List<int>>();
        for (int s = 0; s < segs.Count; s++)
        {
            var (ax, az, bx, bz, _) = segs[s];
            for (int i = (int)Math.Floor((Math.Min(ax, bx) - 150) / bucket); i <= (int)Math.Floor((Math.Max(ax, bx) + 150) / bucket); i++)
            for (int j = (int)Math.Floor((Math.Min(az, bz) - 150) / bucket); j <= (int)Math.Floor((Math.Max(az, bz) + 150) / bucket); j++)
            {
                if (!grid.TryGetValue((i, j), out var l)) grid[(i, j)] = l = [];
                l.Add(s);
            }
        }
        var lakes = recipe.Lakes.Select(l => l.Outline).ToList();

        Parallel.For(0, n, j =>
        {
            double z = water.Z(j);
            for (int i = 0; i < n; i++)
            {
                int k = j * n + i;
                double x = water.X(i);
                // A brook (D23): its shore and current from its centreline, finer than the 4 m wet mask.
                if (brooks is not null && brooks.Nearest(x, z, out double bd, out _, out double bh, out double bdx, out double bdz)
                    && bd < bh + 6 && !lakes.Any(o => Inside(o, x, z)))
                {
                    f.Shore[k] = (float)(bd - bh);
                    double p = Math.Clamp((bh - bd) / Math.Max(1.5, bh * 0.7), 0, 1);
                    p = p * p * (3 - 2 * p);
                    double sp = ChannelSpeed(2 * bh) * (0.15 + 0.85 * p);
                    f.VelX[k] = (float)(bdx * sp);
                    f.VelZ[k] = (float)(bdz * sp);
                    f.Calm[k] = (float)(0.6 * (1 - p));
                    continue;
                }
                if (!wet[k]) { f.Calm[k] = 1; continue; }
                if (lakes.Any(o => Inside(o, x, z))) { f.Calm[k] = 1; continue; }
                // The nearest river segment: its direction is the current's.
                double best = double.MaxValue, dx = 0, dz = 0, width = 10;
                if (grid.TryGetValue(((int)Math.Floor(x / bucket), (int)Math.Floor(z / bucket)), out var list))
                    foreach (int s in list)
                    {
                        var (ax, az, bx, bz, w) = segs[s];
                        double ux = bx - ax, uz = bz - az, len2 = ux * ux + uz * uz;
                        if (len2 < 1e-9) continue;
                        double t = Math.Clamp(((x - ax) * ux + (z - az) * uz) / len2, 0, 1);
                        double px = ax + t * ux - x, pz = az + t * uz - z, d = px * px + pz * pz;
                        if (d < best) { best = d; double l = Math.Sqrt(len2); dx = ux / l; dz = uz / l; width = w; }
                    }
                if (best == double.MaxValue) { f.Calm[k] = 1; continue; }   // a pond far from any river
                // Fastest mid-channel, slack at the banks (a smooth profile over the distance to the shore).
                double inside = -f.Shore[k];
                double profile = Math.Clamp(inside / Math.Max(4, width * 0.35), 0, 1);
                profile = profile * profile * (3 - 2 * profile);
                double speed = ChannelSpeed(width) * (0.15 + 0.85 * profile);
                f.VelX[k] = (float)(dx * speed);
                f.VelZ[k] = (float)(dz * speed);
                f.Calm[k] = (float)(0.6 * (1 - profile));
            }
        });
        return f;
    }

    private static bool Inside(IReadOnlyList<double[]> poly, double x, double z)
    {
        bool inside = false;
        for (int a = 0, b = poly.Count - 1; a < poly.Count; b = a++)
            if ((poly[a][1] > z) != (poly[b][1] > z) &&
                x < (poly[b][0] - poly[a][0]) * (z - poly[a][1]) / (poly[b][1] - poly[a][1]) + poly[a][0])
                inside = !inside;
        return inside;
    }

    // File: gzipped "ZFLW", version, size, cell, origin; then per cell four bytes: current x and z (sbyte, 2 cm/s),
    // shore distance (sbyte, 0.5 m, clamped to ±63 m), calm (byte, /255).
    private const uint Magic = 0x574C465A;
    public const double VelStep = 0.02, ShoreStep = 0.5;

    public void Write(string path)
    {
        using var file = File.Create(path);
        using var gz = new GZipStream(file, CompressionLevel.Fastest);
        using var w = new BinaryWriter(gz);
        w.Write(Magic); w.Write(1); w.Write(Size); w.Write(Cell); w.Write(Origin);
        var buf = new byte[Size * Size * 4];
        for (int k = 0; k < Size * Size; k++)
        {
            buf[k * 4] = (byte)(sbyte)Math.Clamp(Math.Round(VelX[k] / VelStep), -127, 127);
            buf[k * 4 + 1] = (byte)(sbyte)Math.Clamp(Math.Round(VelZ[k] / VelStep), -127, 127);
            buf[k * 4 + 2] = (byte)(sbyte)Math.Clamp(Math.Round(Shore[k] / ShoreStep), -127, 127);
            buf[k * 4 + 3] = (byte)Math.Clamp(Math.Round(Calm[k] * 255), 0, 255);
        }
        w.Write(buf);
    }

    public static WaterFlow Read(string path)
    {
        using var file = File.OpenRead(path);
        using var gz = new GZipStream(file, CompressionMode.Decompress);
        using var r = new BinaryReader(gz);
        if (r.ReadUInt32() != Magic || r.ReadInt32() != 1) throw new InvalidDataException($"{path}: not a water flow file.");
        int size = r.ReadInt32();
        var f = new WaterFlow(size, r.ReadDouble(), r.ReadDouble());
        var buf = r.ReadBytes(size * size * 4);
        for (int k = 0; k < size * size; k++)
        {
            f.VelX[k] = (float)((sbyte)buf[k * 4] * VelStep);
            f.VelZ[k] = (float)((sbyte)buf[k * 4 + 1] * VelStep);
            f.Shore[k] = (float)((sbyte)buf[k * 4 + 2] * ShoreStep);
            f.Calm[k] = buf[k * 4 + 3] / 255f;
        }
        return f;
    }
}

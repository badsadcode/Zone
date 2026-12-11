using System.Numerics;

namespace Zone.Sky;

/// <summary>A lightning bolt: segments from the cloud base to the ground, the main channel and its branches.</summary>
public sealed record Bolt(IReadOnlyList<BoltSegment> Segments, Vector3 Top, Vector3 Ground)
{
    public double Length => Segments.Sum(s => Vector3.Distance(s.A, s.B));
}

/// <summary>One straight piece of a bolt. Width 1 is the main channel; branches are thinner.</summary>
public readonly record struct BoltSegment(Vector3 A, Vector3 B, float Width);

/// <summary>
/// Lightning (D16): when strikes happen, where they land, and the bolt's shape. Pure and seeded, so a strike looks
/// the same however often it is drawn, and tests can check the shapes.
/// </summary>
public static class Lightning
{
    public const double SpeedOfSound = 343;   // m/s: thunder arrives distance / 343 seconds after the flash

    /// <summary>Seconds until the next strike for a rate in strikes per minute (a Poisson process).</summary>
    public static double NextDelay(Random rng, double perMinute) =>
        perMinute <= 0 ? double.PositiveInfinity : -Math.Log(1 - rng.NextDouble()) * 60 / perMinute;

    /// <summary>
    /// Where a strike lands relative to the listener: uniform over the ring between the distances (most strikes far
    /// away, as in a real storm).
    /// </summary>
    public static (double X, double Z) StrikeOffset(Random rng, double minDistance, double maxDistance)
    {
        double r = Math.Sqrt(minDistance * minDistance + rng.NextDouble() * (maxDistance * maxDistance - minDistance * minDistance));
        double a = rng.NextDouble() * Math.PI * 2;
        return (r * Math.Cos(a), r * Math.Sin(a));
    }

    /// <summary>
    /// A bolt from <paramref name="top"/> to <paramref name="ground"/>: the straight line subdivided with sideways
    /// jitter (midpoint displacement), and branches forking off downward that die out in the air.
    /// </summary>
    public static Bolt MakeBolt(int seed, Vector3 top, Vector3 ground, int detail = 7, double branchChance = 0.22)
    {
        var rng = new Random(seed);
        var segments = new List<BoltSegment>();
        var main = Channel(rng, top, ground, detail, 0.22);
        for (int i = 0; i + 1 < main.Count; i++)
        {
            segments.Add(new BoltSegment(main[i], main[i + 1], 1f));
            // Branches: from the upper three quarters, angling away and down, a third to a half as long as what remains.
            if (i > 0 && i < main.Count * 3 / 4 && rng.NextDouble() < branchChance)
            {
                float remaining = main[i].Y - ground.Y;
                var away = new Vector3((float)(rng.NextDouble() * 2 - 1), 0, (float)(rng.NextDouble() * 2 - 1));
                if (away.LengthSquared() < 1e-4f) away = Vector3.UnitX;
                away = Vector3.Normalize(away);
                float len = remaining * (float)(0.3 + rng.NextDouble() * 0.2);
                var end = main[i] + away * len * 0.7f + new Vector3(0, -len * 0.7f, 0);
                var branch = Channel(rng, main[i], end, Math.Max(3, detail - 2), 0.3);
                for (int j = 0; j + 1 < branch.Count; j++)
                    segments.Add(new BoltSegment(branch[j], branch[j + 1], 0.45f * (1 - (float)j / branch.Count)));
            }
        }
        return new Bolt(segments, top, ground);
    }

    private static List<Vector3> Channel(Random rng, Vector3 a, Vector3 b, int depth, double jitter)
    {
        var pts = new List<Vector3> { a, b };
        for (int level = 0; level < depth; level++)
        {
            var next = new List<Vector3>(pts.Count * 2);
            for (int i = 0; i + 1 < pts.Count; i++)
            {
                var p = pts[i];
                var q = pts[i + 1];
                float len = Vector3.Distance(p, q);
                var mid = (p + q) / 2;
                // Mostly sideways jitter, a little vertical; never above the segment's top or below its bottom.
                mid += new Vector3((float)((rng.NextDouble() * 2 - 1) * jitter * len), (float)((rng.NextDouble() * 2 - 1) * jitter * 0.3 * len),
                                   (float)((rng.NextDouble() * 2 - 1) * jitter * len));
                mid.Y = Math.Clamp(mid.Y, Math.Min(p.Y, q.Y), Math.Max(p.Y, q.Y));
                next.Add(p);
                next.Add(mid);
            }
            next.Add(pts[^1]);
            pts = next;
        }
        return pts;
    }
}

using BadFactions;

namespace Zone.Factions;

/// <summary>
/// Where BadFactions' groups are on the ground (D31). The simulation knows a group's leg (two places) and how far along
/// it is, by the hour; the route map knows the way between them. Between hours the position is carried on by the
/// fraction of the hour gone, so far-off squads move smoothly too.
/// </summary>
public static class Squads
{
    /// <summary>A point on a way and the direction of travel there (radians from +X toward +Z).</summary>
    public readonly record struct Spot(double X, double Z, double Heading);

    /// <summary>
    /// Where <paramref name="g"/> is, <paramref name="hourFraction"/> (0 … 1) into the current hour. Null if its leg
    /// has no way on the map (it is standing at a place: the end of its path).
    /// </summary>
    public static Spot? Where(Simulation sim, RouteMap routes, Group g, double hourFraction)
    {
        if (g.L >= g.Path.Count - 1)
        {
            var n = routes.Nodes.FirstOrDefault(x => x.Id == g.Path[^1]);
            return n is null ? null : new Spot(n.X, n.Z, 0);
        }
        var way = routes.Way(g.Path[g.L], g.Path[g.L + 1]);
        if (way is null) return null;
        double t = g.Progress;
        // MoveGroups adds 1 / max(1, hours) each hour; a held group's progress is the game's own and isn't carried on.
        if (g.Held != true) t += hourFraction / Math.Max(1, sim.Graph.EdgeHours(g.Path[g.L], g.Path[g.L + 1]));
        return Along(way, Math.Clamp(t, 0, 1) * Length(way));
    }

    public static double Length(IReadOnlyList<double[]> way)
    {
        double l = 0;
        for (int i = 1; i < way.Count; i++) l += Math.Sqrt(Sq(way[i][0] - way[i - 1][0]) + Sq(way[i][1] - way[i - 1][1]));
        return l;
    }

    /// <summary>The point <paramref name="metres"/> along <paramref name="way"/>.</summary>
    public static Spot Along(IReadOnlyList<double[]> way, double metres)
    {
        for (int i = 1; i < way.Count; i++)
        {
            double dx = way[i][0] - way[i - 1][0], dz = way[i][1] - way[i - 1][1], seg = Math.Sqrt(dx * dx + dz * dz);
            if (metres <= seg || i == way.Count - 1)
            {
                double f = seg > 0 ? Math.Clamp(metres / seg, 0, 1) : 0;
                return new Spot(way[i - 1][0] + dx * f, way[i - 1][1] + dz * f, Math.Atan2(dz, dx));
            }
            metres -= seg;
        }
        return new Spot(way[0][0], way[0][1], 0);
    }

    private static double Sq(double v) => v * v;
}

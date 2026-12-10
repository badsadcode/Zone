namespace Zone.Terrain;

/// <summary>Drawing world-space shapes into grid masks. Positions are world metres [x, z].</summary>
public static class Raster
{
    /// <summary>
    /// Marks the cells along a polyline (one-cell wide, no gaps) and calls <paramref name="onCell"/> with the cell index
    /// and the fraction t (0..1) along the line's total length, for spreading values such as a river's level.
    /// </summary>
    public static void Polyline(Grid grid, IReadOnlyList<double[]> points, Action<int, double> onCell)
    {
        double total = 0;
        for (int n = 1; n < points.Count; n++) total += Dist(points[n - 1], points[n]);
        if (total <= 0) return;

        double walked = 0;
        for (int n = 1; n < points.Count; n++)
        {
            double[] a = points[n - 1], b = points[n];
            double len = Dist(a, b);
            int steps = Math.Max(1, (int)Math.Ceiling(len / (grid.Cell * 0.5)));
            for (int s = 0; s <= steps; s++)
            {
                double u = (double)s / steps;
                double x = a[0] + (b[0] - a[0]) * u, z = a[1] + (b[1] - a[1]) * u;
                int i = (int)Math.Round((x - grid.Origin) / grid.Cell), j = (int)Math.Round((z - grid.Origin) / grid.Cell);
                if ((uint)i < (uint)grid.Size && (uint)j < (uint)grid.Size)
                    onCell(j * grid.Size + i, (walked + len * u) / total);
            }
            walked += len;
        }
    }

    /// <summary>Fills a closed polygon (even-odd rule), calling <paramref name="onCell"/> for every cell centre inside.</summary>
    public static void Polygon(Grid grid, IReadOnlyList<double[]> outline, Action<int> onCell)
    {
        if (outline.Count < 3) return;
        double minZ = outline.Min(p => p[1]), maxZ = outline.Max(p => p[1]);
        int j0 = Math.Max(0, (int)Math.Ceiling((minZ - grid.Origin) / grid.Cell));
        int j1 = Math.Min(grid.Size - 1, (int)Math.Floor((maxZ - grid.Origin) / grid.Cell));
        var xs = new List<double>();
        for (int j = j0; j <= j1; j++)
        {
            double z = grid.Z(j);
            xs.Clear();
            for (int n = 0; n < outline.Count; n++)
            {
                double[] a = outline[n], b = outline[(n + 1) % outline.Count];
                if ((a[1] <= z && b[1] > z) || (b[1] <= z && a[1] > z))
                    xs.Add(a[0] + (z - a[1]) / (b[1] - a[1]) * (b[0] - a[0]));
            }
            xs.Sort();
            for (int n = 0; n + 1 < xs.Count; n += 2)
            {
                int i0 = Math.Max(0, (int)Math.Ceiling((xs[n] - grid.Origin) / grid.Cell));
                int i1 = Math.Min(grid.Size - 1, (int)Math.Floor((xs[n + 1] - grid.Origin) / grid.Cell));
                for (int i = i0; i <= i1; i++) onCell(j * grid.Size + i);
            }
        }
    }

    private static double Dist(double[] a, double[] b) => Math.Sqrt((b[0] - a[0]) * (b[0] - a[0]) + (b[1] - a[1]) * (b[1] - a[1]));
}

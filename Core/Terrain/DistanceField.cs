namespace Zone.Terrain;

/// <summary>
/// Exact Euclidean distance transform (Felzenszwalb and Huttenlocher) that also returns the nearest feature cell,
/// so a value stored on features (a river's water level) can be spread to every cell.
/// </summary>
public static class DistanceField
{
    /// <summary>
    /// For every cell: distance in cells to the nearest cell where <paramref name="feature"/> is true, and that cell's
    /// index (j·size + i), or -1 when there are no features at all.
    /// </summary>
    public static (float[] Distance, int[] Nearest) Compute(bool[] feature, int size)
    {
        const double Inf = 1e20;
        var g = new double[size * size];      // squared vertical distance after pass 1
        var rowOf = new int[size * size];     // nearest feature row in this column after pass 1

        // Pass 1: per column, nearest feature above or below.
        for (int i = 0; i < size; i++)
        {
            int last = -1;
            for (int j = 0; j < size; j++)
            {
                if (feature[j * size + i]) last = j;
                rowOf[j * size + i] = last;
            }
            last = -1;
            for (int j = size - 1; j >= 0; j--)
            {
                int k = j * size + i;
                if (feature[k]) last = j;
                int up = rowOf[k];
                int best = up < 0 ? last : last < 0 ? up : (j - up <= last - j ? up : last);
                rowOf[k] = best;
                g[k] = best < 0 ? Inf : (double)(j - best) * (j - best);
            }
        }

        // Pass 2: per row, lower envelope of parabolas.
        var dist = new float[size * size];
        var nearest = new int[size * size];
        var v = new int[size];
        var z = new double[size + 1];
        var f = new double[size];
        for (int j = 0; j < size; j++)
        {
            for (int i = 0; i < size; i++) f[i] = g[j * size + i];
            int k = 0;
            v[0] = 0; z[0] = double.NegativeInfinity; z[1] = double.PositiveInfinity;
            for (int q = 1; q < size; q++)
            {
                double s = Intersect(f, q, v[k]);
                while (s <= z[k])
                {
                    k--;
                    s = Intersect(f, q, v[k]);
                }
                k++;
                v[k] = q; z[k] = s; z[k + 1] = double.PositiveInfinity;
            }
            k = 0;
            for (int q = 0; q < size; q++)
            {
                while (z[k + 1] < q) k++;
                int p = v[k];
                double d2 = (double)(q - p) * (q - p) + f[p];
                int idx = j * size + q;
                if (d2 >= Inf)
                {
                    dist[idx] = float.PositiveInfinity;
                    nearest[idx] = -1;
                }
                else
                {
                    dist[idx] = (float)Math.Sqrt(d2);
                    nearest[idx] = rowOf[j * size + p] * size + p;
                }
            }
        }
        return (dist, nearest);
    }

    private static double Intersect(double[] f, int q, int p)
        => ((f[q] + (double)q * q) - (f[p] + (double)p * p)) / (2.0 * q - 2.0 * p);
}

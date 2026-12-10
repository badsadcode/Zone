namespace Zone.Terrain;

/// <summary>Approximate Gaussian blur by three box passes per axis (O(n) whatever the radius).</summary>
public static class Blur
{
    public static float[] Gaussian(float[] data, int size, double sigmaCells)
    {
        if (sigmaCells < 0.5) return (float[])data.Clone();
        // Box width for three passes approximating sigma: w = sqrt(12σ²/3 + 1).
        int r = Math.Max(1, (int)Math.Round((Math.Sqrt(4 * sigmaCells * sigmaCells + 1) - 1) / 2));
        var a = (float[])data.Clone();
        var b = new float[data.Length];
        for (int pass = 0; pass < 3; pass++)
        {
            BoxH(a, b, size, r);
            BoxV(b, a, size, r);
        }
        return a;
    }

    private static void BoxH(float[] src, float[] dst, int n, int r)
    {
        Parallel.For(0, n, j =>
        {
            int row = j * n;
            double sum = 0;
            for (int i = -r; i <= r; i++) sum += src[row + Math.Clamp(i, 0, n - 1)];
            for (int i = 0; i < n; i++)
            {
                dst[row + i] = (float)(sum / (2 * r + 1));
                sum += src[row + Math.Min(i + r + 1, n - 1)] - src[row + Math.Max(i - r, 0)];
            }
        });
    }

    private static void BoxV(float[] src, float[] dst, int n, int r)
    {
        Parallel.For(0, n, i =>
        {
            double sum = 0;
            for (int j = -r; j <= r; j++) sum += src[Math.Clamp(j, 0, n - 1) * n + i];
            for (int j = 0; j < n; j++)
            {
                dst[j * n + i] = (float)(sum / (2 * r + 1));
                sum += src[Math.Min(j + r + 1, n - 1) * n + i] - src[Math.Max(j - r, 0) * n + i];
            }
        });
    }
}

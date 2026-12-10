namespace Zone.Terrain;

/// <summary>Seeded 2D gradient noise (Perlin-style) and fBm. Pure function of (seed, x, z): no state, any thread.</summary>
public sealed class Noise(ulong seed)
{
    private static ulong Mix(ulong z)
    {
        z += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    private (double Gx, double Gz) Gradient(long i, long j)
    {
        ulong h = Mix(seed ^ Mix((ulong)i * 0x8CB92BA72F3D8DD7UL ^ (ulong)j));
        double a = (h >> 11) * (1.0 / (1UL << 53)) * Math.PI * 2;
        return (Math.Cos(a), Math.Sin(a));
    }

    private static double Fade(double t) => t * t * t * (t * (t * 6 - 15) + 10);

    /// <summary>Gradient noise, roughly in [-0.7, 0.7], period 1 world unit per lattice cell.</summary>
    public double At(double x, double z)
    {
        long i = (long)Math.Floor(x), j = (long)Math.Floor(z);
        double fx = x - i, fz = z - j;
        double Dot(long di, long dj)
        {
            var (gx, gz) = Gradient(i + di, j + dj);
            return gx * (fx - di) + gz * (fz - dj);
        }
        double u = Fade(fx), v = Fade(fz);
        double a = Dot(0, 0) + (Dot(1, 0) - Dot(0, 0)) * u;
        double b = Dot(0, 1) + (Dot(1, 1) - Dot(0, 1)) * u;
        return a + (b - a) * v;
    }

    /// <summary>Fractal sum, normalised to about [-1, 1]. <paramref name="wavelength"/> in world metres.</summary>
    public double Fbm(double x, double z, double wavelength, int octaves, double gain = 0.5)
    {
        double sum = 0, amp = 1, norm = 0, f = 1.0 / wavelength;
        for (int o = 0; o < octaves; o++)
        {
            sum += amp * At(x * f + o * 17.31, z * f - o * 9.77);
            norm += amp;
            amp *= gain;
            f *= 2.03;
        }
        return sum / norm * 1.6;
    }

    /// <summary>Ridged fBm in [0, 1]: sharp crests, for hills that read as ridges.</summary>
    public double Ridged(double x, double z, double wavelength, int octaves)
    {
        double sum = 0, amp = 1, norm = 0, f = 1.0 / wavelength;
        for (int o = 0; o < octaves; o++)
        {
            double n = 1 - Math.Abs(At(x * f + o * 31.7, z * f + o * 5.3) * 1.4);
            sum += amp * n * n;
            norm += amp;
            amp *= 0.5;
            f *= 2.03;
        }
        return Math.Clamp(sum / norm, 0, 1);
    }
}

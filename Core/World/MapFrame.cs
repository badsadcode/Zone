namespace Zone.World;

/// <summary>
/// The one place that converts between the map art and world space (D4).
/// Map UV: (0,0) is the north-west corner, U grows east, V grows south.
/// World: metres, +X east, -Z north, origin at the centre of the basin.
/// </summary>
public readonly record struct MapFrame(int PixelsX, int PixelsY, double WorldSize = WorldConst.Size)
{
    /// <summary>Metres per pixel along X.</summary>
    public double MetresPerPixelX => WorldSize / PixelsX;

    /// <summary>Metres per pixel along Z.</summary>
    public double MetresPerPixelZ => WorldSize / PixelsY;

    /// <summary>Map UV (0..1) to world X/Z.</summary>
    public static (double X, double Z) UvToWorld(double u, double v, double worldSize = WorldConst.Size)
        => ((u - 0.5) * worldSize, (v - 0.5) * worldSize);

    /// <summary>World X/Z to map UV (0..1 inside the basin).</summary>
    public static (double U, double V) WorldToUv(double x, double z, double worldSize = WorldConst.Size)
        => (x / worldSize + 0.5, z / worldSize + 0.5);

    /// <summary>Pixel centre (column, row) to world X/Z.</summary>
    public (double X, double Z) PixelToWorld(double column, double row)
        => UvToWorld((column + 0.5) / PixelsX, (row + 0.5) / PixelsY, WorldSize);

    /// <summary>World X/Z to fractional pixel coordinates (column, row); pixel centres sit at .5.</summary>
    public (double Column, double Row) WorldToPixel(double x, double z)
    {
        var (u, v) = WorldToUv(x, z, WorldSize);
        return (u * PixelsX - 0.5, v * PixelsY - 0.5);
    }

    /// <summary>True when the world point lies inside the basin square.</summary>
    public static bool Contains(double x, double z, double worldSize = WorldConst.Size)
        => Math.Abs(x) <= worldSize / 2 && Math.Abs(z) <= worldSize / 2;
}

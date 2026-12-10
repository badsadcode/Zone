namespace Zone.Terrain;

/// <summary>
/// A square grid of floats covering the world. Sample (i, j) sits at world x = Origin + i·Cell, z = Origin + j·Cell
/// (j grows south, D4). Samples sit on corners, so N cells need N + 1 samples per side.
/// </summary>
public sealed class Grid
{
    public int Size { get; }
    public double Cell { get; }
    public double Origin { get; }
    public float[] Data { get; }

    public Grid(int size, double cell, double origin, float fill = 0f)
    {
        Size = size;
        Cell = cell;
        Origin = origin;
        Data = new float[size * size];
        if (fill != 0f) Array.Fill(Data, fill);
    }

    public Grid CloneEmpty(float fill = 0f) => new(Size, Cell, Origin, fill);

    public Grid Clone()
    {
        var g = CloneEmpty();
        Array.Copy(Data, g.Data, Data.Length);
        return g;
    }

    public float this[int i, int j]
    {
        get => Data[j * Size + i];
        set => Data[j * Size + i] = value;
    }

    public double X(int i) => Origin + i * Cell;
    public double Z(int j) => Origin + j * Cell;

    /// <summary>Bilinear sample at world (x, z), clamped to the grid.</summary>
    public float Sample(double x, double z)
    {
        double fx = Math.Clamp((x - Origin) / Cell, 0, Size - 1.000001);
        double fz = Math.Clamp((z - Origin) / Cell, 0, Size - 1.000001);
        int i = (int)fx, j = (int)fz;
        double tx = fx - i, tz = fz - j;
        double a = this[i, j] + (this[i + 1, j] - this[i, j]) * tx;
        double b = this[i, j + 1] + (this[i + 1, j + 1] - this[i, j + 1]) * tx;
        return (float)(a + (b - a) * tz);
    }

    public (float Min, float Max) Range()
    {
        float min = float.MaxValue, max = float.MinValue;
        foreach (var v in Data)
        {
            if (float.IsNaN(v)) continue;
            if (v < min) min = v;
            if (v > max) max = v;
        }
        return (min, max);
    }
}

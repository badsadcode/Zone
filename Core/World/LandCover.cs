using System.IO.Compression;

namespace Zone.World;

/// <summary>The traced land-cover classes, one per map pixel (D10). Read from the recipe's gzipped raw bytes.</summary>
public sealed class LandCover
{
    public int Width { get; }
    public int Height { get; }
    public IReadOnlyList<string> Classes { get; }
    private readonly byte[] _data;

    private LandCover(int w, int h, IReadOnlyList<string> classes, byte[] data)
    {
        Width = w; Height = h; Classes = classes; _data = data;
    }

    public static LandCover Load(WorldRecipe recipe, string recipeDir)
    {
        int w = recipe.Landcover.SizePx[0], h = recipe.Landcover.SizePx[1];
        using var file = File.OpenRead(Path.Combine(recipeDir, recipe.Landcover.Raw));
        using var gz = new GZipStream(file, CompressionMode.Decompress);
        var data = new byte[w * h];
        gz.ReadExactly(data);
        return new LandCover(w, h, recipe.Landcover.Classes, data);
    }

    public int IndexOf(string name)
    {
        for (int i = 0; i < Classes.Count; i++)
            if (Classes[i] == name) return i;
        throw new KeyNotFoundException($"No land-cover class '{name}'.");
    }

    /// <summary>The class at world (x, z), nearest pixel, clamped to the map.</summary>
    public byte At(double x, double z, double worldSize = WorldConst.Size)
    {
        int c = Math.Clamp((int)((x / worldSize + 0.5) * Width), 0, Width - 1);
        int r = Math.Clamp((int)((z / worldSize + 0.5) * Height), 0, Height - 1);
        return _data[r * Width + c];
    }
}

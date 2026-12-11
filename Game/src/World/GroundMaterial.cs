using System;
using System.Linq;
using System.Text.Json;
using Godot;

namespace Zone.Game.World;

/// <summary>
/// The terrain shader's material (D14): the map's colour far away, Tom's ground materials up close (built into
/// res://assets/ground by tools/groundgen from his Zone texture pack), the baked surface map and rock.
/// Texture arrays are built here from the PNGs, read from disk so they are exact; an exported build will want
/// them imported as Texture2DArray resources instead (later).
/// </summary>
public static class GroundMaterial
{
    // Same order as the shader and tools/groundgen/layers.json.
    public static readonly string[] Layers = ["grass", "forest_floor", "soil", "marsh", "gravel", "asphalt", "dirt_track", "riverbed", "ballast"];
    private const string Dir = "res://assets/ground/";

    /// <summary>The map's colour as built for the ground (the plants' autumn tint reads it too).</summary>
    public static Texture2D? Macro { get; private set; }

    public static ShaderMaterial Build(string bakedDir, Texture2D mapColour)
    {
        var m = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/terrain.gdshader") };

        // The baked colour (map art without its painted roads) if there is one, else the art itself.
        var cleaned = System.IO.Path.Combine(bakedDir, "colour.webp");
        Texture2D macro = mapColour;
        if (System.IO.File.Exists(cleaned) && Image.LoadFromFile(cleaned) is { } c)
        {
            c.GenerateMipmaps();
            macro = ImageTexture.CreateFromImage(c);
        }
        m.SetShaderParameter("macro_colour", macro);
        Macro = macro;

        var surface = Image.LoadFromFile(System.IO.Path.Combine(bakedDir, "surface.png"));
        m.SetShaderParameter("surface", ImageTexture.CreateFromImage(surface));
        m.SetShaderParameter("surface_texels", (float)surface.GetWidth());

        var albedo = Layers.Select(l => Load($"{l}_albedo", Image.Format.Rgb8)).ToArray();
        m.SetShaderParameter("layer_albedo", Array(albedo));
        m.SetShaderParameter("layer_normal", Array(Layers.Select(l => Load($"{l}_normal", Image.Format.Rgb8))));
        m.SetShaderParameter("layer_rough", Array(Layers.Select(l => Load($"{l}_roughness", Image.Format.L8))));
        m.SetShaderParameter("layer_mean", albedo.Select(Mean).ToArray());
        m.SetShaderParameter("layer_tile", PerLayer("tile_m", 4f));
        m.SetShaderParameter("layer_tint", PerLayer("tint", 0.4f));

        m.SetShaderParameter("rock_albedo", ImageTexture.CreateFromImage(Load("rock_albedo", Image.Format.Rgb8)));
        m.SetShaderParameter("rock_normal", ImageTexture.CreateFromImage(Load("rock_normal", Image.Format.Rgb8)));
        m.SetShaderParameter("rock_orm", ImageTexture.CreateFromImage(Load("rock_orm", Image.Format.Rgb8)));
        return m;
    }

    private static Image Load(string name, Image.Format format)
    {
        var img = Image.LoadFromFile(ProjectSettings.GlobalizePath(Dir + name + ".png"))
                  ?? throw new InvalidOperationException($"Missing ground texture {Dir}{name}.png (run tools/groundgen)");
        if (img.GetFormat() != format) img.Convert(format);
        img.GenerateMipmaps();
        return img;
    }

    private static Texture2DArray Array(System.Collections.Generic.IEnumerable<Image> images)
    {
        var arr = new Texture2DArray();
        var err = arr.CreateFromImages(new Godot.Collections.Array<Image>(images));
        if (err != Error.Ok) throw new InvalidOperationException($"Couldn't build a ground texture array: {err}");
        return arr;
    }

    /// <summary>The average colour in linear light (the shader compares it with the map's sRGB-decoded colour).</summary>
    private static Vector3 Mean(Image img)
    {
        var small = (Image)img.Duplicate();
        small.ClearMipmaps();
        small.Resize(1, 1, Image.Interpolation.Cubic);
        var c = small.GetPixel(0, 0).SrgbToLinear();
        return new Vector3(c.R, c.G, c.B);
    }

    /// <summary>A per-layer number from res://assets/ground/layers.json (written by tools/groundgen), in shader order.</summary>
    private static float[] PerLayer(string key, float fallback)
    {
        var path = ProjectSettings.GlobalizePath(Dir + "layers.json");
        var values = Enumerable.Repeat(fallback, Layers.Length).ToArray();
        if (!System.IO.File.Exists(path)) return values;
        using var doc = JsonDocument.Parse(System.IO.File.ReadAllText(path));
        if (!doc.RootElement.TryGetProperty(key, out var arr)) return values;
        var names = doc.RootElement.GetProperty("layers").EnumerateArray().Select(e => e.GetString()).ToArray();
        var t = arr.EnumerateArray().Select(e => e.GetSingle()).ToArray();
        for (int i = 0; i < names.Length; i++)
            if (System.Array.IndexOf(Layers, names[i]) is >= 0 and var k) values[k] = t[i];
        return values;
    }
}

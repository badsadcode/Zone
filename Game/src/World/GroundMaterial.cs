using System;
using System.Linq;
using Godot;

namespace Zone.Game.World;

/// <summary>
/// The terrain shader's material (D14): map art for colour, the baked surface map, per-class detail arrays and rock.
/// The detail arrays are built here from the PNGs in res://assets/ground (made by tools/groundgen, or a proper ground
/// set with the same names). Read from disk as images, so the arrays are exact; an exported build will want them
/// imported as Texture2DArray resources instead (later).
/// </summary>
public static class GroundMaterial
{
    // Same order as the shader's arrays and tools/groundgen/groundgen.py.
    public static readonly string[] Layers = ["grass", "forest_floor", "soil", "marsh", "gravel", "asphalt", "dirt_track", "riverbed"];
    private const string Dir = "res://assets/ground/";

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

        var surface = Image.LoadFromFile(System.IO.Path.Combine(bakedDir, "surface.png"));
        m.SetShaderParameter("surface", ImageTexture.CreateFromImage(surface));
        m.SetShaderParameter("surface_texels", (float)surface.GetWidth());

        m.SetShaderParameter("detail_albedo", Array("albedo", Image.Format.Rgb8));
        m.SetShaderParameter("detail_normal", Array("normal", Image.Format.Rgb8));
        m.SetShaderParameter("detail_rough", Array("roughness", Image.Format.L8));
        m.SetShaderParameter("rock_albedo", Texture("rock_albedo"));
        m.SetShaderParameter("rock_normal", Texture("rock_normal"));
        m.SetShaderParameter("rock_orm", Texture("rock_orm"));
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

    private static Texture2DArray Array(string map, Image.Format format)
    {
        var images = new Godot.Collections.Array<Image>(Layers.Select(l => Load($"{l}_{map}", format)));
        var arr = new Texture2DArray();
        var err = arr.CreateFromImages(images);
        if (err != Error.Ok) throw new InvalidOperationException($"Couldn't build the {map} array: {err}");
        return arr;
    }

    private static ImageTexture Texture(string name) => ImageTexture.CreateFromImage(Load(name, Image.Format.Rgb8));
}

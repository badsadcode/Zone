using System;
using System.Linq;
using System.Text.Json;
using Godot;
using Zone.Buildings;

namespace Zone.Game.World;

/// <summary>
/// The buildings' surface textures (D30): one layer per BadBuilding surface (plaster, brick, wood…), built into
/// res://assets/building by tools/groundgen from Tom's pack. The texture gives a surface its pattern and relief; the
/// colour stays the building's own (building.gdshader). Built once, shared by the baked cells and the live houses.
/// </summary>
public static class BuildingTextures
{
    private const string Dir = "res://assets/building/";
    private static Texture2DArray? _albedo, _normal, _rough;
    private static Vector3[] _mean = [];
    private static float[] _tile = [];

    /// <summary>Gives <paramref name="m"/> (a building.gdshader material) the textures; without them it stays plain.</summary>
    public static void Apply(ShaderMaterial m)
    {
        if (_albedo is null && !Load()) return;
        m.SetShaderParameter("surf_albedo", _albedo);
        m.SetShaderParameter("surf_normal", _normal);
        m.SetShaderParameter("surf_rough", _rough);
        m.SetShaderParameter("surf_mean", _mean);
        m.SetShaderParameter("surf_tile", _tile);
        m.SetShaderParameter("surf_count", BuildingSurfaces.Layers.Count);
    }

    private static bool Load()
    {
        var index = ProjectSettings.GlobalizePath(Dir + "layers.json");
        if (!System.IO.File.Exists(index))
        {
            GD.PushWarning("[buildings] no surface textures: run tools/groundgen (building_layers.json)");
            return false;
        }
        using var doc = JsonDocument.Parse(System.IO.File.ReadAllText(index));
        var names = doc.RootElement.GetProperty("layers").EnumerateArray().Select(e => e.GetString()!).ToList();
        var tiles = doc.RootElement.GetProperty("tile_m").EnumerateArray().Select(e => e.GetSingle()).ToList();
        var means = doc.RootElement.GetProperty("mean").EnumerateArray()
            .Select(e => e.EnumerateArray().Select(x => x.GetSingle()).ToArray()).ToList();
        // In BadBuilding's order (the vertices' UV.x), whatever order the file lists them in.
        var order = BuildingSurfaces.Layers.Select(s => names.IndexOf(s)).ToArray();
        if (order.Any(i => i < 0))
        {
            GD.PushWarning($"[buildings] surface textures missing for {string.Join(", ", BuildingSurfaces.Layers.Where(s => !names.Contains(s)))}");
            return false;
        }
        _albedo = Array(order.Select(i => Image(names[i] + "_albedo", Godot.Image.Format.Rgb8)));
        _normal = Array(order.Select(i => Image(names[i] + "_normal", Godot.Image.Format.Rgb8)));
        _rough = Array(order.Select(i => Image(names[i] + "_roughness", Godot.Image.Format.L8)));
        // The shader's arrays hold 16; pad them.
        _mean = order.Select(i => new Vector3(means[i][0], means[i][1], means[i][2])).Concat(Enumerable.Repeat(Vector3.One, 16)).Take(16).ToArray();
        _tile = order.Select(i => tiles[i]).Concat(Enumerable.Repeat(2f, 16)).Take(16).ToArray();
        return true;
    }

    private static Image Image(string name, Image.Format format)
    {
        var img = Godot.Image.LoadFromFile(ProjectSettings.GlobalizePath(Dir + name + ".png"))
                  ?? throw new InvalidOperationException($"Missing building texture {Dir}{name}.png (run tools/groundgen)");
        if (img.GetFormat() != format) img.Convert(format);
        img.GenerateMipmaps();
        return img;
    }

    private static Texture2DArray Array(System.Collections.Generic.IEnumerable<Image> images)
    {
        var arr = new Texture2DArray();
        var err = arr.CreateFromImages(new Godot.Collections.Array<Image>(images));
        if (err != Error.Ok) throw new InvalidOperationException($"Couldn't build a building texture array: {err}");
        return arr;
    }
}

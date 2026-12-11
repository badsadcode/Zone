using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;
using Zone.Vegetation;

namespace Zone.Game.World;

/// <summary>
/// Every tree of the basin as a card (D18): one MultiMesh per 1 km cell holding all its trees of every species
/// (the cards are layers of one texture array), so the whole basin is about 64 draws. Built once on a worker at
/// load; the shader hides cards near the camera, where the 3D trees are.
/// </summary>
public partial class ImpostorField : Node3D
{
    public const double CellSize = 1024;
    public int Cards { get; private set; }

    private const string Dir = "res://assets/flora/impostors/";

    /// <param name="plants">The baked plants (trees are used).</param>
    /// <param name="speciesIds">Species ids in the plants' index order, with their layer and autumn.</param>
    public void Build(Plant[] plants, IReadOnlyList<(string Id, PlantLayer Layer, float Autumn)> species, Texture2D macro, double worldSize)
    {
        if (!FileAccess.FileExists(Dir + "impostors.json"))
        {
            GD.PushWarning("[impostors] no cards: run the game once with -- --bake-impostors");
            return;
        }
        using var doc = JsonDocument.Parse(FileAccess.GetFileAsString(Dir + "impostors.json"));
        var cardSize = doc.RootElement.GetProperty("cards").EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value[0].GetSingle());

        // One texture array: layer = species × 2 + specimen (trees only; others stay empty and unused).
        var images = new List<Image>();
        var layerOf = new Dictionary<(int, int), int>();
        for (int s = 0; s < species.Count; s++)
        {
            if (species[s].Layer != PlantLayer.Tree) continue;
            for (int v = 0; v < 2; v++)
            {
                string key = $"{species[s].Id}_{(v == 0 ? "A" : "B")}";
                var img = Image.LoadFromFile(ProjectSettings.GlobalizePath(Dir + key + ".png"));
                img.Convert(Image.Format.Rgba8);
                img.GenerateMipmaps();
                layerOf[(s, v)] = images.Count;
                images.Add(img);
            }
        }
        var array = new Texture2DArray();
        array.CreateFromImages(new Godot.Collections.Array<Image>(images));

        var material = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/impostor.gdshader") };
        material.SetShaderParameter("cards", array);
        material.SetShaderParameter("macro_colour", macro);
        material.SetShaderParameter("world_size", (float)worldSize);
        var quad = Quad(material);

        // Group trees by 1 km cell and pack each cell's instance buffer on a worker.
        double origin = -worldSize / 2;
        int side = (int)Math.Ceiling(worldSize / CellSize);
        var trees = plants.Where(p => p.Layer == PlantLayer.Tree).ToArray();
        var cells = trees.GroupBy(p => ((int)((p.X - origin) / CellSize), (int)((p.Z - origin) / CellSize))).ToList();
        var built = new (Vector3 Centre, float[] Buffer, int Count)[cells.Count];
        Parallel.For(0, cells.Count, c =>
        {
            var list = cells[c].ToArray();
            var centre = new Vector3((float)(origin + (cells[c].Key.Item1 + 0.5) * CellSize), 0, (float)(origin + (cells[c].Key.Item2 + 0.5) * CellSize));
            // Per instance: a 3×4 transform (identity basis: the shader turns the card), then custom data.
            var buf = new float[list.Length * 16];
            for (int k = 0; k < list.Length; k++)
            {
                var p = list[k];
                int b = k * 16;
                buf[b + 0] = 1; buf[b + 3] = p.X - centre.X;
                buf[b + 5] = 1; buf[b + 7] = p.Y;
                buf[b + 10] = 1; buf[b + 11] = p.Z - centre.Z;
                string key = $"{species[p.Species].Id}_{(p.Variant == 0 ? "A" : "B")}";
                buf[b + 12] = layerOf[(p.Species, p.Variant)];
                buf[b + 13] = species[p.Species].Autumn;
                buf[b + 14] = cardSize[key] * p.Scale;
            }
            built[c] = (centre, buf, list.Length);
        });
        foreach (var (centre, buffer, count) in built)
        {
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = quad };
            mm.InstanceCount = count;
            mm.Buffer = buffer;
            AddChild(new MultiMeshInstance3D
            {
                Multimesh = mm, Position = centre, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                // The cards turn in the shader: give culling a box that holds every card in the cell.
                CustomAabb = new Aabb(new Vector3(-(float)CellSize / 2 - 20, 100, -(float)CellSize / 2 - 20), new Vector3((float)CellSize + 40, 320, (float)CellSize + 40)),
            });
            Cards += count;
        }
        GD.Print($"[impostors] {Cards:N0} cards in {built.Length} cells, {images.Count} specimens");
    }

    /// <summary>A unit card, x −0.5..0.5, y −0.02..0.98 (the baker framed the tree's base 2 % above the image's bottom).</summary>
    private static ArrayMesh Quad(Material material)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        void V(float x, float y) { st.SetUV(new Vector2(x + 0.5f, 1f - (y + 0.02f))); st.AddVertex(new Vector3(x, y, 0)); }
        V(-0.5f, -0.02f); V(0.5f, -0.02f); V(0.5f, 0.98f);
        V(-0.5f, -0.02f); V(0.5f, 0.98f); V(-0.5f, 0.98f);
        var mesh = st.Commit();
        mesh.SurfaceSetMaterial(0, material);
        return mesh;
    }
}

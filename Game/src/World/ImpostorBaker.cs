using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;

namespace Zone.Game.World;

/// <summary>
/// <c>-- --bake-impostors</c> (D18, needs a window, not headless): renders every tree specimen from the side with an
/// orthographic camera into a transparent image, unlit (the impostor shader lights it), and writes
/// res://assets/flora/impostors/&lt;id&gt;_&lt;A|B&gt;.png plus impostors.json (each card's width and height in metres).
/// </summary>
public partial class ImpostorBaker : Node
{
    public const int Size = 256;
    private const string OutDir = "res://assets/flora/impostors";

    public override async void _Ready()
    {
        DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(OutDir));
        var viewport = new SubViewport
        {
            Size = new Vector2I(Size, Size), TransparentBg = true, OwnWorld3D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always, Msaa3D = Viewport.Msaa.Msaa4X,
        };
        AddChild(viewport);
        var camera = new Camera3D { Projection = Camera3D.ProjectionType.Orthogonal, Current = true };
        viewport.AddChild(camera);
        var holder = new Node3D();
        viewport.AddChild(holder);

        using var doc = JsonDocument.Parse(FileAccess.GetFileAsString("res://assets/flora/flora.json"));
        var cards = new Dictionary<string, float[]>();
        foreach (var e in doc.RootElement.GetProperty("species").EnumerateArray())
        {
            if (e.GetProperty("layer").GetString() != "tree") continue;
            string id = e.GetProperty("id").GetString()!;
            foreach (var v in new[] { "A", "B" })
            {
                var scene = GD.Load<PackedScene>($"res://assets/flora/{id}_{v}.glb").Instantiate<Node3D>();
                var lod0 = (MeshInstance3D)scene.FindChild("LOD0", true, false);
                var mesh = lod0.Mesh;
                var mi = new MeshInstance3D { Mesh = mesh };
                // Unlit, alpha-cut copies of the specimen's own materials: the card stores colour only.
                for (int s = 0; s < mesh.GetSurfaceCount(); s++)
                {
                    var src = (BaseMaterial3D)mesh.SurfaceGetMaterial(s);
                    mi.SetSurfaceOverrideMaterial(s, new StandardMaterial3D
                    {
                        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoTexture = src.AlbedoTexture,
                        AlbedoColor = src.AlbedoColor, VertexColorUseAsAlbedo = s == 1,
                        Transparency = BaseMaterial3D.TransparencyEnum.AlphaScissor, AlphaScissorThreshold = 0.39f,
                        CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                    });
                }
                holder.AddChild(mi);
                var box = mesh.GetAabb();
                float width = Math.Max(box.Size.X, box.Size.Z), height = box.End.Y;   // pivots are at the ground
                float span = Math.Max(width, height) * 1.04f;
                camera.Size = span;
                // Look from the side, centred on the trunk, the ground at the bottom edge of the image.
                camera.Position = new Vector3(0, span / 2 - span * 0.02f, 100);
                camera.LookAt(new Vector3(0, span / 2 - span * 0.02f, 0));
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                var img = viewport.GetTexture().GetImage();
                img.SavePng(ProjectSettings.GlobalizePath($"{OutDir}/{id}_{v}.png"));
                cards[$"{id}_{v}"] = [span, span];   // the card is square: width and height of the image in metres
                holder.RemoveChild(mi);
                mi.Free();
                scene.Free();
                GD.Print($"[impostors] {id}_{v}: {height:0.0} m tall, card {span:0.0} m");
            }
        }
        System.IO.File.WriteAllText(ProjectSettings.GlobalizePath($"{OutDir}/impostors.json"),
            JsonSerializer.Serialize(new { size = Size, cards }, new JsonSerializerOptions { WriteIndented = true }));
        GD.Print($"ZONE_IMPOSTORS {cards.Count} cards baked");
        GetTree().Quit();
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BadBuilding.Generation;
using BadBuilding.Interior;
using Godot;
using Zone.Buildings;

namespace Zone.Game.World;

/// <summary>
/// Houses you can walk into (D28). The baked cells draw every building as a shell; when the player comes within reach
/// of a house, this rebuilds it exactly as baked (the same BadBuilding request, <see cref="BuildingRequests"/>) with its
/// interior (BadBuilding D45), on a worker, and swaps it in: the baked copy is hidden and its solid mass switched off
/// (<see cref="BuildingView.SetLive"/>), the live house drawn with its rooms, furniture and physics. The live exterior
/// leaves out its window panes (the interior has its own glass, see-through) and its front door leaf. Swapped back
/// when the player walks away.
/// </summary>
public partial class HouseInteriors : Node3D
{
    public const float EnterRange = 20f, LeaveRange = 35f;
    /// <summary>How much of the low sky's light fills a room through its windows (D28): rooms dim with the day.</summary>
    public static float IndoorFill = 0.25f;

    /// <summary>The house drawn live now, if any.</summary>
    public string? LiveId => _live?.Id;
    public InteriorModel? LiveModel => _live?.Model;
    /// <summary>Where the live house stands (building space's origin in the world).</summary>
    public Vector3 LiveOrigin => _live?.Origin ?? Vector3.Zero;

    private BuildingView _buildings = null!;
    private List<BuildingIndex.Entry> _houses = [];
    private Dictionary<(int, int), List<BuildingSpec>> _near = new();
    private readonly HashSet<string> _noInterior = new();
    private ShaderMaterial _opaque = null!, _indoor = null!;
    private StandardMaterial3D _glass = null!;
    private Live? _live;
    private Task<Built?>? _building;
    private string? _buildingId;
    private double _nextCheck;

    private sealed record Built(string Id, Vector3 Origin, InteriorModel Model, CellMesh Outside, CellMesh Inside, CellMesh Glass);
    private sealed record Live(string Id, Vector3 Origin, InteriorModel Model, Node3D Node);

    public void Load(string bakedDir, BuildingView buildings)
    {
        _buildings = buildings;
        var path = System.IO.Path.Combine(bakedDir, "buildings.json");
        if (!System.IO.File.Exists(path)) return;
        var all = BuildingIndex.Read(path);
        _near = BuildingRequests.Near(all.Select(e => e.Spec));
        _houses = all.Where(e => e.Style == "house").ToList();
        _opaque = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/building.gdshader") };
        BuildingTextures.Apply(_opaque);
        // Indoors the sky is shut out (no ambient light reaches in): the rooms get a fill from the sky's light instead.
        // (An interior reflection probe did the same at ~2.5 ms and 500 MB of video memory.)
        _indoor = (ShaderMaterial)_opaque.Duplicate();
        _glass = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.62f, 0.72f, 0.78f, 0.22f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            Roughness = 0.05f, Metallic = 0.1f, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        GD.Print($"[houses] {_houses.Count} houses can be entered");
    }

    /// <summary>Call every frame with the player's position.</summary>
    public void Focus(Vector3 player)
    {
        // A finished build: swap it in (unless the player has gone).
        if (_building is { IsCompleted: true } done)
        {
            var b = done.IsCompletedSuccessfully ? done.Result : null;
            if (done.IsFaulted) GD.PushWarning($"[houses] {_buildingId}: {done.Exception?.GetBaseException().Message}");
            if (b is null && _buildingId is not null) _noInterior.Add(_buildingId);
            _building = null; _buildingId = null;
            if (b is not null && Distance(b.Origin, player) < LeaveRange) Show(b);
        }
        var sky = Zone.Game.Atmosphere.AtmosphereController.SkyReflection;
        _indoor?.SetShaderParameter("indoor_fill", new Vector3(sky.R * 1.05f, sky.G, sky.B * 0.9f) * IndoorFill);
        if (Time.GetTicksMsec() < _nextCheck) return;
        _nextCheck = Time.GetTicksMsec() + 300;

        if (_live is not null && Distance(_live.Origin, player) > LeaveRange) Hide();
        if (_building is not null) return;
        // The nearest house in reach (by its walls, not its centre) that isn't live yet.
        BuildingIndex.Entry? best = null; float bestD = EnterRange;
        foreach (var h in _houses)
        {
            float d = Distance(new Vector3((float)h.Spec.X, player.Y, (float)h.Spec.Z), player) - (float)Math.Max(h.Spec.Length, h.Spec.Width) * 0.5f;
            if (d < bestD && !_noInterior.Contains(h.Spec.Id)) { best = h; bestD = d; }
        }
        if (best is null || best.Spec.Id == _live?.Id) return;
        var spec = best.Spec;
        _buildingId = spec.Id;
        _building = Task.Run(() => Build(spec));
    }

    /// <summary>For tests: the nearest house to <paramref name="near"/> that gets an interior, its front door (world) and
    /// which way is out. Planned here and now (slow).</summary>
    public (string Id, Vector3 Door, Vector3 Out)? FindDoor(Vector3 near, int minLevels = 1)
    {
        foreach (var h in _houses.Where(h => h.Levels >= minLevels).OrderBy(h => Distance(new Vector3((float)h.Spec.X, 0, (float)h.Spec.Z), near)).Take(12))
            if (Build(h.Spec) is { } b && b.Model.Entrances.FirstOrDefault() is { } e)
                return (b.Id, b.Origin + new Vector3(e.Position.X, e.Position.Y, e.Position.Z), new Vector3(e.Out.X, 0, e.Out.Z).Normalized());
        return null;
    }

    private static float Distance(Vector3 a, Vector3 b) => new Vector2(a.X - b.X, a.Z - b.Z).Length();

    /// <summary>On a worker: the house as baked, its interior, both as vertex-coloured meshes.</summary>
    private Built? Build(BuildingSpec spec)
    {
        var b = BuildingGenerator.Generate(BuildingRequests.For(spec, _near));
        if (Shell.Of(b) is not { } shell || InteriorGenerator.Generate(shell) is not { } model) return null;
        var origin = new Vector3((float)spec.X, (float)spec.Ground.Min(), (float)spec.Z);
        var door = model.Entrances.Select(e => new System.Numerics.Vector3(e.Position.X, e.Position.Y, e.Position.Z)).ToList();
        var outside = new CellMesh();
        var opaque = new CellMesh();
        var glass = new CellMesh();
        foreach (var m in b.Modules.Where(m => (m.Lods & 1) != 0))
            BuildingMeshes.Append(outside, m.Mesh, b.Materials, System.Numerics.Vector3.Zero, 0, (role, c) =>
                role != "glass" && role != "balcony_door" && role != BadBuilding.Generation.Decay.Void
                && !(role is "door" or "frame" && door.Any(d => System.Numerics.Vector3.Distance(d with { Y = 0 }, c with { Y = 0 }) < 1.0f && c.Y < d.Y + 2.6f)));
        BuildingMeshes.Append(opaque, model.Mesh, model.Materials, System.Numerics.Vector3.Zero, 0, (role, _) => !IsGlass(model, role));
        BuildingMeshes.Append(glass, model.Mesh, model.Materials, System.Numerics.Vector3.Zero, 0, (role, _) => IsGlass(model, role));
        foreach (var f in model.Furniture) BuildingMeshes.Append(opaque, f.Shape, model.Materials, System.Numerics.Vector3.Zero);
        return new Built(spec.Id, origin, model, outside, opaque, glass);
    }

    private static bool IsGlass(InteriorModel m, string role) => m.Materials.TryGetValue(role, out var d) && d.Alpha < 1f;

    private void Show(Built b)
    {
        Hide();
        var node = new Node3D { Name = "House", Position = b.Origin };
        AddChild(node);
        node.AddChild(new MeshInstance3D { Name = "Outside", Mesh = BuildingView.ToMesh(b.Outside, _opaque) });
        node.AddChild(new MeshInstance3D { Name = "Rooms", Mesh = BuildingView.ToMesh(b.Inside, _indoor) });
        if (b.Glass.Indices.Count > 0)
            node.AddChild(new MeshInstance3D { Name = "Glass", Mesh = BuildingView.ToMesh(b.Glass, _glass), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        var body = new StaticBody3D { Name = "Physics" };
        foreach (var c in b.Model.Colliders)
        {
            var x = new Vector3(c.AxisX.X, c.AxisX.Y, c.AxisX.Z);
            var y = new Vector3(c.AxisY.X, c.AxisY.Y, c.AxisY.Z);
            body.AddChild(new CollisionShape3D
            {
                Shape = new BoxShape3D { Size = new Vector3(c.Half.X, c.Half.Y, c.Half.Z) * 2 },
                Transform = new Transform3D(new Basis(x, y, x.Cross(y)), new Vector3(c.Centre.X, c.Centre.Y, c.Centre.Z)),
            });
        }
        node.AddChild(body);
        _buildings.SetLive(b.Id, true);
        _live = new Live(b.Id, b.Origin, b.Model, node);
        GD.Print($"[houses] {b.Id} live: {b.Model.Rooms.Count} rooms, {b.Model.Furniture.Count} pieces, {b.Model.Colliders.Count} colliders");
    }

    private void Hide()
    {
        if (_live is null) return;
        _buildings.SetLive(_live.Id, false);
        _live.Node.QueueFree();
        _live = null;
    }
}

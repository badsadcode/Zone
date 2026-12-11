using Godot;
using Zone.Terrain;

namespace Zone.Game.World;

/// <summary>
/// Placeholder decks for the bridges the terrain recorded (D11), so the Wierna can be crossed: a ramp up from each
/// bank's road and a level span at the recorded deck height. Real bridges (BadBuilding or hand-made) replace these.
/// </summary>
public static class BridgeDecks
{
    public const float Width = 8f, Thickness = 1.0f, Ramp = 14f;

    public static Node3D Build(BakedManifest m, TerrainView terrain)
    {
        var root = new Node3D { Name = "Bridges" };
        var concrete = new StandardMaterial3D { AlbedoColor = new Color(0.55f, 0.54f, 0.5f), Roughness = 0.9f };
        foreach (var b in m.Bridges)
        {
            if (b.Kind != "bridge") continue;
            var from = new Vector3((float)b.From[0], 0, (float)b.From[1]);
            var to = new Vector3((float)b.To[0], 0, (float)b.To[1]);
            var dir = (to - from).Normalized();
            var a = from - dir * Ramp;
            var c = to + dir * Ramp;
            a.Y = terrain.HeightAt(a.X, a.Z);
            c.Y = terrain.HeightAt(c.X, c.Z);
            float deck = Mathf.Max((float)b.Deck, Mathf.Max(a.Y, c.Y));
            from.Y = to.Y = deck;
            var bridge = new Node3D { Name = $"Bridge_{b.RoadId}_{b.RiverId}" };
            bridge.AddChild(Slab(a, from, concrete));
            bridge.AddChild(Slab(from, to, concrete));
            bridge.AddChild(Slab(to, c, concrete));
            root.AddChild(bridge);
        }
        return root;
    }

    /// <summary>A slab whose top surface runs from <paramref name="p"/> to <paramref name="q"/>.</summary>
    private static StaticBody3D Slab(Vector3 p, Vector3 q, Material material)
    {
        var basis = Basis.LookingAt(q - p, Vector3.Up);
        var centre = (p + q) / 2 - basis.Y * (Thickness / 2);
        // A little longer than the segment so joints have no gaps.
        var size = new Vector3(Width, Thickness, p.DistanceTo(q) + 0.6f);
        var body = new StaticBody3D { Transform = new Transform3D(basis, centre) };
        body.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = size, Material = material } });
        body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = size } });
        return body;
    }
}

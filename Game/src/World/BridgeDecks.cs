using System.Collections.Generic;
using Godot;
using Zone.Terrain;

namespace Zone.Game.World;

/// <summary>
/// Placeholder decks for the bridges the terrain recorded (D11), so the Wierna can be crossed: one continuous slab,
/// a ramp up from each bank's road and a level span at the recorded deck height. One piece with one trimesh
/// collider: separate boxes left lips at the joints that a 1 m character caught on (D13). Real bridges replace these.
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
            // The ramps start a little under the ground, so there is no step up onto them.
            a.Y = terrain.HeightAt(a.X, a.Z) - 0.05f;
            c.Y = terrain.HeightAt(c.X, c.Z) - 0.05f;
            float deck = Mathf.Max((float)b.Deck, Mathf.Max(a.Y, c.Y));
            from.Y = to.Y = deck;

            var mesh = Slab([a, from, to, c], dir, concrete);
            var body = new StaticBody3D { Name = $"Bridge_{b.RoadId}_{b.RiverId}" };
            body.AddChild(new MeshInstance3D { Mesh = mesh });
            body.AddChild(new CollisionShape3D { Shape = mesh.CreateTrimeshShape() });
            root.AddChild(body);
        }
        return root;
    }

    /// <summary>A slab whose top runs through <paramref name="path"/> (deck centre line), Width wide, Thickness deep.</summary>
    private static ArrayMesh Slab(IReadOnlyList<Vector3> path, Vector3 dir, Material material)
    {
        var side = new Vector3(-dir.Z, 0, dir.X) * (Width / 2);
        var down = Vector3.Down * Thickness;
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        st.SetMaterial(material);
        void Quad(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3)
        {
            // Two triangles, wound so the face points the way the caller laid the corners out (clockwise = front).
            st.AddVertex(p0); st.AddVertex(p1); st.AddVertex(p2);
            st.AddVertex(p0); st.AddVertex(p2); st.AddVertex(p3);
        }
        for (int i = 0; i + 1 < path.Count; i++)
        {
            Vector3 p = path[i], q = path[i + 1];
            Vector3 pl = p - side, pr = p + side, ql = q - side, qr = q + side;
            Quad(pl, ql, qr, pr);                                  // top
            Quad(pr + down, qr + down, ql + down, pl + down);      // bottom
            Quad(pl + down, ql + down, ql, pl);                    // left side
            Quad(pr, qr, qr + down, pr + down);                    // right side
        }
        Vector3 s = path[0], e = path[^1];
        Quad(s - side, s + side, s + side + down, s - side + down); // end caps
        Quad(e + side, e - side, e - side + down, e + side + down);
        st.GenerateNormals();
        return st.Commit();
    }
}

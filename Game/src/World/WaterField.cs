using Godot;
using Zone.Terrain;

namespace Zone.Game.World;

/// <summary>
/// One terrain tile's water as the river shader reads it (D22), packed like Tom's River project (its FieldTextures.cs):
///   flow_tex  (RGBA float): current x, current z, depth, foam
///   shape_tex (RGBA float): water surface, signed shore distance (negative in the water), ground height, calm
/// on the terrain's 4 m grid, sampled at uv = (local.xz / cell + 0.5) / size with local = tile-local position.
/// </summary>
public static class WaterField
{
    /// <param name="level">The tile's water level per sample, dry samples already given their wet neighbour's.</param>
    /// <param name="ground">The tile's ground heights per sample.</param>
    public static void Apply(ShaderMaterial m, float[] level, float[] ground, WaterFlow? flow, int tx, int tz, int samples, float cell)
    {
        int n = samples, cellsPerTile = samples - 1;
        var a = new float[n * n * 4];
        var b = new float[n * n * 4];
        for (int j = 0; j < n; j++)
        for (int i = 0; i < n; i++)
        {
            int k = j * n + i;
            float vx = 0, vz = 0, shore = -10, calm = 1;
            if (flow is not null)
            {
                int g = (tz * cellsPerTile + j) * flow.Size + tx * cellsPerTile + i;
                vx = flow.VelX[g]; vz = flow.VelZ[g]; shore = flow.Shore[g]; calm = flow.Calm[g];
            }
            float depth = level[k] - ground[k];
            a[k * 4] = vx;
            a[k * 4 + 1] = vz;
            a[k * 4 + 2] = depth;
            a[k * 4 + 3] = 0;   // no whitewater in the basin's slow rivers; the shader adds the lap line at the banks
            b[k * 4] = level[k];
            b[k * 4 + 1] = shore;
            b[k * 4 + 2] = ground[k];
            b[k * 4 + 3] = calm;
        }
        m.SetShaderParameter("flow_tex", Texture(a, n));
        m.SetShaderParameter("shape_tex", Texture(b, n));
        m.SetShaderParameter("field_size", new Vector2(n, n));
        m.SetShaderParameter("field_cell", cell);
    }

    private static ImageTexture Texture(float[] data, int n)
    {
        var bytes = new byte[data.Length * 4];
        System.Buffer.BlockCopy(data, 0, bytes, 0, bytes.Length);
        return ImageTexture.CreateFromImage(Image.CreateFromData(n, n, false, Image.Format.Rgbaf, bytes));
    }

    /// <summary>The river material's shared part: Tom's procedural ripples and foam, and the water's look
    /// (content/water/water.json).</summary>
    public static ShaderMaterial Base(WaterLook? look = null)
    {
        var m = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/river.gdshader") };
        m.SetShaderParameter("ripple_large", ProceduralTextures.WaterNormals(512, 11, 4, 7f));
        m.SetShaderParameter("ripple_small", ProceduralTextures.WaterNormals(512, 23, 8, 10f));
        m.SetShaderParameter("foam_tex", ProceduralTextures.Foam(512, 37));
        if (look is not null)
        {
            m.SetShaderParameter("absorption", new Vector3((float)look.Absorption[0], (float)look.Absorption[1], (float)look.Absorption[2]));
            m.SetShaderParameter("scatter_color", new Color((float)look.Scatter[0], (float)look.Scatter[1], (float)look.Scatter[2]));
            m.SetShaderParameter("scatter_density", (float)look.Density);
            m.SetShaderParameter("turbidity", (float)look.Turbidity);
        }
        return m;
    }
}

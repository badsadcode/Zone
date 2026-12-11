using System;
using System.Collections.Generic;
using Godot;
using Zone.Sky;

namespace Zone.Game.Atmosphere;

/// <summary>
/// Lightning strikes (D16): timing from the weather's rate (plus the surge's), a branching bolt drawn as glowing
/// ribbons that flicker in a few pulses, a flash that lights the ground and the clouds, and thunder later by distance.
/// </summary>
public partial class LightningController : Node3D
{
    public const float CloudBase = 1400f;      // bolts start this far above the ground they hit
    public const double MinDistance = 250, MaxDistance = 3500;

    /// <summary>Strikes per minute right now (the atmosphere sets it).</summary>
    public double Rate { get; set; }
    /// <summary>Sky flash 0..1 for the sky shader and fog this frame.</summary>
    public float Flash { get; private set; }
    /// <summary>Direction from the camera toward the brightest strike, for the sky's flash.</summary>
    public Vector3 FlashDirection { get; private set; } = new(0, 0.3f, -1);
    /// <summary>Ground height for placing strikes.</summary>
    public Func<double, double, float>? Ground { get; set; }
    public int Strikes { get; private set; }

    private readonly Random _rng = new(2026);
    private double _untilNext = 3;
    private readonly List<Active> _active = new();
    private Thunder _thunder = null!;
    private StandardMaterial3D _boltMaterial = null!;

    private sealed class Active
    {
        public Node3D Node = null!;
        public OmniLight3D Light = null!;
        public double Age;
        public double[] Pulses = [];   // start times of the flicker pulses
        public float Intensity;
        public Vector3 Centre;
    }

    public override void _Ready()
    {
        _thunder = new Thunder { Name = "Thunder" };
        AddChild(_thunder);
        _boltMaterial = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            AlbedoColor = new Color(0.85f, 0.9f, 1.0f),
            EmissionEnabled = true, Emission = new Color(0.75f, 0.85f, 1.0f), EmissionEnergyMultiplier = 22f,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            VertexColorUseAsAlbedo = true,   // branches fade through their vertex alpha
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            NoDepthTest = false,
            DisableFog = true,   // a bolt cuts through the haze
        };
    }

    /// <summary>A strike now, at an offset from the camera (or random); for tests and the surge's finale.</summary>
    public void Strike(Vector3 around, (double X, double Z)? offset = null, float intensity = 1f)
    {
        var (dx, dz) = offset ?? Lightning.StrikeOffset(_rng, MinDistance, MaxDistance);
        float gx = around.X + (float)dx, gz = around.Z + (float)dz;
        float gy = Ground?.Invoke(gx, gz) ?? 0f;
        var ground = new Vector3(gx, gy, gz);
        var top = ground + new Vector3((float)(_rng.NextDouble() - 0.5) * 300, CloudBase, (float)(_rng.NextDouble() - 0.5) * 300);
        var bolt = Lightning.MakeBolt(_rng.Next(), ToNumerics(top), ToNumerics(ground));

        var node = new Node3D { Name = $"Bolt_{Strikes}" };
        node.AddChild(new MeshInstance3D { Mesh = BoltMesh(bolt, around), MaterialOverride = _boltMaterial, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        var light = new OmniLight3D
        {
            Position = ground + Vector3.Up * 200, OmniRange = 2500, OmniAttenuation = 0.6f,
            LightColor = new Color(0.78f, 0.85f, 1.0f), LightEnergy = 0, ShadowEnabled = false,
        };
        node.AddChild(light);
        AddChild(node);

        int pulses = 2 + _rng.Next(3);
        var times = new double[pulses];
        for (int i = 1; i < pulses; i++) times[i] = times[i - 1] + 0.05 + _rng.NextDouble() * 0.12;
        _active.Add(new Active { Node = node, Light = light, Pulses = times, Intensity = intensity, Centre = (top + ground) / 2 });

        double distance = Math.Sqrt(dx * dx + dz * dz);
        _thunder.Queue(distance, intensity);
        Strikes++;
        GD.Print($"[lightning] strike {Strikes} at {distance:0} m; thunder in {distance / Lightning.SpeedOfSound:0.0} s");
    }

    public override void _Process(double delta)
    {
        var cam = GetViewport().GetCamera3D();
        if (cam is null) return;
        _untilNext -= delta;
        if (_untilNext <= 0)
        {
            if (Rate > 0.01) Strike(cam.GlobalPosition);
            _untilNext = Lightning.NextDelay(_rng, Math.Max(Rate, 0.01));
        }

        Flash = 0;
        for (int i = _active.Count - 1; i >= 0; i--)
        {
            var a = _active[i];
            a.Age += delta;
            // Each pulse: instant on, fast decay. The bolt is visible while any pulse is bright.
            float bright = 0;
            foreach (var p in a.Pulses)
                if (a.Age >= p) bright = Math.Max(bright, (float)Math.Exp(-(a.Age - p) * 14));
            bright *= a.Intensity;
            a.Node.Visible = bright > 0.04f;
            a.Light.LightEnergy = bright * 40f;
            if (bright > Flash) FlashDirection = (a.Centre - cam.GlobalPosition).Normalized();
            Flash = Math.Max(Flash, bright);
            if (a.Age > a.Pulses[^1] + 0.6)
            {
                a.Node.QueueFree();
                _active.RemoveAt(i);
            }
        }
    }

    /// <summary>The bolt as flat ribbons turned toward where the viewer stands (strikes last a fraction of a second).</summary>
    private static ArrayMesh BoltMesh(Bolt bolt, Vector3 viewer)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        foreach (var s in bolt.Segments)
        {
            var a = ToGodot(s.A);
            var b = ToGodot(s.B);
            var along = (b - a).Normalized();
            var toViewer = (viewer - (a + b) / 2).Normalized();
            var side = along.Cross(toViewer).Normalized() * (3.0f * s.Width + 0.5f);
            var c = new Color(1, 1, 1, Mathf.Clamp(0.35f + s.Width, 0f, 1f));
            st.SetColor(c);
            st.AddVertex(a - side); st.AddVertex(b - side); st.AddVertex(b + side);
            st.AddVertex(a - side); st.AddVertex(b + side); st.AddVertex(a + side);
        }
        return st.Commit();
    }

    private static System.Numerics.Vector3 ToNumerics(Vector3 v) => new(v.X, v.Y, v.Z);
    private static Vector3 ToGodot(System.Numerics.Vector3 v) => new(v.X, v.Y, v.Z);
}

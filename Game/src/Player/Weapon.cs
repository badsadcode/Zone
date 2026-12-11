using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;

namespace Zone.Game.Player;

/// <summary>
/// The gun in your hands (D27). BadGun's weapons (Game/assets/guns, one arsenal per style: tools/guns/make_guns.cmd)
/// hang off the eye like any first-person gun, so the view stays steady while the body animates; the body's hands are
/// pulled onto the gun's grip sockets by <see cref="ArmsIK"/>. Right mouse aims (the gun's ADS socket slides to the
/// eye), left mouse fires: a hitscan ray from the eye, recoil on a spring, the gun's own Fire clip, a muzzle flash and
/// a mark where it hit. 1–6 pick the gun type, F7 the next arsenal, R reloads.
/// </summary>
public partial class Weapon : Node3D
{
    /// <summary>Guns are drawn this much smaller than BadGun makes them (real size): chibi hands (D27).</summary>
    public static float GunScale = 0.6f;
    public static readonly string[] Types = ["pistol", "smg", "rifle", "shotgun", "sniper", "lmg"];

    public string Style { get; private set; } = "";
    public string Type { get; private set; } = "";
    public int Shots { get; private set; }
    public Vector3? LastHit { get; private set; }
    /// <summary>The aim, 0 hip .. 1 down the sights.</summary>
    public float Aim { get; private set; }
    public bool AimHeld { get; set; }
    public Node3D? Gun => _gun;
    /// <summary>How far the right hand is from the grip after the IK ran (m), or null without a body: for tests.</summary>
    public float? HandGap { get; private set; }

    private PlayerController _player = null!;
    private ArmsIK? _ik;
    private readonly List<string> _styles = new();
    private readonly Dictionary<(string Style, string Type), string> _files = new();
    private Node3D? _gun;
    private AnimationPlayer? _gunAnim;
    private readonly Dictionary<string, Vector3> _sockets = new();
    private float _cooldown, _kick, _kickVel, _pitchKick, _flashTime;
    private OmniLight3D? _flash;
    private AudioStreamPlayer3D? _bang;
    private float _baseFov;
    private float _magnification = 1;
    private CanvasLayer? _scopeLayer;
    private ColorRect? _scope;

    // Per type: rounds per minute, automatic, recoil strength, pellets.
    private static readonly Dictionary<string, (float Rpm, bool Auto, float Recoil, int Pellets)> Handling = new()
    {
        ["pistol"] = (360, false, 0.6f, 1), ["smg"] = (800, true, 0.35f, 1), ["rifle"] = (600, true, 0.55f, 1),
        ["shotgun"] = (70, false, 1.4f, 8), ["sniper"] = (45, false, 1.6f, 1), ["lmg"] = (700, true, 0.6f, 1),
    };

    /// <summary>Hip position of the trigger hand (camera space, at 1 m tall): low and right, within a chibi arm's reach.</summary>
    private static readonly Vector3 Hip = new(0.07f, -0.20f, -0.05f);

    public void Setup(PlayerController player, ArmsIK? ik)
    {
        _player = player;
        _ik = ik;
        foreach (var style in Dirs("res://assets/guns"))
            foreach (var faction in Dirs($"res://assets/guns/{style}"))
            {
                var dir = $"res://assets/guns/{style}/{faction}";
                foreach (var f in DirAccess.GetFilesAt(dir).Where(f => f.EndsWith(".glb")))
                    if (Types.FirstOrDefault(t => f.EndsWith($"-{t}.glb")) is { } t) _files[(style, t)] = $"{dir}/{f}";
                if (!_styles.Contains(style)) _styles.Add(style);
            }
        _styles.Sort(StringComparer.Ordinal);
        _flash = new OmniLight3D { LightColor = new Color(1f, 0.75f, 0.45f), OmniRange = 6, LightEnergy = 3, ShadowEnabled = false, Visible = false };
        AddChild(_flash);
        _bang = new AudioStreamPlayer3D { Stream = Gunshot(), MaxDistance = 400, UnitSize = 8 };
        AddChild(_bang);
        _baseFov = player.Eye.Fov;
        // A magnifying optic, fully aimed: the gun hides and this takes over the screen (D27).
        _scopeLayer = new CanvasLayer { Layer = 5, Visible = false };
        _scope = new ColorRect { Material = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/scope.gdshader") } };
        _scope.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _scope.MouseFilter = Control.MouseFilterEnum.Ignore;
        _scopeLayer.AddChild(_scope);
        AddChild(_scopeLayer);
        // The hand's pose is only final after the skeleton's modifiers (the IK) ran: measure it then.
        if (player.Body?.Skeleton is { } sk && sk.FindBone("RightHand") is var rh && rh >= 0)
            sk.SkeletonUpdated += () =>
            {
                if (_gun is not null) HandGap = (sk.GlobalTransform * sk.GetBoneGlobalPose(rh).Origin - Socket("SOCKET_Hand_Grip")).Length();
            };
        GD.Print($"[weapon] {_files.Count} guns in {_styles.Count} arsenals: {string.Join(", ", _styles)}");
    }

    public bool Equip(string style, string type)
    {
        if (!_files.TryGetValue((style, type), out var path)) return false;
        _gun?.QueueFree();
        var scene = GD.Load<PackedScene>(path).Instantiate<Node3D>();
        // BadGun: +Z is the muzzle, the origin the trigger hand. Turned to the camera's -Z, made chibi-sized.
        scene.Basis = new Basis(Vector3.Up, Mathf.Pi).Scaled(Vector3.One * GunScale * _player.Height);
        // No shadow: it would barely show under the eye, and its ~18 parts drawn into every shadow cascade cost ~1 ms.
        foreach (var mi in FindAll<GeometryInstance3D>(scene)) mi.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        // BadGun's glass (MAT_Glass: lenses, sights) comes opaque; seen through, an aimed scope shows the world.
        foreach (var mi in FindAll<MeshInstance3D>(scene))
            for (int i = 0; i < mi.Mesh.GetSurfaceCount(); i++)
                if (mi.Mesh.SurfaceGetMaterial(i) is BaseMaterial3D m && m.ResourceName.Contains("Glass", StringComparison.OrdinalIgnoreCase))
                {
                    var glass = (BaseMaterial3D)m.Duplicate();
                    glass.Transparency = BaseMaterial3D.TransparencyEnum.Alpha;
                    glass.AlbedoColor = glass.AlbedoColor with { A = 0.12f };
                    glass.Roughness = 0.05f;
                    glass.CullMode = BaseMaterial3D.CullModeEnum.Back;
                    mi.SetSurfaceOverrideMaterial(i, glass);
                }
        AddChild(scene);
        _gun = scene;
        _gunAnim = FindAll<AnimationPlayer>(scene).FirstOrDefault();
        _sockets.Clear();
        var manifest = path[..^4] + ".json";
        _magnification = 1;
        using (var doc = JsonDocument.Parse(FileAccess.GetFileAsString(manifest)))
        {
            foreach (var s in doc.RootElement.GetProperty("sockets").EnumerateArray())
            {
                var p = s.GetProperty("position");
                _sockets[s.GetProperty("name").GetString()!] = new Vector3(p[0].GetSingle(), p[1].GetSingle(), p[2].GetSingle());
            }
            if (doc.RootElement.TryGetProperty("loadout", out var lo))
                foreach (var slot in lo.GetProperty("slots").EnumerateArray())
                    if (slot.GetProperty("slot").GetString() == "optic" && slot.GetProperty("stats").TryGetProperty("magnification", out var mag))
                        _magnification = Math.Max(1, mag.GetSingle());
        }
        Style = style; Type = type;
        if (_player.Body is { } body) body.Armed = true;
        return true;
    }

    /// <summary>A socket of the gun in global space (manifest positions are in the gun's own frame).</summary>
    public Vector3 Socket(string name) => _gun!.GlobalTransform * _sockets.GetValueOrDefault(name);

    public override void _Process(double delta)
    {
        if (_gun is null) return;
        float dt = (float)delta;
        bool keys = _player.Eye.Current && Input.MouseMode == Input.MouseModeEnum.Captured;
        if (keys)
        {
            for (int i = 0; i < Types.Length; i++)
                if (Input.IsPhysicalKeyPressed(Key.Key1 + i) && Type != Types[i]) Equip(Style, Types[i]);
            AimHeld = Input.IsMouseButtonPressed(MouseButton.Right);
        }
        Aim = Mathf.MoveToward(Aim, AimHeld ? 1 : 0, dt * 5);
        float a = Aim * Aim * (3 - 2 * Aim);
        // Where the gun sits: the trigger hand at the hip, or the ADS socket at the eye.
        float k = GunScale * _player.Height;
        var ads = _sockets.GetValueOrDefault("SOCKET_ADS");
        var adsPos = new Vector3(ads.X * k, -ads.Y * k, ads.Z * k);   // the gun is turned 180° about Y
        var pos = Hip * _player.Height * (1 - a) + adsPos * a;
        // Recoil: a spring pushes the gun back toward you and tips it up.
        _kickVel += (-_kick * 220f - _kickVel * 22f) * dt;
        _kick += _kickVel * dt;
        _pitchKick = Mathf.MoveToward(_pitchKick, 0, dt * 0.9f);
        Position = pos + new Vector3(0, _kick * 0.15f, _kick);
        Rotation = new Vector3(_kick * 2.5f, 0, 0);
        // Zoom: the optic's magnification when looking through it (iron sights and red dots a little).
        bool scoped = _magnification > 1.5f && Aim > 0.92f;
        float zoom = _magnification > 1.5f ? _magnification : 1.35f;
        _player.Eye.Fov = Mathf.RadToDeg(2 * Mathf.Atan(Mathf.Tan(Mathf.DegToRad(_baseFov) / 2) / Mathf.Lerp(1, zoom, a)));
        _gun.Visible = !scoped;
        if (_scopeLayer is not null) _scopeLayer.Visible = scoped;
        if (scoped && _scope?.Material is ShaderMaterial sm)
            sm.SetShaderParameter("aspect", GetViewport().GetVisibleRect().Size.X / Math.Max(1, GetViewport().GetVisibleRect().Size.Y));

        _cooldown -= dt;
        var (rpm, auto, _, _) = Handling[Type];
        bool trigger = keys && (auto ? Input.IsMouseButtonPressed(MouseButton.Left) : _clicked);
        _clicked = false;
        if (trigger && _cooldown <= 0) { Fire(); _cooldown = 60f / rpm; }
        if (keys && Input.IsPhysicalKeyPressed(Key.R) && _gunAnim?.HasAnimation("Reload") == true && !_gunAnim.IsPlaying()) _gunAnim.Play("Reload");

        _flashTime -= dt;
        if (_flash is not null)
        {
            // Hidden between shots: an enabled light still costs every pixel in its range, even at zero energy.
            _flash.Visible = _flashTime > 0;
            _flash.LightEnergy = 3f;
            if (_flashTime > 0) _flash.GlobalPosition = Socket("SOCKET_Muzzle");
        }

        // The hands on the gun; elbows down and out.
        if (_ik is not null)
        {
            var b = _player.GlobalTransform.Basis;
            _ik.RightTarget = Socket("SOCKET_Hand_Grip");
            _ik.LeftTarget = Socket(_sockets.ContainsKey("SOCKET_Hand_Support") ? "SOCKET_Hand_Support" : "SOCKET_Magazine");
            _ik.RightPole = b * new Vector3(1, -1, 0.3f);
            _ik.LeftPole = b * new Vector3(-1, -1, 0.3f);
        }
    }

    private bool _clicked;

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } && _player.Eye.Current) _clicked = true;
        if (e is InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.F7 } && _styles.Count > 0)
            Equip(_styles[(_styles.IndexOf(Style) + 1) % _styles.Count], Type);
    }

    /// <summary>One shot: rays from the eye (pellets spread for a shotgun), recoil, flash, sound, the gun's clip.</summary>
    public void Fire()
    {
        if (_gun is null) return;
        var (_, _, recoil, pellets) = Handling[Type];
        Shots++;
        var eye = _player.Eye.GlobalTransform;
        var space = GetWorld3D().DirectSpaceState;
        var rng = new RandomNumberGenerator { Seed = (ulong)Shots * 7919 };
        float spread = (pellets > 1 ? 0.06f : 0.004f) * (1 - Aim * 0.8f);
        LastHit = null;
        for (int p = 0; p < pellets; p++)
        {
            var dir = (-eye.Basis.Z + eye.Basis.X * rng.RandfRange(-spread, spread) + eye.Basis.Y * rng.RandfRange(-spread, spread)).Normalized();
            var q = PhysicsRayQueryParameters3D.Create(eye.Origin, eye.Origin + dir * 800, exclude: [_player.GetRid()]);
            var hit = space.IntersectRay(q);
            if (hit.Count == 0) continue;
            var at = (Vector3)hit["position"];
            LastHit ??= at;
            Mark(at, (Vector3)hit["normal"]);
        }
        _kickVel += 2.2f * recoil;
        _player.SetPitch(_player.Pitch + 0.012f * recoil * (1 - 0.5f * Aim));
        _flashTime = 0.05f;
        if (_gunAnim?.HasAnimation("Fire") == true) { _gunAnim.Stop(); _gunAnim.Play("Fire"); }
        if (_bang is not null) { _bang.PitchScale = Type switch { "pistol" => 1.3f, "smg" => 1.2f, "shotgun" => 0.7f, "sniper" => 0.8f, "lmg" => 0.9f, _ => 1f }; _bang.Play(); }
    }

    /// <summary>A small dark mark where a shot hit, gone after a while.</summary>
    private void Mark(Vector3 at, Vector3 normal)
    {
        var m = new MeshInstance3D
        {
            Mesh = new SphereMesh { Radius = 0.025f, Height = 0.05f, RadialSegments = 6, Rings = 3 },
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.05f, 0.04f, 0.03f), Roughness = 1 },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        GetTree().Root.AddChild(m);
        m.GlobalPosition = at + normal * 0.005f;
        GetTree().CreateTimer(20).Timeout += m.QueueFree;
    }

    /// <summary>A gunshot made in code: a sharp noise crack over a low thump, ~0.4 s (no sound assets yet).</summary>
    private static AudioStreamWav Gunshot()
    {
        const int rate = 22050, n = rate * 2 / 5;
        var data = new byte[n * 2];
        var rng = new Random(7);
        float lp = 0;
        for (int i = 0; i < n; i++)
        {
            float t = (float)i / rate;
            float noise = (float)(rng.NextDouble() * 2 - 1);
            lp += (noise - lp) * 0.25f;
            float crack = noise * MathF.Exp(-t * 60) * 0.9f;
            float body = lp * MathF.Exp(-t * 9) * 0.8f;
            float thump = MathF.Sin(2 * MathF.PI * 70 * t) * MathF.Exp(-t * 18) * 0.7f;
            short s = (short)(Math.Clamp(crack + body + thump, -1, 1) * 30000);
            data[i * 2] = (byte)(s & 0xFF); data[i * 2 + 1] = (byte)((s >> 8) & 0xFF);
        }
        return new AudioStreamWav { Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = rate, Stereo = false, Data = data };
    }

    private static IEnumerable<string> Dirs(string path) => DirAccess.DirExistsAbsolute(path) ? DirAccess.GetDirectoriesAt(path) : [];

    private static IEnumerable<T> FindAll<T>(Node n) where T : Node
    {
        if (n is T t) yield return t;
        foreach (var c in n.GetChildren())
            foreach (var x in FindAll<T>(c)) yield return x;
    }
}

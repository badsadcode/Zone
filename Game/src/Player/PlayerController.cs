using System;
using Godot;
using Zone.Game.World;

namespace Zone.Game.Player;

/// <summary>
/// First-person walker for the basin (M1): walk, sprint, crouch, jump, wade and swim. Mouse look (captured; Esc frees
/// the mouse, a click takes it back). Keys are physical (WASD layout on any keyboard).
/// <see cref="Autopilot"/> drives it without a human, for headless tests.
/// </summary>
public partial class PlayerController : CharacterBody3D
{
    // The player is the size BadCharacters makes the characters (D7): set from a measured model with SizeFrom,
    // before the node enters the tree. Defaults: Tom's models, 1.00 m (eyes 0.86 m, shoulders ±0.125 m).
    public float Height { get; private set; } = 1.0f;
    public float CrouchHeight { get; private set; } = 0.70f;
    public float Radius { get; private set; } = 0.22f;
    public float EyeBelowTop { get; private set; } = 0.14f;
    /// <summary>The eye sits at the front of the (big, chibi) head, not its middle: looking down then clears the
    /// collar and shows your body (D26).</summary>
    public float EyeForward { get; private set; } = 0.13f;
    public float WalkSpeed { get; private set; } = 3.0f;
    public float SprintSpeed { get; private set; } = 5.5f;
    public float CrouchSpeed { get; private set; } = 1.4f;
    public float SwimSpeed { get; private set; } = 1.8f;
    public float JumpSpeed { get; private set; } = 3.5f;
    public float SwimDepth { get; private set; } = 0.6f;   // water deeper than this over the feet: swimming
    public const float Gravity = 9.81f, Acceleration = 12f, AirControl = 2.5f;

    /// <summary>
    /// Size the walker from a BadCharacters model (drawn at the game's height, D7). Speeds are a person's, not scaled:
    /// walk 3.5, sprint 6, crouch 1.6, swim 1.8 m/s, a 0.6 m jump (tuning knobs).
    /// </summary>
    public void SizeFrom(Zone.Characters.CharacterMetrics m)
    {
        float h = (float)m.Height;
        Height = h;
        EyeBelowTop = (float)(m.Height - m.Eye);
        EyeForward = 0.13f * (float)m.Height;
        CrouchHeight = 0.70f * h;
        Radius = Mathf.Clamp((float)m.ShoulderHalfWidth + 0.09f * h, 0.12f, 0.5f);
        WalkSpeed = 3.5f; SprintSpeed = 6.0f; CrouchSpeed = 1.6f; SwimSpeed = 1.8f;
        JumpSpeed = 3.4f;
        SwimDepth = 0.6f * h;
    }

    [Export] public float LookSensitivity = 0.0025f;

    public TerrainView? Terrain { get; set; }
    /// <summary>Movement input (x right, y forward, each -1..1) used instead of the keyboard when set.</summary>
    public Vector2? Autopilot { get; set; }
    public bool Swimming { get; private set; }
    public bool Crouching => _crouching;
    /// <summary>Sets the look's pitch (radians, up positive), as the mouse would.</summary>
    public void SetPitch(float radians)
    {
        _pitch = Mathf.Clamp(radians, -1.5f, 1.5f);
        Eye.Rotation = new Vector3(_pitch, 0, 0);
    }
    /// <summary>The player's own body (D26), when a character model was found.</summary>
    public PlayerBody? Body { get; set; }
    /// <summary>The gun on the eye (D27), set before the player enters the tree.</summary>
    public Weapon? WeaponMount { get; set; }
    /// <summary>The look's pitch (radians, up positive).</summary>
    public float Pitch => _pitch;
    public Camera3D Eye { get; private set; } = null!;

    private CollisionShape3D _shape = null!;
    private CapsuleShape3D _capsule = null!;
    private float _pitch;
    private bool _crouching;
    private bool _settled;

    public override void _Ready()
    {
        _capsule = new CapsuleShape3D { Radius = Radius, Height = Height };
        _shape = new CollisionShape3D { Shape = _capsule, Position = new Vector3(0, Height / 2, 0) };
        AddChild(_shape);
        Eye = new Camera3D { Position = new Vector3(0, Height - EyeBelowTop, -EyeForward), Near = 0.03f, Far = 20000f, Fov = 75 };
        AddChild(Eye);
        FloorMaxAngle = Mathf.DegToRad(46);
        FloorSnapLength = 0.6f;
        FloorStopOnSlope = true;
        if (Autopilot is null && CaptureMouse) Capture();
    }

    /// <summary>False for unattended runs (screenshots): the real mouse must not turn the view.</summary>
    public bool CaptureMouse { get; set; } = true;
    private bool _skipMotion;

    /// <summary>Capturing warps the cursor to the centre, which arrives as one big motion: ignore it.</summary>
    private void Capture()
    {
        Input.MouseMode = Input.MouseModeEnum.Captured;
        _skipMotion = true;
    }

    /// <summary>Turns the body to face a compass heading: 0 = north (-Z), 90 = east (+X).</summary>
    public void FaceHeading(float degrees) => Rotation = new Vector3(0, -Mathf.DegToRad(degrees), 0);

    public override void _UnhandledInput(InputEvent e)
    {
        if (!Eye.Current) return;
        if (e is InputEventKey { Pressed: true, PhysicalKeycode: Key.Escape }) Input.MouseMode = Input.MouseModeEnum.Visible;
        if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } && CaptureMouse) Capture();
        if (e is InputEventMouseMotion motion && Input.MouseMode == Input.MouseModeEnum.Captured)
        {
            if (_skipMotion) { _skipMotion = false; return; }
            RotateY(-motion.Relative.X * LookSensitivity);
            _pitch = Mathf.Clamp(_pitch - motion.Relative.Y * LookSensitivity, -1.5f, 1.5f);
            Eye.Rotation = new Vector3(_pitch, 0, 0);
        }
    }

    public override void _PhysicsProcess(double delta)
    {
        float dt = (float)delta;
        // No collider under us yet (it arrives in a frame or two): hold still rather than fall through (JustBad D14).
        if (Terrain is not null && !Terrain.HasCollision(GlobalPosition.X, GlobalPosition.Z))
        {
            Velocity = Vector3.Zero;
            return;
        }

        // First frame on solid ground: stand on whatever is really there (a bridge deck, a roof), not the terrain.
        if (!_settled)
        {
            _settled = true;
            var from = GlobalPosition with { Y = GlobalPosition.Y + 500 };
            var hit = GetWorld3D().DirectSpaceState.IntersectRay(PhysicsRayQueryParameters3D.Create(from, GlobalPosition with { Y = GlobalPosition.Y - 50 }, exclude: [GetRid()]));
            if (hit.Count > 0) GlobalPosition = (Vector3)hit["position"] + Vector3.Up * 0.05f;
        }

        bool keys = Autopilot is null && Eye.Current;
        Vector2 input = Autopilot ?? (keys ? KeyAxes() : Vector2.Zero);
        bool sprint = keys && Input.IsPhysicalKeyPressed(Key.Shift);
        bool jump = keys && Input.IsPhysicalKeyPressed(Key.Space);
        SetCrouch(keys && Input.IsPhysicalKeyPressed(Key.Ctrl));

        float water = Terrain?.WaterAt(GlobalPosition.X, GlobalPosition.Z) ?? float.NaN;
        Swimming = !float.IsNaN(water) && water - GlobalPosition.Y > SwimDepth;

        var basis = GlobalTransform.Basis;
        var wish = (basis.X * input.X - basis.Z * input.Y) with { Y = 0 };
        if (wish.LengthSquared() > 1) wish = wish.Normalized();
        float speed = Swimming ? SwimSpeed : _crouching ? CrouchSpeed : sprint ? SprintSpeed : WalkSpeed;

        var v = Velocity;
        var horizontal = new Vector3(v.X, 0, v.Z);
        float accel = IsOnFloor() || Swimming ? Acceleration : AirControl;
        horizontal = horizontal.Lerp(wish * speed, Math.Min(1, accel * dt));

        if (Swimming)
        {
            // Float with the head out: ease toward the depth where the eyes clear the surface.
            float target = water - SwimDepth + 0.05f;
            v.Y = Mathf.Lerp(v.Y, (target - GlobalPosition.Y) * 2f, Math.Min(1, 4 * dt));
        }
        else if (IsOnFloor())
            v.Y = jump && !_crouching ? JumpSpeed : 0;
        else
            v.Y -= Gravity * dt;

        Velocity = new Vector3(horizontal.X, v.Y, horizontal.Z);
        MoveAndSlide();
    }

    /// <summary>WASD as a movement vector (physical keys: no InputMap needed for a lab).</summary>
    private static Vector2 KeyAxes() =>
        new((Input.IsPhysicalKeyPressed(Key.D) ? 1 : 0) - (Input.IsPhysicalKeyPressed(Key.A) ? 1 : 0),
            (Input.IsPhysicalKeyPressed(Key.W) ? 1 : 0) - (Input.IsPhysicalKeyPressed(Key.S) ? 1 : 0));

    private void SetCrouch(bool want)
    {
        if (want == _crouching) return;
        _crouching = want;
        float h = want ? CrouchHeight : Height;
        _capsule.Height = h;
        _shape.Position = new Vector3(0, h / 2, 0);
        Eye.Position = new Vector3(0, h - EyeBelowTop, -EyeForward);
    }
}


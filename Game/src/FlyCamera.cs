using Godot;

namespace Zone.Game;

/// <summary>Free camera for labs: hold right mouse to look, WASD to move, Q/E down/up, Shift faster, Ctrl slower.</summary>
public partial class FlyCamera : Camera3D
{
    [Export] public float Speed = 400f;
    [Export] public float LookSensitivity = 0.003f;

    public override void _Ready()
    {
        Far = 20000f;
        Near = 0.5f;
        Current = true;
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!Current) return;
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Right } b)
            Input.MouseMode = b.Pressed ? Input.MouseModeEnum.Captured : Input.MouseModeEnum.Visible;

        if (e is InputEventMouseMotion m && Input.MouseMode == Input.MouseModeEnum.Captured)
        {
            var rot = Rotation;
            rot.Y -= m.Relative.X * LookSensitivity;
            rot.X = Mathf.Clamp(rot.X - m.Relative.Y * LookSensitivity, -1.55f, 1.55f);
            Rotation = rot;
        }
    }

    public override void _Process(double delta)
    {
        if (!Current) return;
        var dir = Vector3.Zero;
        if (Input.IsPhysicalKeyPressed(Key.W)) dir -= Basis.Z;
        if (Input.IsPhysicalKeyPressed(Key.S)) dir += Basis.Z;
        if (Input.IsPhysicalKeyPressed(Key.A)) dir -= Basis.X;
        if (Input.IsPhysicalKeyPressed(Key.D)) dir += Basis.X;
        if (Input.IsPhysicalKeyPressed(Key.E)) dir += Vector3.Up;
        if (Input.IsPhysicalKeyPressed(Key.Q)) dir -= Vector3.Up;
        if (dir == Vector3.Zero) return;

        var speed = Speed;
        if (Input.IsPhysicalKeyPressed(Key.Shift)) speed *= 4f;
        if (Input.IsPhysicalKeyPressed(Key.Ctrl)) speed *= 0.1f;
        Position += dir.Normalized() * speed * (float)delta;
    }
}

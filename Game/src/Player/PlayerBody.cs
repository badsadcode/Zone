using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Zone.Game.Player;

/// <summary>
/// The player's own chibi body (D26): true first person. The character model (content/characters, made with
/// BadCharacters) stands at the player's feet, its clips driven by how the player moves; the camera sits in its head,
/// so looking down shows your body and the shadow is yours. An upper-body layer holds the rifle pose (RifleAim) when
/// armed, over whatever the legs are doing.
/// </summary>
public partial class PlayerBody : Node3D
{
    public Skeleton3D? Skeleton { get; private set; }
    public AnimationTree? Tree { get; private set; }
    public bool Armed { get; set; }
    /// <summary>Puts the hands on the gun (D27).</summary>
    public ArmsIK? IK { get; private set; }

    private PlayerController _player = null!;
    private string _state = "";
    private float _armed;

    // Locomotion states and their clips. Speed: the clip's natural pace at 1 m (m/s), for matching the feet.
    private static readonly (string State, string Clip, float Speed)[] States =
    [
        ("idle", "Idle", 0), ("walk", "Walk", 1.3f), ("run", "Run", 3.2f), ("sprint", "Sprint", 4.4f),
        ("back", "WalkBackward", 1.2f), ("left", "StrafeLeft", 1.2f), ("right", "StrafeRight", 1.2f),
        ("crouch", "Crouch", 0), ("crouch_walk", "CrouchWalk", 0.8f), ("crouch_back", "CrouchWalkBackward", 0.7f),
        ("fall", "Fall", 0), ("swim", "Swim", 1.0f),
    ];
    private static readonly string[] UpperBones =
    [
        "Spine", "Chest", "UpperChest", "Neck", "Head", "LeftShoulder", "LeftUpperArm", "LeftLowerArm", "LeftHand",
        "LeftThumbProximal", "RightShoulder", "RightUpperArm", "RightLowerArm", "RightHand", "RightThumbProximal",
    ];

    /// <summary>Loads the model from a .glb outside the project and builds the animation tree. False: no body.</summary>
    public bool Load(string glbPath, PlayerController player, float scale = 1)
    {
        _player = player;
        var doc = new GltfDocument();
        var state = new GltfState();
        if (doc.AppendFromFile(glbPath, state) != Error.Ok || doc.GenerateScene(state) is not Node3D scene)
        {
            GD.PushWarning($"[body] could not load {glbPath}");
            return false;
        }
        // BadCharacters models face +Z (glTF: the toes are at +Z, the right hand at -X); the player looks down -Z.
        scene.RotationDegrees = new Vector3(0, 180, 0);
        // Drawn at the game's character height (D7): BadCharacters makes them 1 m.
        scene.Scale = Vector3.One * scale;
        AddChild(scene);
        Skeleton = Find<Skeleton3D>(scene);
        var anim = Find<AnimationPlayer>(scene);
        if (Skeleton is null || anim is null) { GD.PushWarning("[body] no skeleton or animations"); return false; }
        // The camera sits inside the big chibi head. The drawn body is single-sided, so from inside the head every face
        // of it points away and vanishes; a shadow-only copy with the original (double-sided) material keeps the
        // whole shadow, head included.
        foreach (var mi in FindAll<MeshInstance3D>(scene).ToList())
        {
            var shadow = (MeshInstance3D)mi.Duplicate();
            shadow.CastShadow = GeometryInstance3D.ShadowCastingSetting.ShadowsOnly;
            mi.GetParent().AddChild(shadow);
            mi.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            for (int s = 0; s < mi.Mesh.GetSurfaceCount(); s++)
                if (mi.Mesh.SurfaceGetMaterial(s) is BaseMaterial3D src)
                {
                    var front = (BaseMaterial3D)src.Duplicate();
                    front.CullMode = BaseMaterial3D.CullModeEnum.Back;
                    mi.SetSurfaceOverrideMaterial(s, front);
                }
        }

        // Loop the locomotion clips (glTF has no loop flag).
        var lib = anim.GetAnimationLibrary("");
        foreach (var (_, clip, _) in States.Append(("aim", "RifleAim", 0)))
            if (lib.HasAnimation(clip)) lib.GetAnimation(clip).LoopMode = Animation.LoopModeEnum.Linear;

        var blend = new AnimationNodeBlendTree();
        var loco = new AnimationNodeTransition { XfadeTime = 0.2f };
        int input = 0;
        foreach (var (st, clip, _) in States)
        {
            if (!lib.HasAnimation(clip)) continue;
            loco.AddInput(st);
            blend.AddNode(st, new AnimationNodeAnimation { Animation = clip }, new Vector2(0, input * 80));
            input++;
        }
        blend.AddNode("loco", loco, new Vector2(300, 0));
        int k = 0;
        foreach (var (st, clip, _) in States)
            if (lib.HasAnimation(clip)) blend.ConnectNode("loco", k++, st);
        blend.AddNode("pace", new AnimationNodeTimeScale(), new Vector2(500, 0));
        blend.ConnectNode("pace", 0, "loco");
        // Armed: the upper body takes the rifle pose over the legs.
        blend.AddNode("aim", new AnimationNodeAnimation { Animation = "RifleAim" }, new Vector2(500, 200));
        var upper = new AnimationNodeBlend2 { FilterEnabled = true };
        var skel = Skeleton;
        foreach (var bone in UpperBones)
            if (skel.FindBone(bone) >= 0) upper.SetFilterPath(new NodePath($"{scene.GetPathTo(skel)}:{bone}"), true);
        blend.AddNode("upper", upper, new Vector2(700, 0));
        blend.ConnectNode("upper", 0, "pace");
        blend.ConnectNode("upper", 1, "aim");
        blend.ConnectNode("output", 0, "upper");

        Tree = new AnimationTree { TreeRoot = blend, Active = true };
        scene.AddChild(Tree);
        Tree.AnimPlayer = Tree.GetPathTo(anim);
        Tree.RootNode = Tree.GetPathTo(scene);
        // After the animation: the hands onto the gun (D27).
        IK = new ArmsIK { Name = "ArmsIK" };
        Skeleton.AddChild(IK);
        return true;
    }

    public override void _PhysicsProcess(double delta)
    {
        if (Tree is null) return;
        // Movement in the player's own frame: forward is -Z.
        var local = _player.GlobalTransform.Basis.Inverse() * _player.Velocity;
        float forward = -local.Z, side = local.X, speed = new Vector2(local.X, local.Z).Length();
        string st;
        if (_player.Swimming) st = "swim";
        else if (!_player.IsOnFloor() && _player.Velocity.Y < -1.5f) st = "fall";
        else if (_player.Crouching) st = speed < 0.15f ? "crouch" : forward < -0.1f ? "crouch_back" : "crouch_walk";
        else if (speed < 0.15f) st = "idle";
        else if (forward < -0.3f && Math.Abs(forward) >= Math.Abs(side)) st = "back";
        else if (Math.Abs(side) > Math.Abs(forward) * 1.2f) st = side > 0 ? "right" : "left";
        else st = speed > _player.SprintSpeed * 0.85f ? "sprint" : speed > _player.WalkSpeed * 1.15f ? "run" : "walk";
        if (st != _state)
        {
            Tree.Set("parameters/loco/transition_request", st);
            _state = st;
        }
        // Feet keep pace with the ground: the clip's speed scaled by the character's height.
        float natural = States.First(s => s.State == st).Speed * _player.Height;
        Tree.Set("parameters/pace/scale", natural > 0 ? Mathf.Clamp(speed / natural, 0.5f, 2.2f) : 1f);
        _armed = Mathf.MoveToward(_armed, Armed ? 1 : 0, (float)delta * 4);
        Tree.Set("parameters/upper/blend_amount", _armed);
    }

    private static T? Find<T>(Node n) where T : Node => n as T ?? n.GetChildren().Select(Find<T>).FirstOrDefault(x => x is not null);

    private static IEnumerable<T> FindAll<T>(Node n) where T : Node
    {
        if (n is T t) yield return t;
        foreach (var c in n.GetChildren())
            foreach (var x in FindAll<T>(c)) yield return x;
    }
}

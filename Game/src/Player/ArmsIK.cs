using Godot;

namespace Zone.Game.Player;

// Borrowed from Riverborn (D:\Sage\Riverborn, Game/Canoe/PaddlerIK.cs, commit effec85): its analytic two-bone solver,
// unchanged; the paddle-specific chest twist is left out, and the hands are optional (D27).

/// <summary>
/// Puts the player's hands on the gun (D27). Runs after the animation (a SkeletonModifier3D) and bends each arm with
/// analytic two-bone IK toward a grip target, the elbow toward a pole. Targets are set every frame by the
/// <see cref="Weapon"/> in global space; a hand without a target keeps its animated pose. BadCharacters bones have
/// identity rest rotations, which keeps this simple. A chibi arm is short (~0.21 m at 1 m): a target out of reach
/// gets the arm stretched toward it.
/// </summary>
public partial class ArmsIK : SkeletonModifier3D
{
    public Vector3? LeftTarget, RightTarget;
    /// <summary>Where the elbows should point (global): outward and down.</summary>
    public Vector3 LeftPole, RightPole;

    private int _lu = -1, _ll, _lh, _ru, _rl, _rh;

    public override void _ProcessModificationWithDelta(double delta)
    {
        var sk = GetSkeleton();
        if (sk == null) return;
        if (_lu < 0)
        {
            _lu = sk.FindBone("LeftUpperArm"); _ll = sk.FindBone("LeftLowerArm"); _lh = sk.FindBone("LeftHand");
            _ru = sk.FindBone("RightUpperArm"); _rl = sk.FindBone("RightLowerArm"); _rh = sk.FindBone("RightHand");
            if (_lu < 0 || _ru < 0) { GD.PushError("ArmsIK: arm bones not found"); return; }
        }
        var toSkel = sk.GlobalTransform.AffineInverse();
        if (LeftTarget is { } l) Solve(sk, _lu, _ll, _lh, toSkel * l, toSkel.Basis * LeftPole);
        if (RightTarget is { } r) Solve(sk, _ru, _rl, _rh, toSkel * r, toSkel.Basis * RightPole);
    }

    /// <summary>Two-bone IK in skeleton space: aim the upper arm so the elbow bends toward the pole, then the forearm at the target.</summary>
    private static void Solve(Skeleton3D sk, int upper, int lower, int hand, Vector3 target, Vector3 pole)
    {
        var s = sk.GetBoneGlobalPose(upper).Origin;
        var e = sk.GetBoneGlobalPose(lower).Origin;
        var h = sk.GetBoneGlobalPose(hand).Origin;
        float a = (e - s).Length(), b = (h - e).Length();
        if (a < 1e-4f || b < 1e-4f) return;
        var toT = target - s;
        float d = Mathf.Clamp(toT.Length(), 0.01f, (a + b) * 0.999f);
        var dir = toT.Normalized();
        float cosA = Mathf.Clamp((a * a + d * d - b * b) / (2 * a * d), -1f, 1f);
        var perp = (pole - dir * pole.Dot(dir));
        perp = perp.LengthSquared() < 1e-6f ? dir.Cross(Vector3.Up).Normalized() : perp.Normalized();
        var elbow = s + dir * (a * cosA) + perp * (a * Mathf.Sqrt(1 - cosA * cosA));

        Aim(sk, upper, e - s, elbow - s);
        var e2 = sk.GetBoneGlobalPose(lower).Origin;
        var h2 = sk.GetBoneGlobalPose(hand).Origin;
        Aim(sk, lower, h2 - e2, s + dir * d - e2);
    }

    /// <summary>Rotate a bone (in skeleton space) so its current child direction <paramref name="from"/> points along <paramref name="to"/>.</summary>
    private static void Aim(Skeleton3D sk, int bone, Vector3 from, Vector3 to)
    {
        if (from.LengthSquared() < 1e-8f || to.LengthSquared() < 1e-8f) return;
        var delta = new Quaternion(from.Normalized(), to.Normalized());
        var global = sk.GetBoneGlobalPose(bone);
        var newBasis = new Basis(delta) * global.Basis;
        int parent = sk.GetBoneParent(bone);
        var parentBasis = parent >= 0 ? sk.GetBoneGlobalPose(parent).Basis : Basis.Identity;
        var local = (parentBasis.Inverse() * newBasis).Orthonormalized();
        sk.SetBonePoseRotation(bone, local.GetRotationQuaternion());
    }
}

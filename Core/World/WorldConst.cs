namespace Zone.World;

/// <summary>World-wide constants. The basin is an 8192 m square centred on the origin (D3).</summary>
public static class WorldConst
{
    /// <summary>Edge length of the playable square, in metres.</summary>
    public const double Size = 8192.0;

    /// <summary>Half the edge: the world spans [-HalfSize, +HalfSize] on X and Z.</summary>
    public const double HalfSize = Size / 2.0;
}

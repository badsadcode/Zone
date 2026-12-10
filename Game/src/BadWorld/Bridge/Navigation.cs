#nullable enable   // games may compile this with nullable references off
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;

namespace BadWorld.Bridge;

/// <summary>
/// Where the game's characters can walk: its navigation meshes as the game bakes them (<c>navigation.json</c> in the
/// foundation, optional). BadWORLD shades the walkable area and flags parts cut off from the rest (a bunker nobody can
/// leave, a roof nobody can come down from).
/// <para>Unlike the rest of the foundation, a game may bake this with Tom's saved changes applied (his walls and
/// roofs change where soldiers can go): <see cref="Overrides"/> then says which overrides file, by content hash, so
/// BadWORLD can tell when it's older than his last save.</para>
/// </summary>
public sealed class NavigationSet
{
    public const string FormatId = "badworld.navigation/1";
    public string Format { get; set; } = FormatId;
    /// <summary><see cref="HashOf"/> of the overrides file applied before baking; null: the world as generated.</summary>
    public string? Overrides { get; set; }
    public List<NavMesh> Meshes { get; set; } = new();

    /// <summary>The first 16 hex digits of a file's SHA-256 (null if there's no file): which overrides a bake saw.</summary>
    public static string? HashOf(string path)
    {
        if (!File.Exists(path)) return null;
        using var s = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(s))[..16].ToLowerInvariant();
    }
}

/// <summary>One navigation mesh (one per kind of walker: soldiers, vehicles...), in world space.</summary>
public sealed class NavMesh
{
    public string Id { get; set; } = "default";
    public string? Name { get; set; }
    /// <summary>The walker it was baked for (metres, degrees); shown to Tom, not used.</summary>
    public double? AgentRadius { get; set; }
    public double? AgentHeight { get; set; }
    public double? MaxClimb { get; set; }
    public double? MaxSlope { get; set; }
    /// <summary>x, y, z, x, y, z, ...</summary>
    public float[] Vertices { get; set; } = [];
    /// <summary>Each polygon's vertex indices, in order around it (convex, as Godot and Recast bake them).</summary>
    public List<int[]> Polygons { get; set; } = new();
}

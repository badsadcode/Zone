using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BadWorld.Bridge;
using BadWorld.Godot;
using Godot;
using Zone.Design;
using Zone.Terrain;
using Zone.World;

namespace Zone.Game.BadWorld;

/// <summary>
/// Zone's side of the BadWORLD round-trip (D12): ids, marker types, the export, and Tom's height changes.
/// The kit in Bridge/ and Kit/ is BadWORLD's: never edit it here, re-run its install.ps1.
/// What Zone generates today: terrain (sculptable), rivers, roads and rail (splines), landmarks and traced places
/// (markers). Objects (trees, buildings) join as their generators arrive.
/// </summary>
public static class ZoneBadWorld
{
    public const string Game = "zone";
    public const string World = "wierna";
    public const string OverridesPath = "res://badworld/wierna.overrides.json";

    /// <summary>A named spot from the map pack. Move, delete or add them; the game puts its pin where you leave it.</summary>
    public static readonly MarkerType Landmark = BadWorldMarkers.Define(new MarkerType
    {
        Id = "zone:landmark", Name = "Landmark", Color = "#d94a3a", Shape = MarkerType.Point,
        Description = "A named place from the map pack (works, village, bridge...). The game shows a pin there; later, " +
                      "places are built around them.",
        Fields = [new MarkerField { Name = "label", Label = "Label", Type = "text", Default = "", Help = "Shown above the pin." }],
    });

    /// <summary>
    /// A place traced from the map art. View-only for now: its buildings will be generated from its outline, so moving
    /// the marker alone would mean nothing. Leave a note instead ("make this a ruin", "bigger").
    /// </summary>
    public static readonly MarkerType Place = BadWorldMarkers.Define(new MarkerType
    {
        Id = "zone:place", Name = "Traced place", Color = "#e9e2c8", Shape = MarkerType.Point, Placeable = false,
        Description = "Where the map art shows buildings. Traced, not editable here yet: leave notes on it.",
        Fields =
        [
            new MarkerField { Name = "kind", Label = "Kind", Type = "enum", Default = "settlement", Options = ["settlement", "farmstead"] },
            new MarkerField { Name = "built_m2", Label = "Built area (m²)", Type = "float", Default = "0" },
        ],
    });

    public static string LandmarkId(string id) => $"{Game}:landmark/{id}";
    public static string PlaceId(string recipeId) => $"{Game}:place/{recipeId}";

    /// <summary>The baked terrain's grid, as BadWORLD sees it (and as Tom's sculpting is stored).</summary>
    public static TerrainSpec Grid(BakedManifest m) => new()
    {
        Origin = [-m.SizeM / 2, -m.SizeM / 2], Samples = m.Samples, Spacing = m.Spacing, TilesX = m.Tiles, TilesZ = m.Tiles,
    };

    /// <summary>Load Tom's overrides (before anything is built). No file: the world as generated.</summary>
    public static void Load() => BadWorldOverrides.Load(OverridesPath);

    /// <summary>Tom's height changes on this terrain, or null. Add them wherever the game reads ground height.</summary>
    public static HeightEdits? Heights(BakedManifest m) => BadWorldOverrides.HeightsFor(HeightEdits.GridOf(Grid(m)));

    /// <summary>
    /// <c>--badworld-export=&lt;dir&gt;</c>: write the generated world (never Tom's changes) as a BadWORLD foundation.
    /// Deterministic: two runs give identical files.
    /// </summary>
    public static void Export(BadWorldExporter e, BakedManifest m, string bakedDir, WorldRecipe recipe, MapLayout layout,
                              Func<double, double, float> ground)
    {
        double half = m.SizeM / 2;
        e.Begin(Game, World, "tracer + TerrainGenerator (D10, D11)", new Rect2((float)-half, (float)-half, (float)m.SizeM, (float)m.SizeM),
            note: "Zone: the Wierna Basin, 8192 m centred on the origin; +X east, +Z south (north is -Z), Y up, metres. " +
                  "Terrain is traced from Tom's map art and derived in code; sculpt it here.", north: "-Z");

        string rel = Path.GetRelativePath(e.OutputFolder, bakedDir).Replace('\\', '/');
        var spec = Grid(m);
        spec.Encoding = new HeightEncoding { Type = "uint16-le", Min = m.EncodeBase, Step = m.EncodeStep };
        spec.Height = $"{rel}/{BakedManifest.HeightFile(0, 0).Replace("h_0_0", "h_{x}_{z}")}";
        spec.Water = $"{rel}/{BakedManifest.WaterFile(0, 0).Replace("w_0_0", "w_{x}_{z}")}";
        e.TerrainFiles(spec);

        // Splines: rivers at their banks' height, roads and rail on the ground.
        foreach (var r in recipe.Rivers)
            e.Spline($"{Game}:river/{r.Id}", r.Joins is null ? "river" : "river/brook",
                r.Points.Select(p => new Vector3((float)p[0], ground(p[0], p[1]), (float)p[1])), r.Points.Select(p => (float)p[2]));
        foreach (var road in recipe.Roads)
            e.Spline($"{Game}:road/{road.Id}", $"road/{road.Class}",
                road.Points.Select(p => new Vector3((float)p[0], ground(p[0], p[1]), (float)p[1])), road.Points.Select(_ => (float)road.WidthM));
        foreach (var rail in recipe.Rail)
            e.Spline($"{Game}:rail/{rail.Id}", "rail",
                rail.Points.Select(p => new Vector3((float)p[0], ground(p[0], p[1]), (float)p[1])), rail.Points.Select(_ => (float)rail.WidthM));

        // Markers: spots have a heading at most and no size.
        string[] spot = [Placement.LockTilt, Placement.LockScale];
        e.Writer.NameLayer("landmarks", "Landmarks");
        foreach (var l in layout.Landmarks)
            e.AddMarker("landmarks", LandmarkId(l.Id), Landmark.Id, At(l.X, l.Z, ground),
                Props(("label", Label(l.Id))), null, Label(l.Id), spot);

        e.Writer.NameLayer("places", "Traced places");
        string[] viewOnly = [Placement.LockMove, Placement.LockDelete, Placement.LockTilt, Placement.LockScale];
        foreach (var p in recipe.Places)
            e.AddMarker("places", PlaceId(p.Id), Place.Id, At(p.Centre[0], p.Centre[1], ground),
                Props(("kind", p.Kind), ("built_m2", p.BuiltM2.ToString(System.Globalization.CultureInfo.InvariantCulture))),
                null, p.Landmarks is { Count: > 0 } lm ? string.Join(" + ", lm.Select(Label)) : null, viewOnly);

        // The game adds Tom's height changes to every tile it loads (TerrainView): he can sculpt.
        e.AppliesHeightEdits = true;
        e.Save();
    }

    public static string Label(string id) => char.ToUpperInvariant(id[0]) + id[1..].Replace('_', ' ');

    private static Transform3D At(double x, double z, Func<double, double, float> ground) =>
        BadWorldGodot.Placed(new Vector3((float)x, ground(x, z), (float)z), 0);

    private static IReadOnlyDictionary<string, string> Props(params (string Key, string Value)[] kv) =>
        kv.ToDictionary(p => p.Key, p => p.Value);
}

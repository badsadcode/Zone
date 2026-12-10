using System.Text.Json;
using Zone.World;

namespace Zone.Design;

/// <summary>A named landmark pin from the map pack, in map UV and world space.</summary>
public readonly record struct Landmark(string Id, double U, double V, double X, double Z);

/// <summary>
/// The map pack's <c>layout.json</c>: image size and landmark pins (D5).
/// Parsed from a string so the game (Godot FileAccess) and tools (File.ReadAllText) share it.
/// </summary>
public sealed class MapLayout
{
    public required string Title { get; init; }
    public required int Version { get; init; }
    public required MapFrame Frame { get; init; }
    public required IReadOnlyList<Landmark> Landmarks { get; init; }

    public Landmark Get(string id) =>
        Landmarks.FirstOrDefault(l => l.Id == id) is { Id: not null } l
            ? l
            : throw new KeyNotFoundException($"No landmark '{id}' in map layout '{Title}'.");

    public static MapLayout Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var size = root.GetProperty("size_px");
        var frame = new MapFrame(size[0].GetInt32(), size[1].GetInt32());

        var landmarks = new List<Landmark>();
        if (root.TryGetProperty("landmarks", out var pins))
        {
            foreach (var pin in pins.EnumerateObject())
            {
                double u = pin.Value[0].GetDouble(), v = pin.Value[1].GetDouble();
                var (x, z) = MapFrame.UvToWorld(u, v, frame.WorldSize);
                landmarks.Add(new Landmark(pin.Name, u, v, x, z));
            }
        }

        return new MapLayout
        {
            Title = root.GetProperty("title").GetString() ?? "untitled",
            Version = root.GetProperty("version").GetInt32(),
            Frame = frame,
            Landmarks = landmarks,
        };
    }
}

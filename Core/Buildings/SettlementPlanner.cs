using Zone.Vegetation;
using Zone.World;

namespace Zone.Buildings;

/// <summary>
/// One building to generate (D19): everything BadBuilding needs, in world metres. <see cref="Corners"/> run around the
/// footprint (x, z); <see cref="Ground"/> is the terrain height at each corner; <see cref="Street"/> is the nearest road
/// near the building, if any (BadBuilding turns the front to it). Style, type, levels and preset are BadBuilding's.
/// </summary>
public sealed record BuildingSpec(
    string Id, ulong Seed, string? Place, double X, double Z, double Angle, double Length, double Width,
    string Style, string? Type, int? Levels, string? Preset, int? StartYear,
    IReadOnlyList<(double X, double Z)> Corners, IReadOnlyList<double> Ground,
    IReadOnlyList<(double X, double Z)>? Street, double StreetHalfWidth, double Decay = 0);

/// <summary>
/// Turns the recipe's building sites into buildings (D19). Sites found in the art keep their position and roughly
/// their orientation; their size and type come from the drawn roof (red tiles: a house; grey or dark: a barn or a
/// shed; a big hall: a farm hall; glasshouses where the place has them), shrunk to real sizes. Sites near a road turn
/// square to it. A site that would stand in water, on a road or rail, on a steep slope, or on top of another
/// building is moved off the road if it can be, else dropped. Hand-placed sites are taken as they are.
/// </summary>
public static class SettlementPlanner
{
    /// <summary>How much bigger the art draws buildings than they are.</summary>
    public const double ArtScale = 2.6;
    /// <summary>
    /// Houses and barns are built this much bigger than real (D21): the art draws them 4–5× too big, and at real
    /// size the villages read as empty. Types are still decided on the real size.
    /// </summary>
    public const double Upscale = 1.5;
    public const double RoadClearance = 2.0;     // from the road's edge to the wall
    public const double RailClearance = 6.0;
    public const double MaxGroundFall = 3.5;      // more and the plinth gets silly
    public const double Gap = 1.5;                // between two buildings
    public const double AlignReach = 45;          // turn square to a road this close

    public sealed record Report(int Sites, int Planned, int Moved, int DroppedWater, int DroppedRoad, int DroppedSlope, int DroppedOverlap,
                                IReadOnlyList<string> GuidedDropped);

    public static List<BuildingSpec> Plan(WorldRecipe recipe, IFloraSite site, out Report report)
    {
        var places = recipe.Places.ToDictionary(p => p.Id);
        var roads = recipe.Roads.Select(r => (r.Points, Half: r.WidthM / 2)).ToList();
        var planned = new List<BuildingSpec>();
        int moved = 0, water = 0, road = 0, slope = 0;
        var guidedDropped = new List<string>();

        // Hand-placed first: they win overlaps.
        foreach (var b in recipe.Buildings.OrderBy(b => b.Kind == "guided" ? 0 : 1).ThenBy(b => b.Id, StringComparer.Ordinal))
        {
            places.TryGetValue(b.Place ?? "", out var place);
            double x = b.Pos[0], z = b.Pos[1], angle = b.Angle;
            var street = NearestRoad(roads, x, z);
            var (style, type, preset, length, width) = b.Kind == "guided"
                ? (b.Style ?? "plain", b.Type, b.Preset, b.SizeM![0], b.SizeM![1])
                : Choose(b, place, street?.Distance ?? double.MaxValue);

            if (b.Kind != "guided")
            {
                if (street is { } s && s.Distance < AlignReach) angle = Square(angle, s.Angle);
                // Off the road: push away from it until the whole footprint clears it, at most half its length (8 m
                // for small ones). A few steps: each is sized from the worst point, which moves as the building does.
                double need = RoadClearance - MinEdge(site.RoadEdge, x, z, angle, length, width);
                if (need > 0)
                {
                    double limit = Math.Max(8, Math.Max(length, width) / 2), pushed = 0;
                    if (street is not { } st) { road++; continue; }
                    double ax = x - st.Px, az = z - st.Pz, al = Math.Max(1e-6, Math.Sqrt(ax * ax + az * az));
                    for (int step = 0; step < 4 && need > 0 && pushed <= limit; step++)
                    {
                        x += ax / al * (need + 0.5);
                        z += az / al * (need + 0.5);
                        pushed += need + 0.5;
                        need = RoadClearance - MinEdge(site.RoadEdge, x, z, angle, length, width);
                    }
                    if (need > 0 || pushed > limit) { road++; continue; }
                    moved++;
                }
                if (MinEdge(site.RailEdge, x, z, angle, length, width) < RailClearance) { road++; continue; }
            }

            var corners = Corners(x, z, angle, length, width);
            if (corners.Append((X: x, Z: z)).Any(c => site.WaterDepth(c.X, c.Z) > 0 || site.WaterDistance(c.X, c.Z) < 3))
            {
                water++;
                if (b.Kind == "guided") guidedDropped.Add($"{b.Id} (water)");
                continue;
            }
            var ground = corners.Select(c => site.Height(c.X, c.Z)).ToList();
            if (b.Kind != "guided" && ground.Max() - ground.Min() > MaxGroundFall) { slope++; continue; }

            planned.Add(new BuildingSpec(b.Id, Seed(b.Id), b.Place, x, z, angle, length, width, style, type,
                b.Kind == "guided" ? b.Levels : null, preset, b.StartYear, corners, ground,
                street is { Distance: < 60 } sr ? sr.Line : null, street?.Half ?? 3, DecayOf(b.Id, b.Place)));
        }

        // Overlaps: keep the first (hand-placed, then by id), drop what touches it.
        var kept = new List<BuildingSpec>();
        var grid = new Dictionary<(int, int), List<BuildingSpec>>();
        const double cell = 64;
        int overlap = 0;
        foreach (var b in planned)
        {
            double r = Math.Sqrt(b.Length * b.Length + b.Width * b.Width) / 2 + Gap;
            bool hit = false;
            for (int i = (int)Math.Floor((b.X - r - 60) / cell); i <= (int)Math.Floor((b.X + r + 60) / cell) && !hit; i++)
            for (int j = (int)Math.Floor((b.Z - r - 60) / cell); j <= (int)Math.Floor((b.Z + r + 60) / cell) && !hit; j++)
                if (grid.TryGetValue((i, j), out var list))
                    hit = list.Any(o => Overlap(b, o, Gap));
            if (hit) { overlap++; if (b.Id.Contains('@') == false) guidedDropped.Add($"{b.Id} (overlap)"); continue; }
            kept.Add(b);
            var key = ((int)Math.Floor(b.X / cell), (int)Math.Floor(b.Z / cell));
            if (!grid.TryGetValue(key, out var l)) grid[key] = l = [];
            l.Add(b);
        }
        report = new Report(recipe.Buildings.Count, kept.Count, moved, water, road, slope, overlap, guidedDropped);
        return kept;
    }

    /// <summary>
    /// What a found roof is, and its real size. Red tiles are houses; grey or dark roofs mostly are too (slate and sheet
    /// are common on houses), the rest barns; big ones are barns, anything small a shed.
    /// </summary>
    private static (string Style, string? Type, string? Preset, double Length, double Width) Choose(RecipeBuilding b, Place? place, double roadDistance)
    {
        double l = (b.ArtLengthM ?? 20) / ArtScale, w = (b.ArtWidthM ?? 15) / ArtScale;
        if (w > l) (l, w) = (w, l);
        double area = l * w;
        var rng = Seed(b.Id);
        bool farmstead = place?.Kind == "farmstead";
        if (b.Kind == "hall")
            return ("farm", "cowshed", null, Math.Clamp(l * 1.4, 25, 70), Math.Clamp(w * 1.4, 12, 22));
        if (area < (b.Roof == "red" ? 30 : 40))
            return ("farm", "barn", null, Math.Clamp(l, 4, 7), Math.Clamp(w, 3, 5));   // a shed: under 35 m², not scaled
        // Only the main roads are traced, so a village's lanes are unknown: by the road, a grey roof is a house; away
        // from it, most still are in a village (70%), fewer in a farmstead (40%).
        bool house = b.Roof == "red"
                     || (area < 160 && (roadDistance < 35 || rng / 100 % 10 < (farmstead ? 4UL : 7UL)));
        if (house)
        {
            // Wooden (Podlasie, BadBuilding D40/D44) in a third of the villages' houses and most farmsteads'.
            bool wooden = rng % 100 < (farmstead ? 60UL : 33UL);
            return ("house", "house", wooden ? "podlasie" : null, Math.Clamp(l, 8, 14) * Upscale, Math.Clamp(w, 7, 11) * Upscale);
        }
        return ("farm", "barn", null, Math.Clamp(l, 12, 26) * Upscale, Math.Clamp(w, 7, 12) * Upscale);
    }

    /// <summary>The direction among <paramref name="road"/> and its square closest to <paramref name="angle"/>.</summary>
    public static double Square(double angle, double road)
    {
        double best = road, bestDiff = double.MaxValue;
        for (int k = 0; k < 4; k++)
        {
            double a = road + k * Math.PI / 2;
            double d = Math.Abs(Math.IEEERemainder(angle - a, Math.PI));
            if (d < bestDiff) { bestDiff = d; best = a; }
        }
        return Math.IEEERemainder(best, Math.PI);
    }

    public static List<(double X, double Z)> Corners(double x, double z, double angle, double length, double width)
    {
        double c = Math.Cos(angle), s = Math.Sin(angle), hl = length / 2, hw = width / 2;
        // In order around the footprint (BadBuilding sorts out the winding).
        return [(x - c * hl + s * hw, z - s * hl - c * hw), (x + c * hl + s * hw, z + s * hl - c * hw),
                (x + c * hl - s * hw, z + s * hl + c * hw), (x - c * hl - s * hw, z - s * hl + c * hw)];
    }

    private static double MinEdge(Func<double, double, double> edge, double x, double z, double angle, double length, double width)
    {
        double min = edge(x, z);
        foreach (var (cx, cz) in Corners(x, z, angle, length, width)) min = Math.Min(min, edge(cx, cz));
        foreach (var (cx, cz) in Corners(x, z, angle, length / 2, width / 2)) min = Math.Min(min, edge(cx, cz));
        return min;
    }

    private sealed record RoadHit(double Distance, double Angle, double Px, double Pz, double Half, List<(double X, double Z)> Line);

    private static RoadHit? NearestRoad(List<(IReadOnlyList<double[]> Points, double Half)> roads, double x, double z)
    {
        RoadHit? best = null;
        foreach (var (pts, half) in roads)
            for (int i = 0; i + 1 < pts.Count; i++)
            {
                double ax = pts[i][0], az = pts[i][1], bx = pts[i + 1][0], bz = pts[i + 1][1];
                double dx = bx - ax, dz = bz - az, len2 = dx * dx + dz * dz;
                if (len2 < 1e-9) continue;
                double t = Math.Clamp(((x - ax) * dx + (z - az) * dz) / len2, 0, 1);
                double px = ax + t * dx, pz = az + t * dz;
                double d = Math.Sqrt((x - px) * (x - px) + (z - pz) * (z - pz)) - half;
                if (best is null || d < best.Distance)
                {
                    // The street as BadBuilding sees it: the road ±40 m around the nearest point.
                    var line = new List<(double X, double Z)>();
                    for (int k = Math.Max(0, i - 8); k <= Math.Min(pts.Count - 1, i + 9); k++)
                        if (Math.Abs(pts[k][0] - px) < 40 && Math.Abs(pts[k][1] - pz) < 40) line.Add((pts[k][0], pts[k][1]));
                    if (line.Count < 2) line = [(ax, az), (bx, bz)];
                    best = new RoadHit(d, Math.Atan2(dz, dx), px, pz, half, line);
                }
            }
        return best;
    }

    /// <summary>Two footprints closer than <paramref name="gap"/> (separating axes of the two rectangles).</summary>
    public static bool Overlap(BuildingSpec a, BuildingSpec b, double gap)
    {
        foreach (double ang in new[] { a.Angle, a.Angle + Math.PI / 2, b.Angle, b.Angle + Math.PI / 2 })
        {
            double ux = Math.Cos(ang), uz = Math.Sin(ang);
            var (amin, amax) = Project(a.Corners, ux, uz);
            var (bmin, bmax) = Project(b.Corners, ux, uz);
            if (amax + gap <= bmin || bmax + gap <= amin) return false;
        }
        return true;
    }

    private static (double, double) Project(IReadOnlyList<(double X, double Z)> pts, double ux, double uz)
    {
        double min = double.MaxValue, max = double.MinValue;
        foreach (var (x, z) in pts) { double p = x * ux + z * uz; min = Math.Min(min, p); max = Math.Max(max, p); }
        return (min, max);
    }

    /// <summary>
    /// How abandoned a building is (D29, BadBuilding's decay): each place has its own level, seeded by its id, from
    /// rough (0.35) to ruined (0.95), and each building varies a little around it. Outside any place, ~0.7.
    /// </summary>
    public static double DecayOf(string id, string? place)
    {
        double placeLevel = place is null ? 0.7 : 0.35 + 0.6 * (Seed(place + "/decay") % 1000) / 999.0;
        double jitter = ((Seed(id + "/decay") % 1000) / 999.0 - 0.5) * 0.3;
        return Math.Round(Math.Clamp(placeLevel + jitter, 0, 1), 3);
    }

    /// <summary>A building's seed: FNV-1a of its id, so it stays the same building while its id does.</summary>
    public static ulong Seed(string id)
    {
        ulong h = 14695981039346656037UL;
        foreach (char ch in id) { h ^= ch; h *= 1099511628211UL; }
        return h;
    }
}

/// <summary>Answers "is this point on (or within a margin of) a building?" quickly, for clearing plants (D19).</summary>
public sealed class FootprintIndex
{
    private const double Cell = 32;
    private readonly Dictionary<(int, int), List<BuildingSpec>> _grid = [];

    public FootprintIndex(IEnumerable<BuildingSpec> buildings, double maxMargin)
    {
        foreach (var b in buildings)
        {
            double r = Math.Sqrt(b.Length * b.Length + b.Width * b.Width) / 2 + maxMargin;
            for (int i = (int)Math.Floor((b.X - r) / Cell); i <= (int)Math.Floor((b.X + r) / Cell); i++)
            for (int j = (int)Math.Floor((b.Z - r) / Cell); j <= (int)Math.Floor((b.Z + r) / Cell); j++)
            {
                if (!_grid.TryGetValue((i, j), out var l)) _grid[(i, j)] = l = [];
                l.Add(b);
            }
        }
    }

    public bool Covers(double x, double z, double margin)
    {
        if (!_grid.TryGetValue(((int)Math.Floor(x / Cell), (int)Math.Floor(z / Cell)), out var list)) return false;
        foreach (var b in list)
        {
            double dx = x - b.X, dz = z - b.Z, c = Math.Cos(b.Angle), s = Math.Sin(b.Angle);
            double along = dx * c + dz * s, across = -dx * s + dz * c;
            if (Math.Abs(along) <= b.Length / 2 + margin && Math.Abs(across) <= b.Width / 2 + margin) return true;
        }
        return false;
    }
}

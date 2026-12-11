using System.Text.Json;
using BadFactions;

namespace Zone.Factions;

/// <summary>Who lives where (D31): <c>content/factions/wierna.factions.json</c>.</summary>
public sealed record FactionSetup(
    string Pack, string Seed, double StartHour, double WarmupDays, IReadOnlyList<FactionSetup.Side> Factions,
    IReadOnlyList<FactionSetup.Relation> Relations, IReadOnlyDictionary<string, string>? Names, JsonElement? Rules)
{
    public sealed record Side(string Id, string Name, string Color, IReadOnlyList<string> Traits, Behaviour? Behaviour,
                              IReadOnlyList<string> Models, IReadOnlyList<Hold> Holds);
    public sealed record Hold(string Place, string Kind, double Population);
    public sealed record Relation(string A, string B, double Value);

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower, PropertyNameCaseInsensitive = true,
    };

    public static FactionSetup Load(string path) => JsonSerializer.Deserialize<FactionSetup>(File.ReadAllText(path), Options)
                                                    ?? throw new InvalidDataException($"{path} is empty.");
}

/// <summary>
/// The Zone's living world (D31): BadFactions running the basin. The places and ways come from the bake
/// (<see cref="RouteMap"/>), the vocabulary from the Zone pack, who lives where from the setup.
/// </summary>
public static class ZoneFactions
{
    /// <summary>Settlement ids in the simulation are the place's id with this prefix.</summary>
    public const string SettlementPrefix = "s:";

    public static ThemePack LoadPack(string path) => BfJson.Read<ThemePack>(File.ReadAllText(path));

    /// <summary>The places' names: the setup's, else the landmark's, else the pack's place names in order.</summary>
    public static Dictionary<string, string> Names(ThemePack pack, FactionSetup setup, RouteMap routes)
    {
        var names = new Dictionary<string, string>();
        var pool = new Queue<string>(pack.PlaceNames ?? []);
        foreach (var n in routes.Nodes.OrderBy(n => n.Id, StringComparer.Ordinal))
        {
            if (setup.Names is { } given && given.TryGetValue(n.Id, out var name)) names[n.Id] = name;
            else if (n.Landmark is { } lm) names[n.Id] = string.Join(' ', lm.Split('_').Select((w, i) => i == 0 ? char.ToUpperInvariant(w[0]) + w[1..] : w));
            else names[n.Id] = pool.Count > 0 ? pool.Dequeue() : n.Id;
        }
        return names;
    }

    public static Scenario Scenario(ThemePack pack, FactionSetup setup, RouteMap routes)
    {
        var names = Names(pack, setup, routes);
        var nodes = routes.Nodes.Select(n => new NodeDef { Id = n.Id, Name = names[n.Id], X = n.X, Y = n.Z }).ToList();
        var edges = routes.Edges.Select(e => new EdgeDef { A = e.A, B = e.B, Hours = Math.Max(0.1, Math.Round(e.Hours, 2)) }).ToList();
        var factions = setup.Factions.Select(f => new Faction
        {
            Id = f.Id, Name = f.Name, Color = f.Color, Traits = [.. f.Traits], Behaviour = f.Behaviour, PlayerRep = 0,
        }).ToList();
        var settlements = new List<Settlement>();
        foreach (var f in setup.Factions)
            foreach (var h in f.Holds)
            {
                if (!names.ContainsKey(h.Place)) throw new InvalidDataException($"{f.Id} holds {h.Place}, which isn't a place of the map.");
                settlements.Add(new Settlement
                {
                    Id = SettlementPrefix + h.Place, Name = names[h.Place], Faction = f.Id, Node = h.Place, Kind = h.Kind,
                    Population = h.Population,
                    // ten days of food and water, a little of everything else
                    Stock = new() { ["food"] = h.Population * 10, ["water"] = h.Population * 10, ["meds"] = 5, ["ammo"] = 40, ["coupons"] = 300 },
                });
            }
        var scenario = new Scenario
        {
            Id = "wierna", Name = "Wierna Basin", Pack = pack.Id, Seed = BadFactions.Scenario.SeedOf(setup.Seed),
            Nodes = nodes, Edges = edges, Factions = factions, Settlements = settlements,
            Relations = setup.Relations.Select(r => new RelationDef { A = r.A, B = r.B, Value = r.Value }).ToList(),
            StartHour = setup.StartHour, Rules = setup.Rules,
        };
        var check = Validate.Scenario(pack, scenario);
        if (check.Errors.Count > 0) throw new InvalidDataException("Faction scenario: " + string.Join("; ", check.Errors));
        return scenario;
    }

    /// <summary>The simulation, warmed up a few days so squads are already out when the game starts.</summary>
    public static Simulation Start(ThemePack pack, FactionSetup setup, RouteMap routes)
    {
        var sim = Simulation.Create(pack, Scenario(pack, setup, routes));
        sim.Advance(setup.WarmupDays * 24);
        return sim;
    }
}

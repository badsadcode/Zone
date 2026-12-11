using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BadFactions;
using BadFactions.Systems;
using Godot;
using Zone.Factions;

namespace Zone.Game.World;

/// <summary>
/// The living world (D31): BadFactions runs the basin on the game's clock. Far away a squad is a point on its way
/// between two places (moving 30× faster than walking, like the sun); within <see cref="MaterialiseM"/> of the player it
/// becomes its people, walking the way on foot, and the simulation holds it while the game moves it. Past
/// <see cref="DissolveM"/> it is handed back.
/// </summary>
public partial class FactionWorld : Node3D
{
    public const float MaterialiseM = 380, DissolveM = 560;   // DeadRecon's hysteresis (TECH_PLAN §3)
    /// <summary>Walking pace of a materialised squad, m/s.</summary>
    public const float WalkSpeed = 1.5f;
    private const float ClipPace = 1.3f;   // the Walk clip's natural pace for a 1 m character (PlayerBody)

    public Simulation? Sim { get; private set; }
    public RouteMap? Routes { get; private set; }
    /// <summary>
    /// The game's clock (the atmosphere's hour); without one the world keeps its own at 30×. Setting it lines the
    /// simulation's day up with the sky's (advancing it up to a day).
    /// </summary>
    public Zone.Game.Atmosphere.AtmosphereController? Clock
    {
        get => _clock;
        set
        {
            _clock = value;
            if (value is null || Sim is null) return;
            while (Sim.State.Hour % 24 != Math.Floor(value.Hour)) Sim.Advance(1);
            _fraction = value.Hour % 1;
            _lastHour = value.Hour;
        }
    }
    private Zone.Game.Atmosphere.AtmosphereController? _clock;
    /// <summary>How far into the current hour the world is (0 … 1).</summary>
    public double HourFraction => _fraction;
    public int Live => _live.Count;
    public int People => _live.Values.Sum(v => v.Members.Count);
    public IEnumerable<SquadView> Views => _live.Values;

    private FactionSetup _setup = null!;
    private Func<double, double, float> _height = null!;
    private double _fraction, _lastHour = -1;
    private readonly Dictionary<string, SquadView> _live = [];
    private readonly Dictionary<string, Task<Node3D?>> _models = [];
    private float _scale = 1;
    private Vector3 _focus;

    public bool Load(string bakedDir, string contentDir, Func<double, double, float> height, bool people)
    {
        _height = height;
        var routesPath = System.IO.Path.Combine(bakedDir, "routes.json");
        var setupPath = System.IO.Path.Combine(contentDir, "factions", "wierna.factions.json");
        if (!System.IO.File.Exists(routesPath) || !System.IO.File.Exists(setupPath))
        {
            GD.PushWarning("[factions] no routes.json or setup: run tools/WorldBaker");
            return false;
        }
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Routes = RouteMap.Read(routesPath);
        _setup = FactionSetup.Load(setupPath);
        var pack = ZoneFactions.LoadPack(System.IO.Path.Combine(contentDir, "factions", _setup.Pack));
        Sim = ZoneFactions.Start(pack, _setup, Routes);
        GD.Print($"[factions] {Sim.State.Factions.Count} factions, {Sim.State.Settlements.Count} settlements, " +
                 $"{Sim.State.Groups.Count} groups out, {Routes.Nodes.Count} places, {Routes.Edges.Count} ways in {clock.ElapsedMilliseconds} ms");

        // The people's models (D7 size), loaded on workers: the first squad near you waits for them, nothing else does.
        var chars = System.IO.Path.Combine(contentDir, "characters");
        if (people && System.IO.Directory.Exists(chars))
        {
            var settings = System.IO.Path.Combine(chars, "characters.json");
            foreach (var file in _setup.Factions.SelectMany(f => f.Models).Distinct())
            {
                var path = System.IO.Path.Combine(chars, file);
                if (!System.IO.File.Exists(path)) { GD.PushWarning($"[factions] no model {file}"); continue; }
                if (_models.Count == 0 && System.IO.File.Exists(settings))
                    _scale = (float)(Zone.Characters.CharacterSettings.Load(settings).HeightM / Zone.Characters.CharacterMetrics.FromGlb(path).Height);
                _models[file] = Task.Run(() => LoadModel(path));
            }
        }
        return true;
    }

    private static Node3D? LoadModel(string path)
    {
        var doc = new GltfDocument();
        var state = new GltfState();
        return doc.AppendFromFile(path, state) == Error.Ok ? doc.GenerateScene(state) as Node3D : null;
    }

    /// <summary>Where the player is: squads near it come to life.</summary>
    public void Focus(Vector3 player) => _focus = player;

    public override void _Process(double delta)
    {
        if (Sim is null || Routes is null) return;
        RunClock(delta);
        var seen = new HashSet<string>();
        foreach (var g in Sim.State.Groups.ToList())
        {
            seen.Add(g.Id);
            if (_live.TryGetValue(g.Id, out var view))
            {
                if (Far(view.Leader)) Dissolve(view);
                continue;
            }
            if (Squads.Where(Sim, Routes, g, _fraction) is { } spot && !Far(new Vector2((float)spot.X, (float)spot.Z), MaterialiseM)
                && Materialise(g) is { } v) _live[g.Id] = v;
        }
        foreach (var view in _live.Values.ToList())
        {
            if (!seen.Contains(view.GroupId)) view.Home();   // stood down or lost: whoever is left stays put
            if (view.Group is null && Far(view.Leader)) { Dissolve(view); continue; }
            view.Step((float)delta, _height);
        }
    }

    /// <summary>For tests: models ready, and how far the nearest squad is from the focus.</summary>
    public string Status()
    {
        int ready = _models.Values.Count(t => t.IsCompletedSuccessfully && t.Result is not null);
        double near = Sim?.State.Groups.Select(g => Squads.Where(Sim, Routes!, g, _fraction))
            .Where(p => p is not null).Select(p => (double)new Vector2(_focus.X, _focus.Z).DistanceTo(new Vector2((float)p!.Value.X, (float)p.Value.Z)))
            .DefaultIfEmpty(-1).Min() ?? -1;
        return $"models={ready}/{_models.Count}{(_models.Values.FirstOrDefault(t => t.IsFaulted)?.Exception?.InnerException?.Message is { } e ? $" ({e})" : "")} nearest={near:F0}m";
    }

    private bool Far(Vector2 at, float limit = DissolveM) => new Vector2(_focus.X, _focus.Z).DistanceTo(at) > limit;

    /// <summary>Advances the simulation hour by hour as the game's clock passes them.</summary>
    private void RunClock(double delta)
    {
        double hours;
        if (Clock is { } c)
        {
            hours = c.Hour - _lastHour;
            if (hours < -12) hours += 24;   // past midnight
            _lastHour = c.Hour;
            if (hours < 0) hours = 0;       // the clock was turned back by hand: the world doesn't rewind
        }
        else hours = delta * 30 / 3600;
        _fraction += hours;
        while (_fraction >= 1) { Sim!.Advance(1); _fraction -= 1; }
    }

    private SquadView? Materialise(Group g)
    {
        var side = _setup.Factions.FirstOrDefault(f => f.Id == g.Faction);
        if (side is null || Routes!.Way(g.Path[g.L], g.Path[Math.Min(g.L + 1, g.Path.Count - 1)]) is null && g.L < g.Path.Count - 1) return null;
        var templates = side.Models.Where(m => _models.TryGetValue(m, out var t) && t.IsCompleted && t.Result is not null)
                                   .Select(m => _models[m].Result!).ToList();
        if (_models.Count > 0 && templates.Count == 0) return null;   // still loading: next frame
        int count = (int)Math.Clamp(g.Strength, 1, 6);
        var view = new SquadView(this, Sim!, Routes!, g, _fraction, side.Name, Color.FromHtml(side.Color));
        for (int i = 0; i < count; i++)
        {
            Node3D body;
            AnimationPlayer? anim = null;
            if (templates.Count > 0)
            {
                body = (Node3D)templates[(i + g.Id.Length) % templates.Count].Duplicate();
                body.Scale = Vector3.One * _scale;
                anim = FindAnim(body);
            }
            else body = new Node3D();   // headless: the squad without bodies
            AddChild(body);
            view.Members.Add((body, anim));
        }
        var label = new Label3D
        {
            Text = $"{side.Name} {Sim!.Pack.Term(g.Kind).ToLowerInvariant()}", Modulate = view.Colour,
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, PixelSize = 0.01f, FontSize = 48, NoDepthTest = true,
        };
        AddChild(label);
        view.Label = label;
        Groups.Hold(Sim, g.Id, true);
        view.Step(0, _height);
        GD.Print($"[factions] {side.Name} {g.Kind} {g.Id} comes into view: {count} people, {g.Path[g.L]} → {g.Path[^1]}");
        return view;
    }

    private void Dissolve(SquadView view)
    {
        if (view.Group is { } g && Sim!.State.Groups.Contains(g)) Groups.Hold(Sim, g.Id, false);
        foreach (var (body, _) in view.Members) body.QueueFree();
        view.Label?.QueueFree();
        _live.Remove(view.GroupId);
    }

    private static AnimationPlayer? FindAnim(Node n)
    {
        if (n is AnimationPlayer a) return a;
        foreach (var c in n.GetChildren()) if (FindAnim(c) is { } f) return f;
        return null;
    }

    /// <summary>One squad as its people: they walk its way in a loose column, the leader first.</summary>
    public sealed class SquadView
    {
        private readonly FactionWorld _world;
        private readonly Simulation _sim;
        private readonly RouteMap _routes;
        private IReadOnlyList<double[]> _way;
        private double _length, _metres;
        private string _anim = "";

        public string GroupId { get; }
        public Group? Group { get; private set; }
        public string Faction { get; }
        public Color Colour { get; }
        public List<(Node3D Body, AnimationPlayer? Anim)> Members { get; } = [];
        public Label3D? Label { get; set; }
        public Vector2 Leader { get; private set; }
        public bool Walking => Group is not null && Group.Held == true;
        /// <summary>Metres walked since coming into view (the squad test checks they really walk).</summary>
        public double Walked { get; private set; }

        public SquadView(FactionWorld world, Simulation sim, RouteMap routes, Group g, double fraction, string faction, Color colour)
        {
            _world = world; _sim = sim; _routes = routes; Group = g; GroupId = g.Id; Faction = faction; Colour = colour;
            _way = Way();
            _length = Squads.Length(_way);
            double hours = g.L < g.Path.Count - 1 ? _sim.Graph.EdgeHours(g.Path[g.L], g.Path[g.L + 1]) : 1;
            _metres = Math.Clamp(g.Progress + fraction / Math.Max(1, hours), 0, 1) * _length;
        }

        private IReadOnlyList<double[]> Way()
        {
            var g = Group!;
            if (g.L < g.Path.Count - 1 && _routes.Way(g.Path[g.L], g.Path[g.L + 1]) is { } w) return w;
            var n = _routes.Nodes.First(x => x.Id == g.Path[^1]);
            return [[n.X, n.Z], [n.X, n.Z]];
        }

        /// <summary>The group is gone from the simulation (home, or lost): its people stand where they are.</summary>
        public void Home() => Group = null;

        public void Step(float delta, Func<double, double, float> height)
        {
            if (Walking)
            {
                var g = Group!;
                _metres += WalkSpeed * delta;
                Walked += WalkSpeed * delta;
                if (_metres >= _length)
                {
                    if (g.L + 1 < g.Path.Count - 1)
                    {
                        _metres -= _length;
                        g.Leg++;
                        _way = Way();
                        _length = Squads.Length(_way);
                    }
                    else
                    {
                        // the end of the path: hand it back so the simulation brings it home (or wherever it was going)
                        _metres = _length;
                        g.Progress = 0.999;
                        Groups.Hold(_sim, g.Id, false);
                    }
                }
                if (g.Held == true) g.Progress = _length > 0 ? Math.Min(0.999, _metres / _length) : 0;
            }
            bool moving = Walking;
            for (int i = 0; i < Members.Count; i++)
            {
                var (body, anim) = Members[i];
                // a loose column: 2.4 m apart, alternating a little either side of the way
                var s = Squads.Along(_way, Math.Max(0, _metres - i * 2.4));
                double side = i == 0 ? 0 : (i % 2 == 0 ? 0.7 : -0.7);
                double nx = -Math.Sin(s.Heading), nz = Math.Cos(s.Heading);
                float x = (float)(s.X + nx * side), z = (float)(s.Z + nz * side);
                body.GlobalPosition = new Vector3(x, height(x, z), z);
                body.Rotation = new Vector3(0, (float)Math.Atan2(Math.Cos(s.Heading), Math.Sin(s.Heading)), 0);
                if (i == 0) Leader = new Vector2(x, z);
                if (anim is not null)
                {
                    string want = moving ? "Walk" : "Idle";
                    if (anim.CurrentAnimation != want && anim.HasAnimation(want))
                    {
                        anim.Play(want, 0.3);
                        anim.SpeedScale = moving ? WalkSpeed / (ClipPace * body.Scale.X) : 1;
                        // stagger them, so the column doesn't step in unison
                        anim.Seek(i * 0.37 % Math.Max(0.1, anim.CurrentAnimationLength), true);
                    }
                }
            }
            if (Label is not null && Members.Count > 0) Label.GlobalPosition = Members[0].Body.GlobalPosition + Vector3.Up * 2.4f;
        }
    }
}

using System.Collections.Generic;
using System.Linq;
using BadWorld.Bridge;
using BadWorld.Godot;
using Godot;
using Zone.Design;
using Zone.Game.BadWorld;
using Zone.Game.Player;
using Zone.Game.World;
using Zone.World;

namespace Zone.Game;

/// <summary>
/// M0 entry point: a map preview. The Wierna Basin art laid flat at its true 8192 m size, the landmark pins from
/// layout.json standing on it, and a fly camera. Placeholder lighting only; the atmosphere is M2 work (D9).
/// With <c>-- --smoke</c> it checks the setup headlessly, prints a ZONE_SMOKE line and quits.
/// </summary>
public partial class Main : Node3D
{
	private const string MapTexturePath = "res://assets/design/wierna_v2.webp";
	private const string LayoutPath = "res://assets/design/wierna_v2.layout.json";

	private const string BakedWorldPath = "res://world/wierna";

	private MapLayout? _layout;
	private TerrainView? _terrain;
	private bool _smoke;
	private int _shotFrame = 90;
	private bool _badworldTest;
	private bool _perf;
	private double[]? _strikeAt;
	private double _perfFrame, _perfClock, _perfWorst;
	private int _perfFrames;
	private PlayerController? _player;
	private VegetationView? _flora;
	private BuildingView? _buildings;
	private HouseInteriors? _houses;
	private bool _houseTest;
	private float _houseTime;
	private FactionWorld? _factions;
	private bool _squadTest;
	private float _squadTime;
	private Vector3? _squadSpot;
	private string? _squadId;
	private Camera3D? _squadCam;
	private (string Id, Vector3 Door, Vector3 Out)? _houseDoor;
	private Zone.Game.Atmosphere.AtmosphereController? _atmosphere;
	private FlyCamera? _fly;
	private bool _walkTest, _walkSwam;
	private int _treeTest = -1;
	private Zone.Game.Player.Weapon? _weapon;
	private bool _gunTest;
	private float _gunTime;   // --treetest: the tree walked into (D25)
	private float _treeTime;
	private double _walkTime;
	private float _walkLowest = float.MaxValue;
	private Vector3 _walkStart;
	private const double WalkSeconds = 100;   // at 3 m/s: start, ramp, span, ramp and off the far end
	private string? _shotPath;
	private int _frames;

	public override void _Ready()
	{
		var args = OS.GetCmdlineUserArgs();
		if (args.Contains("--bake-impostors"))
		{
			AddChild(new ImpostorBaker { Name = "ImpostorBaker" });
			return;
		}
		if (args.FirstOrDefault(a => a.StartsWith("--chartest="))?["--chartest=".Length..] is { } charFile)
		{
			Zone.Game.Characters.CharacterCheck.Run(this, charFile);
			return;
		}
		_smoke = args.Contains("--smoke");
		_perf = args.Contains("--perf");
		if (_perf) DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);   // measure headroom, not the cap
		_shotPath = args.FirstOrDefault(a => a.StartsWith("--shot="))?["--shot=".Length..];
		// --shotframe=N: take the shot at frame N (default 90), e.g. after walking somewhere with --walk.
		if (args.FirstOrDefault(a => a.StartsWith("--shotframe="))?["--shotframe=".Length..] is { } sf) _shotFrame = int.Parse(sf);

		// BadWORLD (D12): exporting must see the world as the code makes it; playing applies Tom's changes.
		var export = BadWorldExporter.FromCommandLine();
		if (export is null) ZoneBadWorld.Load();
		else BadWorldOverrides.Disable();
		_badworldTest = args.Contains("--badworldtest");

		_layout = MapLayout.Parse(FileAccess.GetFileAsString(LayoutPath));
		var baked = ProjectSettings.GlobalizePath(BakedWorldPath);
		if (System.IO.File.Exists(System.IO.Path.Combine(baked, "world.json")))
		{
			_terrain = new TerrainView { Name = "Terrain" };
			AddChild(_terrain);
			_terrain.Load(baked, GD.Load<Texture2D>(MapTexturePath),
				edits: export is null ? ZoneBadWorld.Heights : null, meshes: export is null);
		}
		else
		{
			GD.PrintErr($"No baked world at {baked}: showing the flat map. Bake it: dotnet run -c Release --project tools/WorldBaker");
			AddChild(BuildGround());
		}

		if (export is not null)
		{
			if (_terrain?.Manifest is not { } manifest)
			{
				GD.PrintErr("[badworld] no baked world to export: run tools/WorldBaker first");
				GetTree().Quit(1);
				return;
			}
			// The recipe lives beside the Godot project (content/), read directly: export is a development tool.
			var recipePath = System.IO.Path.GetFullPath(System.IO.Path.Combine(ProjectSettings.GlobalizePath("res://"), "..", "content", "world", "wierna", "wierna.world.json"));
			ZoneBadWorld.Export(export, manifest, baked, WorldRecipe.Load(recipePath), _layout, _terrain.HeightAt);
			GetTree().Quit(0);
			return;
		}

		// Landmark pins, as generated or as Tom moved them; his deleted ones are gone, his new ones added.
		foreach (var landmark in _layout.Landmarks)
		{
			var at = new Vector3((float)landmark.X, _terrain?.HeightAt(landmark.X, landmark.Z) ?? 0, (float)landmark.Z);
			var m = BadWorldMarkers.Resolve(ZoneBadWorld.LandmarkId(landmark.Id), new Transform3D(Basis.Identity, at),
				ZoneBadWorld.Landmark.Id, new Dictionary<string, string> { ["label"] = ZoneBadWorld.Label(landmark.Id) });
			if (m.Outcome == Outcome.Delete) continue;
			AddChild(BuildPin(landmark.Id, m.Text("label", ZoneBadWorld.Label(landmark.Id)), m.Transform.Origin));
		}
		foreach (var m in BadWorldMarkers.Placed().Where(m => m.Type == ZoneBadWorld.Landmark.Id))
		{
			AddChild(BuildPin(m.Id, m.Text("label", "landmark"), m.Transform.Origin));
			GD.Print($"[badworld] placed landmark {m.Id} at {m.Transform.Origin.X:0}, {m.Transform.Origin.Y:0}, {m.Transform.Origin.Z:0}");
		}

		if (_terrain?.Manifest is { } baked2)
			AddChild(BridgeDecks.Build(baked2, _terrain));

		// Settlements (D19): BadBuilding's buildings, baked per cell.
		_buildings = new BuildingView { Name = "Buildings" };
		AddChild(_buildings);
		_buildings.Load(baked);
		// Houses you can walk into (D28): rebuilt live, with their interiors, as you come close.
		_houses = new HouseInteriors { Name = "Houses" };
		AddChild(_houses);
		_houses.Load(baked, _buildings);
		// The living world (D31): BadFactions' squads on the basin's ways, people near the player.
		_factions = new FactionWorld { Name = "Factions" };
		AddChild(_factions);
		var content = System.IO.Path.GetFullPath(System.IO.Path.Combine(ProjectSettings.GlobalizePath("res://"), "..", "content"));
		if (_terrain is not null) _factions.Load(baked, content, _terrain.HeightAt, people: !_smoke);
		_squadTest = args.Contains("--squadtest");

		// Plants (D17), drawn around the camera.
		// --noflora: the bare ground, for looking at terrain and water.
		if (_terrain?.Manifest is { } baked3 && !_smoke && !args.Contains("--noflora") && GroundMaterial.Macro is { } macroColour)
		{
			_flora = new VegetationView { Name = "Flora" };
			AddChild(_flora);
			_flora.Load(baked, macroColour, baked3.SizeM);
		}

		_walkTest = args.Contains("--walktest");
		if (args.Contains("--treetest")) _walkTest = true;
		_gunTest = args.Contains("--guntest");
		_houseTest = args.Contains("--housetest");
		if (_houseTest) _walkTest = true;   // the autopilot body, no gun   // the same autopilot, aimed at a tree (below)
		if (_terrain is not null && !_smoke && !_badworldTest && (_walkTest || !args.Any(a => a.StartsWith("--cam=") || a == "--fly")))
			SpawnPlayer(args);

		if (!_smoke)
		{
			// The atmosphere (D15): --time=HH.H and --weather=<id> choose the moment; screenshots freeze the clock.
			var weatherPath = System.IO.Path.GetFullPath(System.IO.Path.Combine(ProjectSettings.GlobalizePath("res://"), "..", "content", "atmosphere", "weather.json"));
			_atmosphere = new Zone.Game.Atmosphere.AtmosphereController { Name = "Atmosphere", Paused = _shotPath is not null };
			AddChild(_atmosphere);
			string? Arg(string name) => args.FirstOrDefault(a => a.StartsWith($"--{name}="))?[(name.Length + 3)..];
			var surgePath = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(weatherPath)!, "surge.json");
			_atmosphere.Setup(Zone.Sky.Weather.LoadAll(weatherPath), Arg("weather"),
				Arg("time") is { } t ? double.Parse(t, System.Globalization.CultureInfo.InvariantCulture) : null,
				System.IO.File.Exists(surgePath) ? Zone.Sky.SurgeSettings.Load(surgePath) : null,
				_terrain is null ? null : _terrain.HeightAt);
			if (_factions is not null) _factions.Clock = _atmosphere;   // after --time set the hour
			// --surge=warning|peak|<seconds in>: start a surge part-way through (for looking at it).
			if (Arg("surge") is { } sg)
			{
				var st = _atmosphere.Surge.Settings;
				_atmosphere.Surge.Begin(sg switch
				{
					"warning" => st.WarningSeconds * 0.8,
					"peak" => st.WarningSeconds + st.PeakSeconds * 0.4,
					_ => double.Parse(sg, System.Globalization.CultureInfo.InvariantCulture),
				});
			}
			// --strike=dx,dz: a bolt at that offset from the camera just before the screenshot.
			_strikeAt = Arg("strike")?.Split(',').Select(v => double.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
			_fly = StartCamera(args);
			AddChild(_fly);
			if (_player is not null && args.Contains("--selfie"))
			{
				// --selfie: a camera 2.5 m in front of the player looking back at them (checking the body).
				var cam = new Camera3D { Position = new Vector3(0, 0.75f, -2.5f) * _player.Height, RotationDegrees = new Vector3(-8, 180, 0), Near = 0.05f };
				_player.AddChild(cam);
				cam.MakeCurrent();
			}
			else if (_player is not null) _player.Eye.MakeCurrent();
			// --pitch=deg: the player's look pitch (looking down at your own body); --walk: walk forward (shots).
			if (_player is not null && Arg("pitch") is { } pitch) _player.SetPitch(Mathf.DegToRad(float.Parse(pitch, System.Globalization.CultureInfo.InvariantCulture)));
			if (_player is not null && args.Contains("--walk")) _player.Autopilot = new Vector2(0, 1);
		}
	}

	/// <summary>
	/// <c>--start=x,z[,heading]</c> (heading in degrees, 0 = north). Default: on the valley road south of the
	/// southwestern bridge, facing it: the classic way into the Zone.
	/// </summary>
	private void SpawnPlayer(string[] args)
	{
		var spec = args.FirstOrDefault(a => a.StartsWith("--start="))?["--start=".Length..];
		var v = spec?.Split(',').Select(s => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture)).ToArray()
				?? DefaultStart();
		_player = new PlayerController { Name = "Player", Terrain = _terrain, CaptureMouse = _shotPath is null };
		// D7: the player is the size BadCharacters makes the characters. Measured from the first model in
		// content/characters (beside the Godot project, development builds); without one, the defaults (1 m).
		var chars = System.IO.Path.GetFullPath(System.IO.Path.Combine(ProjectSettings.GlobalizePath("res://"), "..", "content", "characters"));
		if (System.IO.Directory.Exists(chars) && System.IO.Directory.GetFiles(chars, "*.glb").OrderBy(f => f).FirstOrDefault() is { } model)
		{
			var m = Zone.Characters.CharacterMetrics.FromGlb(model);
			// Drawn at the height in content/characters/characters.json (D7: the world is human-sized).
			float scale = 1;
			var settings = System.IO.Path.Combine(chars, "characters.json");
			if (System.IO.File.Exists(settings))
			{
				var target = Zone.Characters.CharacterSettings.Load(settings).HeightM;
				scale = (float)(target / m.Height);
				m = m.ScaledTo(target);
			}
			_player.SizeFrom(m);
			GD.Print($"[player] sized from {System.IO.Path.GetFileName(model)}: {m.Height:0.00} m tall, eyes {m.Eye:0.00} m");
			// True first person (D26): the same model is your body.
			if (!_walkTest)
			{
				var body = new Zone.Game.Player.PlayerBody { Name = "Body" };
				_player.AddChild(body);
				if (body.Load(model, _player, scale)) _player.Body = body;
			}
			// The gun (D27): --gun=style/type picks it (default a Vietnam-era rifle).
			if (_player.Body is not null || args.Contains("--guntest"))
			{
				_weapon = new Zone.Game.Player.Weapon { Name = "Weapon" };
				_player.WeaponMount = _weapon;
			}
		}
		if (_walkTest) _player.Autopilot = new Vector2(0, 1);
		// --treetest (D25): 6 m from a lone tree near the start, facing its trunk.
		if (args.Contains("--treetest") && _flora is not null)
		{
			var near = new Vector3(v[0], 0, v[1]);
			_treeTest = _flora.LoneTree(near, 600, 8);
			if (_treeTest >= 0)
			{
				var (c, _) = _flora.Trunk(_treeTest);
				var dir = new Vector3(c.X - v[0], 0, c.Z - v[1]).Normalized();
				v = [c.X - dir.X * 6, c.Z - dir.Z * 6, (float)(System.Math.Atan2(dir.X, -dir.Z) * 180 / System.Math.PI)];
			}
		}
		AddChild(_player);
		_player.GlobalPosition = new Vector3(v[0], _terrain!.HeightAt(v[0], v[1]) + 0.3f, v[1]);
		if (_weapon is not null)
		{
			_player.Eye.AddChild(_weapon);
			_weapon.Setup(_player, _player.Body?.IK);
			var gun = (args.FirstOrDefault(a => a.StartsWith("--gun="))?["--gun=".Length..] ?? "vietnam/rifle").Split('/');
			if (!_weapon.Equip(gun[0], gun.Length > 1 ? gun[1] : "rifle")) GD.PushWarning($"[weapon] no gun {string.Join('/', gun)}");
			_weapon.AimHeld = args.Contains("--aim");
		}

		_player.FaceHeading(v.Length > 2 ? v[2] : 0);
		// Colliders under the spawn now, not next frame.
		_terrain.Focus(_player.GlobalPosition, _player.GlobalPosition);
		_walkStart = _player.GlobalPosition;
	}

	/// <summary>60 m before the southern end of the (first) bridge, on its axis, facing across it. From the baked world,
	/// so it follows the bridge when the map is retraced.</summary>
	private float[] DefaultStart()
	{
		var b = _terrain!.Manifest!.Bridges.FirstOrDefault(x => x.Kind == "bridge");
		if (b is null) return [0f, 0f, 0f];
		// The southern end (larger z) is where the walk starts.
		var (near, far) = b.From[1] > b.To[1] ? (b.From, b.To) : (b.To, b.From);
		double dx = far[0] - near[0], dz = far[1] - near[1], len = System.Math.Sqrt(dx * dx + dz * dz);
		float heading = (float)(System.Math.Atan2(dx, -dz) * 180 / System.Math.PI);
		return [(float)(near[0] - dx / len * 60), (float)(near[1] - dz / len * 60), heading];
	}

	public override void _UnhandledInput(InputEvent e)
	{
		// F8: fly camera ⇄ walking (the walker stays where it stood).
		if (e is InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.F8 } && _player is not null && _fly is not null)
		{
			if (_player.Eye.Current)
			{
				_fly.GlobalTransform = _player.Eye.GlobalTransform;
				_fly.MakeCurrent();
			}
			else _player.Eye.MakeCurrent();
		}
	}

	public override void _PhysicsProcess(double delta)
	{
		if (_treeTest >= 0 && _player is not null) { TreeTest(delta); return; }
		if (_gunTest && _player is not null && _weapon is not null) { GunTest(delta); return; }
		if (_houseTest && _player is not null && _houses is not null) { HouseTest(delta); return; }
		if (_squadTest && _factions is not null) { SquadTest(delta); return; }
		if (!_walkTest || _player is null) return;
		// --walktest: walk the autopilot over the bridge and check nothing went wrong on the way.
		_walkTime += delta;
		var p = _player.GlobalPosition;
		float ground = _terrain!.HeightAt(p.X, p.Z);
		_walkLowest = System.Math.Min(_walkLowest, p.Y - ground);
		if (_player.Swimming && !_walkSwam)
			GD.Print($"[walktest] first swimming at ({p.X:0.0}, {p.Y:0.00}, {p.Z:0.0}) after {_walkTime:0.0} s; water {_terrain.WaterAt(p.X, p.Z):0.00}, ground {ground:0.00}");
		_walkSwam |= _player.Swimming;
		if (_walkTime < WalkSeconds) return;
		_walkTest = false;
		float moved = new Vector2(p.X - _walkStart.X, p.Z - _walkStart.Z).Length();
		var bridge = _terrain.Manifest!.Bridges.FirstOrDefault(b => b.Kind == "bridge");
		// Past the far (north-east) end of the bridge: the walker crossed the Wierna on the deck.
		bool crossed = bridge is not null && p.Z < System.Math.Min(bridge.From[1], bridge.To[1]) - 10;
		var failures = new List<string>();
		if (_walkLowest < -0.6f) failures.Add($"sank {-_walkLowest:F2} m below the ground");
		if (moved < 200) failures.Add($"only moved {moved:F0} m");
		if (_walkSwam) failures.Add("ended up swimming: fell off the bridge or it is missing");
		if (!crossed) failures.Add("did not cross the bridge");
		GD.Print($"ZONE_WALK moved={moved:F0}m lowest={_walkLowest:F2}m crossed={crossed} at=({p.X:0},{p.Y:0.0},{p.Z:0}) " +
				 $"colliders={_terrain.ColliderTiles} detail={_terrain.DetailTiles} result={(failures.Count == 0 ? "ok" : "FAIL " + string.Join("; ", failures))}");
		GetTree().Quit(failures.Count == 0 ? 0 : 1);
	}

	/// <summary>
	/// --squadtest (D31): stand beside a squad out on its way and watch: it must come into view as people, walk the way
	/// on the ground, and the simulation must hold it while it does.
	/// </summary>
	private void SquadTest(double delta)
	{
		var f = _factions!;
		if (f.Sim is null || f.Routes is null) { GD.PrintErr("ZONE_SQUAD result=FAIL no living world (run tools/WorldBaker)"); GetTree().Quit(1); return; }
		if (_squadSpot is null)
		{
			// a squad mid-way along a leg, with time left on it
			var g = f.Sim.State.Groups.Where(x => x.L < x.Path.Count - 2).OrderBy(x => x.Id).FirstOrDefault();
			if (g is null) { f.Sim.Advance(1); return; }
			var s = Zone.Factions.Squads.Where(f.Sim, f.Routes, g, f.HourFraction)!.Value;
			_squadSpot = new Vector3((float)s.X + 40, 0, (float)s.Z);
			_squadId = g.Id;
			GD.Print($"[squadtest] watching {g.Kind} {g.Id} of {g.Faction} near ({s.X:0}, {s.Z:0}) at hour {f.Sim.State.Hour}, leg {g.L}/{g.Path.Count - 1} {g.Progress:F2}");
			return;
		}
		_squadTime += (float)delta;
		if (_squadTime < 10) return;
		// with --shot: a camera beside the column, looking at it, and the report waits for the picture
		if (_shotPath is not null && _factions!.Views.FirstOrDefault() is { } shown)
		{
			if (_squadCam is null)
			{
				var lead = shown.Members[0].Body.GlobalPosition;
				var back = shown.Members[^1].Body.GlobalPosition;
				var along = (lead - back).Normalized();
				if (along.LengthSquared() < 0.5f) along = Vector3.Forward;
				var side = along.Cross(Vector3.Up).Normalized();
				var mid = (lead + back) / 2;
				_squadCam = new Camera3D { Near = 0.05f, Fov = 60 };
				AddChild(_squadCam);
				_squadCam.GlobalPosition = mid + along * 6 + side * 5 + Vector3.Up * 1.6f;
				_squadCam.LookAt(mid + Vector3.Up * 1.0f);
				_squadCam.MakeCurrent();
				_shotFrame = _frames + 20;
			}
			if (_frames <= _shotFrame) return;
		}
		var failures = new List<string>();
		if (f.Sim.State.Groups.Find(x => x.Id == _squadId) is { } w)
			GD.Print($"[squadtest] {w.Id} now at hour {f.Sim.State.Hour}, leg {w.L}/{w.Path.Count - 1} {w.Progress:F2} held={w.Held}");
		else GD.Print($"[squadtest] {_squadId} is gone at hour {f.Sim.State.Hour}");
		var view = f.Views.FirstOrDefault();
		string seen = "none";
		if (view is null) failures.Add("no squad came into view");
		else
		{
			var lead = view.Members[0].Body.GlobalPosition;
			float off = lead.Y - _terrain!.HeightAt(lead.X, lead.Z);
			seen = $"{view.Faction}x{view.Members.Count} walked={view.Walked:F1}m ground={off:+0.00;-0.00}m held={view.Group?.Held == true}";
			if (view.Walked < 8) failures.Add($"walked only {view.Walked:F1} m in 10 s");
			if (System.Math.Abs(off) > 0.05f) failures.Add($"leader {off:F2} m off the ground");
			if (view.Group is { } g && g.Held != true && view.Walked < 14) failures.Add("the simulation isn't holding the squad");
			if (view.Members.Any(m => m.Anim is null)) failures.Add("people without animation");
		}
		GD.Print($"ZONE_SQUAD live={f.Live} people={f.People} {f.Status()} squad={seen} result={(failures.Count == 0 ? "ok" : "FAIL " + string.Join("; ", failures))}");
		GetTree().Quit(failures.Count == 0 ? 0 : 1);
	}

	/// <summary>
	/// --guntest (D27): the rifle at the hip, then a shot at the ground ahead. The gun must sit ahead of and below the
	/// eye, the right hand on its grip (when the body is there), and the shot must hit.
	/// </summary>
	private void GunTest(double delta)
	{
		_gunTime += (float)delta;
		if (_gunTime < 1.0f) { _player!.SetPitch(-0.35f); return; }
		var w = _weapon!;
		var eye = _player!.Eye.GlobalTransform;
		var muzzle = eye.AffineInverse() * w.Socket("SOCKET_Muzzle");
		w.Fire();
		var failures = new List<string>();
		if (muzzle.Z > -0.15f) failures.Add($"muzzle not ahead of the eye (z {muzzle.Z:F2})");
		if (muzzle.Y > 0) failures.Add($"muzzle above the eye at the hip (y {muzzle.Y:F2})");
		if (w.LastHit is null) failures.Add("the shot hit nothing");
		string hand = "nobody";
		if (w.HandGap is { } d)
		{
			// Measured after the skeleton's modifiers ran (the IK): see Weapon.HandGap.
			hand = $"{d:F3}m";
			if (d > 0.04f) failures.Add($"right hand {d:F3} m from the grip");
		}
		GD.Print($"ZONE_GUN gun={w.Style}/{w.Type} muzzle=({muzzle.X:F2},{muzzle.Y:F2},{muzzle.Z:F2}) hand={hand} " +
				 $"hit={(w.LastHit is { } h ? $"{(h - eye.Origin).Length():F1}m" : "none")} result={(failures.Count == 0 ? "ok" : "FAIL " + string.Join("; ", failures))}");
		GetTree().Quit(failures.Count == 0 ? 0 : 1);
	}

	/// <summary>
	/// --housetest (D28): 4 m outside the front door of the nearest house that has an interior, facing it; once the
	/// house is live, walk in for 6 s. The walker must end up in one of its rooms.
	/// </summary>
	private void HouseTest(double delta)
	{
		_houseTime += (float)delta;
		if (_houseDoor is null)
		{
			_player!.Autopilot = Vector2.Zero;
			_houseDoor = _houses!.FindDoor(_player.GlobalPosition, minLevels: 2);   // a house with stairs
			if (_houseDoor is not { } hd) { GD.Print("ZONE_HOUSE result=FAIL no house with an interior near the start"); GetTree().Quit(1); return; }
			var at = hd.Door + hd.Out * 4f;
			_player.GlobalPosition = at with { Y = _terrain!.HeightAt(at.X, at.Z) + 0.3f };
			_player.FaceHeading((float)(System.Math.Atan2(-hd.Out.X, hd.Out.Z) * 180 / System.Math.PI));
			_terrain.Focus(_player.GlobalPosition, _player.GlobalPosition);
			_walkStart = _player.GlobalPosition;
			_houseTime = 0;
			return;
		}
		var door = _houseDoor.Value;
		if (_houses!.LiveId != door.Id)
		{
			if (_houseTime > 10) { GD.Print($"ZONE_HOUSE result=FAIL {door.Id} never went live"); GetTree().Quit(1); }
			return;
		}
		if (_player!.Autopilot == Vector2.Zero) { _player.Autopilot = new Vector2(0, 1); _houseTime = 0; }
		if (_houseTime < 6) return;
		var p = _player.GlobalPosition;
		var local = p - _houses.LiveOrigin + Vector3.Up * 0.1f;
		var room = _houses.LiveModel!.RoomAt(new System.Numerics.Vector3(local.X, local.Y, local.Z));
		float walked = new Vector2(p.X - _walkStart.X, p.Z - _walkStart.Z).Length();
		var failures = new List<string>();
		if (room is null) failures.Add("not inside");
		// The stairs: a ray down onto the middle of the flight lands about halfway between the floors.
		var md = _houses.LiveModel;
		string stairs = "none";
		if (md.Levels > 1 && md.KeepOut.FirstOrDefault(k => k.Storey == 1) is var well && well != default)
		{
			var mid = md.Frame.P((well.Min.X + well.Max.X) * 0.5f, md.Floor + md.StoreyHeight + 1.5f, (well.Min.Y + well.Max.Y) * 0.5f);
			var from = _houses.LiveOrigin + new Vector3(mid.X, mid.Y, mid.Z);
			var hit = GetWorld3D().DirectSpaceState.IntersectRay(PhysicsRayQueryParameters3D.Create(from, from + Vector3.Down * 6, exclude: [_player.GetRid()]));
			float rel = hit.Count > 0 ? (((Vector3)hit["position"]).Y - _houses.LiveOrigin.Y - md.Floor) / md.StoreyHeight : -1;
			stairs = $"{rel:F2}";
			if (rel < 0.3f || rel > 0.75f) failures.Add($"the flight's middle is at {rel:F2} of a storey (want ~0.5)");
		}
		else failures.Add("no stairs in a two-storey house");
		bool ok = failures.Count == 0;
		GD.Print($"ZONE_HOUSE house={door.Id} door=({door.Door.X:F1},{door.Door.Z:F1}) out=({door.Out.X:F2},{door.Out.Z:F2}) walked={walked:F1}m room={room?.Kind ?? "none"} rooms={md.Rooms.Count} " +
				 $"levels={md.Levels} stairs={stairs} result={(ok ? "ok" : "FAIL " + string.Join("; ", failures))}");
		GetTree().Quit(ok ? 0 : 1);
	}

	/// <summary>--treetest (D25): walk 5 s at a tree; the trunk must stop the walker at its bark.</summary>
	private void TreeTest(double delta)
	{
		_flora!.FocusBody(_player!.GlobalPosition);
		_treeTime += (float)delta;
		if (_treeTime < 5) return;
		var (c, r) = _flora.Trunk(_treeTest);
		var p = _player.GlobalPosition;
		float dist = new Vector2(p.X - c.X, p.Z - c.Z).Length();
		float moved = new Vector2(p.X - _walkStart.X, p.Z - _walkStart.Z).Length();
		var failures = new List<string>();
		if (moved < 3) failures.Add($"only moved {moved:F1} m");
		if (dist < r + _player.Radius - 0.05f) failures.Add($"inside the trunk ({dist:F2} m from its centre, radius {r:F2})");
		if (dist > r + _player.Radius + 0.5f) failures.Add($"stopped {dist - r - _player.Radius:F2} m short of the bark");
		GD.Print($"ZONE_TREE trunk_r={r:F2}m dist={dist:F2}m moved={moved:F1}m colliders={_flora.TrunkColliders} " +
				 $"result={(failures.Count == 0 ? "ok" : "FAIL " + string.Join("; ", failures))}");
		GetTree().Quit(failures.Count == 0 ? 0 : 1);
	}

	/// <summary><c>--cam=x,y,z,pitch,yaw</c> places the camera (for repeatable shots); default looks over the village.</summary>
	private static FlyCamera StartCamera(string[] args)
	{
		var spec = args.FirstOrDefault(a => a.StartsWith("--cam="))?["--cam=".Length..];
		var v = spec?.Split(',').Select(s => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture)).ToArray()
				?? [600f, 520f, 1500f, -18f, 20f];
		return new FlyCamera { Position = new Vector3(v[0], v[1], v[2]), RotationDegrees = new Vector3(v[3], v[4], 0) };
	}

	public override void _Process(double delta)
	{
		++_frames;
		if (_terrain is not null)
		{
			var view = GetViewport().GetCamera3D()?.GlobalPosition ?? Vector3.Zero;
			// The smoke test probes a brook (D23): physics there, so its collider is built.
			var body = _smoke && _terrain.BrookProbe() is { } bp ? bp.Point : _player?.GlobalPosition ?? view;
			_terrain.Focus(view, body);
			_flora?.Focus(view);
			if (_player is not null) _flora?.FocusBody(_player.GlobalPosition);   // solid trunks (D25)
			if (_player is not null) _houses?.Focus(_player.GlobalPosition);
			_factions?.Focus(_squadSpot ?? _player?.GlobalPosition ?? view);
		}
		if (_smoke && _frames == 3)
			RunSmoke();
		if (_badworldTest && _frames == 3)
		{
			// --badworldtest: what Tom's overrides did this run; exit code = number of conflicts.
			int conflicts = BadWorldReport.Print();
			if (_terrain?.Manifest is { } m && ZoneBadWorld.Heights(m) is { } h)
			{
				// Prove the sculpting reached the ground the game uses: the biggest change, game vs baked tile.
				var (gx, gz, d) = h.Blocks.SelectMany(b => Enumerable.Range(0, HeightEdits.Block * HeightEdits.Block)
						.Select(k => (X: b.Bx * HeightEdits.Block + k % HeightEdits.Block, Z: b.Bz * HeightEdits.Block + k / HeightEdits.Block)))
					.Select(c => (c.X, c.Z, D: h.Sample(c.X, c.Z))).MaxBy(c => System.Math.Abs(c.D));
				double x = -m.SizeM / 2 + gx * m.Spacing, z = -m.SizeM / 2 + gz * m.Spacing;
				int cells = m.Samples - 1, tx = System.Math.Min(gx / cells, m.Tiles - 1), tz = System.Math.Min(gz / cells, m.Tiles - 1);
				var raw = Zone.Terrain.BakedWorld.ReadTile(System.IO.Path.Combine(ProjectSettings.GlobalizePath(BakedWorldPath),
					Zone.Terrain.BakedManifest.HeightFile(tx, tz)), m.Samples, water: false)[(gz - tz * cells) * m.Samples + (gx - tx * cells)];
				float game = _terrain.HeightAt(x, z);
				bool ok = System.Math.Abs(game - raw - d) < 0.05;
				GD.Print($"[badworldtest] ground reshaped in {h.BlockCount} areas; biggest change {d:+0.00;-0.00} m at ({x:0}, {z:0}): " +
						 $"generated {raw:0.00} m, in game {game:0.00} m {(ok ? "(applied)" : "(NOT APPLIED)")}");
				if (!ok) conflicts++;
			}
			GetTree().Quit(conflicts);
		}
		// --perf: let everything settle for 3 s, then measure 8 s (by time, not frames: at 400 fps 300 frames are
		// under a second, too short for anything that happens now and then, like lightning) and quit.
		if (_perf)
		{
			_perfClock += delta;
			if (_perfClock > 3)
			{
				_perfFrame += delta;
				_perfFrames++;
				_perfWorst = System.Math.Max(_perfWorst, delta);
			}
			if (_perfClock > 11)
			{
				GD.Print($"ZONE_PERF avg_frame_ms={_perfFrame / _perfFrames * 1000:0.0} fps={_perfFrames / _perfFrame:0} " +
						 $"worst_frame_ms={_perfWorst * 1000:0.0} " +
						 $"draws={Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame):0} " +
						 $"vram_mb={Performance.GetMonitor(Performance.Monitor.RenderVideoMemUsed) / 1048576:0}");
				GetTree().Quit();
			}
		}
		if (_strikeAt is { Length: 2 } so && _frames == 86 && GetViewport().GetCamera3D() is { } sc)
			_atmosphere?.Lightning.Strike(sc.GlobalPosition, (so[0], so[1]));
		// (90 frames: SDFGI and the volumetric fog need a moment to settle.)
		if (_shotPath is not null && _frames == _shotFrame)
			TakeShot(_shotPath);
	}

	/// <summary><c>-- --shot=path.png</c>: save the 30th frame and quit (for checking a lab without a human).</summary>
	private void TakeShot(string path)
	{
		var image = GetViewport().GetTexture().GetImage();
		var error = image.SavePng(path);
		GD.Print($"ZONE_SHOT {path} {error} fps={Engine.GetFramesPerSecond():0} " +
				 $"frame_ms={Performance.GetMonitor(Performance.Monitor.TimeProcess) * 1000:0.0} " +
				 $"draws={Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame):0}");
		GetTree().Quit(error == Error.Ok ? 0 : 1);
	}

	private Node3D BuildGround()
	{
		var size = (float)WorldConst.Size;
		var material = new StandardMaterial3D
		{
			AlbedoTexture = GD.Load<Texture2D>(MapTexturePath),
			Roughness = 1f,
		};
		// PlaneMesh UV (0,0) is at -X,-Z: the art's north-west corner sits north-west in the world (D4).
		return new MeshInstance3D
		{
			Name = "MapGround",
			Mesh = new PlaneMesh { Size = new Vector2(size, size), Material = material },
		};
	}

	private static Node3D BuildPin(string id, string label, Vector3 at)
	{
		var pin = new Node3D { Name = id.Replace(':', '_').Replace('/', '_'), Position = at };
		pin.AddChild(new MeshInstance3D
		{
			Mesh = new CylinderMesh
			{
				TopRadius = 12, BottomRadius = 12, Height = 300,
				Material = new StandardMaterial3D { AlbedoColor = new Color(0.9f, 0.25f, 0.15f) },
			},
			Position = new Vector3(0, 150, 0),
		});
		pin.AddChild(new Label3D
		{
			Text = label,
			Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
			FixedSize = true,
			PixelSize = 0.0015f,
			FontSize = 32,
			OutlineSize = 8,
			Position = new Vector3(0, 340, 0),
			NoDepthTest = true,
		});
		return pin;
	}

	private void RunSmoke()
	{
		var failures = new List<string>();
		if (_layout is null || _layout.Landmarks.Count != 5) failures.Add("layout: expected 5 landmarks");
		if (GD.Load<Texture2D>(MapTexturePath) is not { } tex || tex.GetWidth() != 2088)
			failures.Add("map texture missing or not 2088 px");
		if (!(bool)ProjectSettings.GetSetting("rendering/textures/streaming/enabled"))
			failures.Add("texture streaming disabled (D8)");

		string terrain = "none";
		if (_terrain is null)
			failures.Add("no baked world (run tools/WorldBaker)");
		else
		{
			var village = _layout!.Get("central_village");
			float hv = _terrain.HeightAt(village.X, village.Z);
			if (_terrain.TileCount != 64) failures.Add($"expected 64 tiles, got {_terrain.TileCount}");
			if (hv is < 180 or > 260) failures.Add($"central village at {hv:F1} m, expected valley floor 180–260 m");
			terrain = $"{_terrain.TileCount}tiles village={hv:F1}m";
		}
		string roof = "none";
		if (_buildings is null || _buildings.Buildings < 1000) failures.Add($"expected the settlements, got {_buildings?.Buildings ?? 0} buildings");
		else if (_buildings.MeanDecay is < 0.3 or > 0.9) failures.Add($"buildings {_buildings.MeanDecay:F2} abandoned on average (D29: expected most of the Zone in decay)");
		else if (_terrain is not null)
		{
			// The buildings are solid: a ray down onto the biggest one stops on its roof, well above the ground.
			float ground = _terrain.HeightAt(_buildings.Probe.X, _buildings.Probe.Z);
			float? hit = _buildings.ProbeHit();
			roof = hit is { } h ? $"{h - ground:F1}m" : "miss";
			if (hit is not { } top || top - ground < 3) failures.Add($"no solid building at {_buildings.Probe.Id} (hit {roof} above ground)");
		}

		// The brooks are solid at 1 m (D23): a ray onto a brook's centre stops on its fine bed, below the water.
		string brook = "none";
		if (_terrain?.BrookProbe() is { } probe)
		{
			var from = probe.Point + Vector3.Up * 40;
			var hit = GetWorld3D().DirectSpaceState.IntersectRay(PhysicsRayQueryParameters3D.Create(from, from + Vector3.Down * 80));
			float? y = hit.Count > 0 ? ((Vector3)hit["position"]).Y : null;
			brook = y is { } yy ? $"bed{yy - probe.Bed:+0.00;-0.00}m,water{probe.Level - yy:F2}m" : "miss";
			if (y is not { } yb || System.Math.Abs(yb - probe.Bed) > 0.1f || yb > probe.Level) failures.Add($"brook collision: {brook}");
		}
		else failures.Add("no brooks baked (D23)");

		// The living world (D31): both factions in their places, ways joining every place, squads out.
		string life = "none";
		if (_factions?.Sim is not { } sim || _factions.Routes is not { } routes) failures.Add("no living world (D31: run tools/WorldBaker)");
		else
		{
			int pieces = Zone.Factions.Routes.Piece(routes.Nodes, routes.Edges).Distinct().Count();
			life = $"{sim.State.Factions.Count(x => x.IsAlive)}factions,{sim.State.Settlements.Count}camps,{sim.State.Groups.Count}squads,{routes.Edges.Count}ways";
			if (sim.State.Factions.Count(x => x.IsAlive) != 2) failures.Add($"factions: {life}");
			if (pieces != 1) failures.Add($"the ways leave {pieces} separate pieces");
			if (sim.State.Groups.Count == 0) failures.Add("no squads out after the warm-up");
		}

		var version = Engine.GetVersionInfo();
		var line = $"ZONE_SMOKE godot={version["string"]} dotnet={System.Environment.Version} " +
				   $"landmarks={_layout?.Landmarks.Count ?? 0} streaming=on terrain={terrain} buildings={_buildings?.Buildings ?? 0} decay={_buildings?.MeanDecay ?? 0:F2} roof={roof} brook={brook} life={life}";
		if (failures.Count == 0)
		{
			GD.Print(line + " result=ok");
			GetTree().Quit(0);
		}
		else
		{
			GD.PrintErr(line + " result=FAIL " + string.Join("; ", failures));
			GetTree().Quit(1);
		}
	}
}

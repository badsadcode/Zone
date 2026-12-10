using System.Collections.Generic;
using System.Linq;
using Godot;
using Zone.Design;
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
	private string? _shotPath;
	private int _frames;

	public override void _Ready()
	{
		var args = OS.GetCmdlineUserArgs();
		_smoke = args.Contains("--smoke");
		_shotPath = args.FirstOrDefault(a => a.StartsWith("--shot="))?["--shot=".Length..];

		_layout = MapLayout.Parse(FileAccess.GetFileAsString(LayoutPath));
		var baked = ProjectSettings.GlobalizePath(BakedWorldPath);
		if (System.IO.File.Exists(System.IO.Path.Combine(baked, "world.json")))
		{
			_terrain = new TerrainView { Name = "Terrain" };
			AddChild(_terrain);
			_terrain.Load(baked, GD.Load<Texture2D>(MapTexturePath));
		}
		else
		{
			GD.PrintErr($"No baked world at {baked}: showing the flat map. Bake it: dotnet run -c Release --project tools/WorldBaker");
			AddChild(BuildGround());
		}
		foreach (var landmark in _layout.Landmarks)
			AddChild(BuildPin(landmark, _terrain?.HeightAt(landmark.X, landmark.Z) ?? 0));

		if (!_smoke)
		{
			AddChild(new DirectionalLight3D
			{
				RotationDegrees = new Vector3(-35, -40, 0),
				ShadowEnabled = true,
				DirectionalShadowMaxDistance = 4000,
			});
			// Placeholder sky only (D9: the atmosphere is built properly in M2).
			AddChild(new WorldEnvironment
			{
				Environment = new Godot.Environment
				{
					BackgroundMode = Godot.Environment.BGMode.Sky,
					Sky = new Sky { SkyMaterial = new ProceduralSkyMaterial() },
					AmbientLightSource = Godot.Environment.AmbientSource.Sky,
				},
			});
			AddChild(StartCamera(args));
		}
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
		if (_smoke && _frames == 3)
			RunSmoke();
		if (_shotPath is not null && _frames == 30)
			TakeShot(_shotPath);
	}

	/// <summary><c>-- --shot=path.png</c>: save the 30th frame and quit (for checking a lab without a human).</summary>
	private void TakeShot(string path)
	{
		var image = GetViewport().GetTexture().GetImage();
		var error = image.SavePng(path);
		GD.Print($"ZONE_SHOT {path} {error}");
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

	private static Node3D BuildPin(Landmark landmark, float ground)
	{
		var pin = new Node3D { Name = landmark.Id, Position = new Vector3((float)landmark.X, ground, (float)landmark.Z) };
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
			Text = landmark.Id.Replace('_', ' '),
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

		var version = Engine.GetVersionInfo();
		var line = $"ZONE_SMOKE godot={version["string"]} dotnet={System.Environment.Version} " +
				   $"landmarks={_layout?.Landmarks.Count ?? 0} streaming=on terrain={terrain}";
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

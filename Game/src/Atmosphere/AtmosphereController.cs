using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Zone.Sky;

namespace Zone.Game.Atmosphere;

/// <summary>
/// The atmosphere (D15): sun and moon lights moving with the time of day, the sky shader, fog in three layers
/// (sky-coloured aerial haze, valley height fog, volumetric fog for shafts, plus a mist volume on the valley floor),
/// and the environment's light pipeline (AgX, SSAO/SSIL, SSR, glow, SDFGI). Weather presets come from
/// content/atmosphere/weather.json; changes between them and through the day are smooth.
/// Keys: [ and ] an hour back/forward, P pause the clock, F5 next weather.
/// </summary>
public partial class AtmosphereController : Node3D
{
    /// <summary>Game minutes per real minute: 30, so a day lasts 48 real minutes (D31 fixed the formula, which ran it per
    /// real second: a 48-second day).</summary>
    [Export] public double TimeScale = 30;
    public double Hour { get; set; } = 10.5;
    public bool Paused { get; set; }
    public Weather Current => _target;
    public IReadOnlyList<Weather> Presets => _presets;

    private const float ValleyFloor = 175f, MistTop = 245f;   // the basin: river at 180–196 m, village ~200 m

    private IReadOnlyList<Weather> _presets = [];
    private Weather _target = null!;
    private double _cover, _darkness, _sun, _haze, _fog, _mist, _vol;   // eased toward the target weather
    private DirectionalLight3D _sunLight = null!, _moonLight = null!;
    private WorldEnvironment _env = null!;
    private ShaderMaterial _sky = null!;

    /// <summary>The sky colour water reflects, updated every frame (D22).</summary>
    public static Color SkyReflection { get; private set; } = new(0.6f, 0.68f, 0.76f);
    private FogMaterial _mistMaterial = null!;
    private Vector2 _cloudOffset;
    public LightningController Lightning { get; private set; } = null!;
    public SurgeController Surge { get; private set; } = null!;

    public void Setup(IReadOnlyList<Weather> presets, string? weatherId, double? hour, SurgeSettings? surge = null,
                      Func<double, double, float>? ground = null)
    {
        Lightning = new LightningController { Name = "Lightning", Ground = ground };
        AddChild(Lightning);
        Surge = new SurgeController { Name = "Surge" };
        Surge.Setup(surge ?? new SurgeSettings());
        // The surge ends its peak with one great strike close by.
        Surge.Finale = () => { if (GetViewport().GetCamera3D() is { } c) Lightning.Strike(c.GlobalPosition, (180, -140), 1.6f); };
        AddChild(Surge);
        _presets = presets;
        _target = presets.FirstOrDefault(w => w.Id == weatherId) ?? presets[0];
        (_cover, _darkness, _sun, _haze, _fog, _mist, _vol) =
            (_target.CloudCover, _target.CloudDarkness, _target.Sun, _target.Haze, _target.FogDensity, _target.ValleyMist, _target.Volumetric);
        if (hour is { } h) Hour = h;

        _sunLight = new DirectionalLight3D
        {
            Name = "Sun", ShadowEnabled = true, DirectionalShadowMode = DirectionalLight3D.ShadowMode.Parallel4Splits,
            DirectionalShadowMaxDistance = 700, DirectionalShadowBlendSplits = true, ShadowBlur = 1.5f,
            LightAngularDistance = 0.6f,   // soft shadow edges, like a slightly hazy sun
        };
        _moonLight = new DirectionalLight3D
        {
            Name = "Moon", ShadowEnabled = true, DirectionalShadowMaxDistance = 300, LightColor = new Color(0.62f, 0.7f, 0.9f),
        };
        AddChild(_sunLight);
        AddChild(_moonLight);

        _sky = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/sky.gdshader") };
        var env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Sky,
            Sky = new Godot.Sky { SkyMaterial = _sky, ProcessMode = Godot.Sky.ProcessModeEnum.Incremental, RadianceSize = Godot.Sky.RadianceSizeEnum.Size256 },
            AmbientLightSource = Godot.Environment.AmbientSource.Sky,
            ReflectedLightSource = Godot.Environment.ReflectionSource.Sky,
            TonemapMode = Godot.Environment.ToneMapper.Agx,
            TonemapExposure = 1.0f,
            SsaoEnabled = true, SsaoRadius = 1.5f, SsaoIntensity = 1.6f,
            SsilEnabled = true,
            SsrEnabled = true, SsrMaxSteps = 48, SsrFadeIn = 0.1f, SsrFadeOut = 2.5f,
            GlowEnabled = true, GlowIntensity = 0.45f, GlowBloom = 0.04f, GlowHdrThreshold = 1.1f,
            SdfgiEnabled = true, SdfgiUseOcclusion = true, SdfgiCascades = 4, SdfgiMinCellSize = 0.4f, SdfgiYScale = Godot.Environment.SdfgiyScale.Scale75Percent,
            FogEnabled = true, FogMode = Godot.Environment.FogModeEnum.Exponential,
            FogSkyAffect = 0.15f, FogSunScatter = 0.1f,
            FogHeight = MistTop, FogHeightDensity = 0.0f,
            VolumetricFogEnabled = true, VolumetricFogAnisotropy = 0.5f, VolumetricFogLength = 220f,
            VolumetricFogDetailSpread = 2.0f, VolumetricFogGIInject = 0.8f, VolumetricFogSkyAffect = 0.6f,
            VolumetricFogAlbedo = new Color(0.92f, 0.93f, 0.95f),
            AdjustmentEnabled = true, AdjustmentContrast = 1.07f, AdjustmentSaturation = 1.06f,
        };
        _env = new WorldEnvironment { Environment = env };
        AddChild(_env);

        // Ground mist: a fog volume lying in the basin, thinning upward.
        _mistMaterial = new FogMaterial { Density = 0f, Albedo = new Color(0.9f, 0.92f, 0.94f), HeightFalloff = 0.06f, EdgeFade = 0.3f };
        AddChild(new FogVolume
        {
            Name = "ValleyMist", Shape = RenderingServer.FogVolumeShape.Box, Material = _mistMaterial,
            Size = new Vector3(8192, MistTop - ValleyFloor, 8192), Position = new Vector3(0, (ValleyFloor + MistTop) / 2, 0),
        });
        Apply(0);
    }

    public void SetWeather(Weather w) => _target = w;

    public void NextWeather()
    {
        int i = _presets.ToList().IndexOf(_target);
        _target = _presets[(i + 1) % _presets.Count];
        GD.Print($"[atmosphere] weather: {_target.Name}");
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true, Echo: false } k) return;
        switch (k.PhysicalKeycode)
        {
            case Key.Bracketleft: Hour = (Hour + 23) % 24; GD.Print($"[atmosphere] {Clock}"); break;
            case Key.Bracketright: Hour = (Hour + 1) % 24; GD.Print($"[atmosphere] {Clock}"); break;
            case Key.P: Paused = !Paused; GD.Print($"[atmosphere] clock {(Paused ? "paused" : "running")} at {Clock}"); break;
            case Key.F5: NextWeather(); break;
        }
    }

    public string Clock => $"{(int)Hour:00}:{(int)(Hour % 1 * 60):00}";

    public override void _Process(double delta)
    {
        if (!Paused) Hour = (Hour + delta * TimeScale / 3600) % 24;
        Apply(delta);
    }

    /// <summary>Everything from the clock and the (eased) weather.</summary>
    private void Apply(double delta)
    {
        // Ease toward the target weather over ~20 s.
        double k = delta <= 0 ? 1 : 1 - Math.Exp(-delta / 6);
        _cover += (_target.CloudCover - _cover) * k;
        _darkness += (_target.CloudDarkness - _darkness) * k;
        _sun += (_target.Sun - _sun) * k;
        _haze += (_target.Haze - _haze) * k;
        _fog += (_target.FogDensity - _fog) * k;
        _mist += (_target.ValleyMist - _mist) * k;
        _vol += (_target.Volumetric - _vol) * k;
        _cloudOffset += new Vector2(0.004f, 0.0015f) * (float)(_target.Wind * delta);

        // The surge (D16) pulls the sky, fog and light toward its colours and drives the lightning.
        float surge = (float)Surge.Amount;
        Lightning.Rate = _target.Lightning + Surge.LightningPerMinute;
        float flash = Lightning.Flash;

        var s = SunModel.SunDirection(Hour);
        var m = SunModel.MoonDirection(Hour);
        var sunDir = new Vector3(s.X, s.Y, s.Z);
        var moonDir = new Vector3(m.X, m.Y, m.Z);
        float elev = sunDir.Y;
        float day = Smooth(-0.12f, 0.25f, elev);
        float low = 1 - Smooth(0f, 0.35f, Math.Abs(elev + 0.03f));

        // Sunlight: warm and weak near the horizon, near-white high up; clouds dim it.
        var warm = new Color(1.0f, 0.55f, 0.3f);
        var white = new Color(1.0f, 0.95f, 0.88f);
        var sunColour = warm.Lerp(white, Smooth(0.02f, 0.45f, elev));
        _sunLight.LightColor = sunColour;
        _sunLight.LightEnergy = (float)(2.6 * Smooth(-0.04f, 0.18f, elev) * _sun) * (1 - 0.75f * surge);
        _sunLight.Visible = elev > -0.06f;
        Aim(_sunLight, sunDir);
        _moonLight.LightEnergy = (float)(0.22 * (1 - day) * (1 - _cover * 0.7) * Smooth(0f, 0.15f, moonDir.Y));
        _moonLight.Visible = _moonLight.LightEnergy > 0.005f;
        Aim(_moonLight, moonDir);

        // Sky.
        _sky.SetShaderParameter("sun_dir", sunDir);
        _sky.SetShaderParameter("moon_dir", moonDir);
        _sky.SetShaderParameter("sun_colour", sunColour);
        _sky.SetShaderParameter("haze", (float)_haze);
        _sky.SetShaderParameter("cloud_cover", Math.Max((float)_cover, 0.85f * surge));
        _sky.SetShaderParameter("cloud_darkness", Math.Max((float)_darkness, 0.6f * surge));
        _sky.SetShaderParameter("flash", flash);
        _sky.SetShaderParameter("flash_dir", Lightning.FlashDirection);
        _sky.SetShaderParameter("surge", surge);
        _sky.SetShaderParameter("surge_vein", Surge.Vein);
        _sky.SetShaderParameter("cloud_offset", _cloudOffset);
        // Overcast skies are greyer and darker; the shader's colours are its clear-day defaults.
        var zenith = new Color(0.26f, 0.42f, 0.66f).Lerp(new Color(0.42f, 0.45f, 0.5f), (float)_cover);
        var horizon = new Color(0.70f, 0.76f, 0.80f).Lerp(new Color(0.62f, 0.64f, 0.66f), (float)_cover);
        float dim = (float)(1 - 0.55 * _darkness);
        zenith = zenith.Lerp(Surge.Sky, surge * 0.85f);
        horizon = horizon.Lerp(Surge.Horizon, surge * 0.85f);
        _sky.SetShaderParameter("zenith_day", zenith * dim);
        _sky.SetShaderParameter("horizon_day", horizon * dim);
        // At night the surge still glows: its colours show through the night sky.
        _sky.SetShaderParameter("zenith_night", new Color(0.012f, 0.018f, 0.04f).Lerp(Surge.Sky * 0.35f, surge));
        _sky.SetShaderParameter("horizon_night", new Color(0.04f, 0.05f, 0.08f).Lerp(Surge.Horizon * 0.35f, surge));

        // What water mirrors where its screen-space reflection finds nothing (D22): the low sky. The engine's own sky
        // reflection on the water comes out dim under SDFGI.
        SkyReflection = new Color(0.04f, 0.05f, 0.08f).Lerp(Surge.Horizon * 0.35f, surge).Lerp(horizon.Lerp(zenith, 0.35f) * dim, day);

        // Fog: distance haze coloured by the sky, a little thicker at dawn and dusk; valley mist and shafts.
        var env = _env.Environment;
        var fogColour = horizon.Lerp(new Color(1.0f, 0.7f, 0.5f), low * 0.2f) * Mathf.Lerp(0.05f + 0.3f * surge, 1f, day) * dim;
        env.FogLightColor = fogColour;
        env.FogDensity = (float)(_fog * (1 + 0.3 * low));
        env.FogAerialPerspective = (float)(0.15 + 0.3 * _haze);
        env.FogHeightDensity = (float)(_mist * 0.25);   // strong: small values already fill the valley
        // A flash lights the fog itself, blue-white.
        env.VolumetricFogEmission = fogColour * 0.02f + new Color(0.7f, 0.78f, 1.0f) * flash * 0.15f;
        env.VolumetricFogDensity = (float)(_vol * (1 + 0.8 * low) + 0.004 * surge);
        _mistMaterial.Density = (float)(_mist * (0.5 + 0.5 * low + 0.5 * (1 - day)));   // mist thickest at dawn, dusk and night
        // Storm clouds darken everything: ambient light, fog and exposure, not only the sky.
        env.AmbientLightEnergy = (float)(1 - 0.5 * _darkness);
        env.VolumetricFogAlbedo = new Color(0.92f, 0.93f, 0.95f) * dim;
        env.TonemapExposure = Mathf.Lerp(1.6f, 1.0f, day) * (float)(1 - 0.3 * _darkness);   // the eye adapts a little at night
    }

    private static void Aim(DirectionalLight3D light, Vector3 towardLight)
    {
        // A directional light shines along its -Z: point -Z away from the light source.
        var dir = -towardLight.Normalized();
        var up = Mathf.Abs(dir.Y) > 0.99f ? Vector3.Forward : Vector3.Up;
        light.GlobalTransform = new Transform3D(Basis.LookingAt(dir, up), Vector3.Zero);
    }

    private static float Smooth(float a, float b, float x)
    {
        float t = Mathf.Clamp((x - a) / (b - a), 0, 1);
        return t * t * (3 - 2 * t);
    }
}

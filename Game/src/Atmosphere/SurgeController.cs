using System;
using Godot;
using Zone.Sky;

namespace Zone.Game.Atmosphere;

/// <summary>
/// The surge (D16): a timed event from content/atmosphere/surge.json. It tells the atmosphere how strong it is
/// (sky, fog, light) and the lightning how often to strike, ends with a great flash, and announces its phases so
/// factions and anomalies can react later (<see cref="PhaseChanged"/>). F6 starts one.
/// </summary>
public partial class SurgeController : Node
{
    [Signal] public delegate void PhaseChangedEventHandler(string phase);

    public SurgeSettings Settings { get; private set; } = new();
    public SurgePhase Phase { get; private set; } = SurgePhase.None;
    public double Amount { get; private set; }
    public double LightningPerMinute { get; private set; }
    public double Elapsed { get; private set; } = -1;
    /// <summary>Called once at the end of the peak: the final great strike.</summary>
    public Action? Finale { get; set; }

    public Color Sky => Color.FromHtml(Settings.SkyColour);
    public Color Horizon => Color.FromHtml(Settings.HorizonColour);
    public Color Vein => Color.FromHtml(Settings.VeinColour);

    public void Setup(SurgeSettings settings) => Settings = settings;

    /// <summary>Begin a surge, optionally part-way through (for tests and screenshots).</summary>
    public void Begin(double at = 0)
    {
        Elapsed = at;
        GD.Print($"[surge] begins ({Settings.TotalSeconds:0} s)");
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.F6 } && Phase == SurgePhase.None) Begin();
    }

    public override void _Process(double delta)
    {
        if (Elapsed < 0) return;
        double before = Elapsed;
        Elapsed += delta;
        var (phase, amount, rate) = Settings.At(Elapsed);
        Amount = amount;
        LightningPerMinute = rate;
        double peakEnd = Settings.WarningSeconds + Settings.PeakSeconds;
        if (before < peakEnd && Elapsed >= peakEnd) Finale?.Invoke();
        if (phase != Phase)
        {
            Phase = phase;
            GD.Print($"[surge] {phase}");
            EmitSignal(SignalName.PhaseChanged, phase.ToString());
        }
        if (phase == SurgePhase.None) Elapsed = -1;
    }
}

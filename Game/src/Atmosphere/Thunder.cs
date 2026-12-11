using System;
using System.Collections.Generic;
using Godot;

namespace Zone.Game.Atmosphere;

/// <summary>
/// Thunder, synthesized (D16): we have no sound assets yet, and thunder is mostly filtered noise anyway. A near
/// strike starts with a sharp crack; every strike rolls on as a low rumble that lasts longer and sounds duller the
/// further away it was. Each one is queued to start when its sound arrives (distance / 343 m/s).
/// </summary>
public partial class Thunder : AudioStreamPlayer
{
    private const int Rate = 22050;
    private readonly List<Rumble> _rumbles = new();
    private readonly Random _rng = new(11);
    private AudioStreamGeneratorPlayback? _playback;
    private double _clock;

    private sealed class Rumble
    {
        public double Start, Duration, Loudness, Crack;
        public double Brown, Low;     // filter states
    }

    public override void _Ready()
    {
        Stream = new AudioStreamGenerator { MixRate = Rate, BufferLength = 0.4f };
        Bus = "Master";
        Play();
        _playback = (AudioStreamGeneratorPlayback)GetStreamPlayback();
    }

    /// <summary>A strike <paramref name="distance"/> metres away: its thunder arrives distance / 343 s from now.</summary>
    public void Queue(double distance, double intensity = 1)
    {
        double delay = distance / Zone.Sky.Lightning.SpeedOfSound;
        _rumbles.Add(new Rumble
        {
            Start = _clock + delay,
            Duration = 2.5 + Math.Min(distance / 600, 6) + _rng.NextDouble() * 1.5,
            Loudness = intensity * Math.Clamp(900 / (distance + 300), 0.08, 1.0),
            Crack = Math.Clamp(1 - distance / 1200, 0, 1),    // only near strikes crack
        });
    }

    public override void _Process(double delta)
    {
        if (_playback is null) return;
        int frames = _playback.GetFramesAvailable();
        for (int f = 0; f < frames; f++)
        {
            _clock += 1.0 / Rate;
            double sample = 0;
            for (int i = _rumbles.Count - 1; i >= 0; i--)
            {
                var r = _rumbles[i];
                double t = _clock - r.Start;
                if (t < 0) continue;
                if (t > r.Duration) { _rumbles.RemoveAt(i); continue; }
                double white = _rng.NextDouble() * 2 - 1;
                // Rumble: brown noise, low-passed again; rolling swells; slow decay.
                r.Brown = (r.Brown + 0.02 * white) / 1.02;
                r.Low += (r.Brown - r.Low) * 0.08;
                double swell = 0.6 + 0.4 * Math.Sin(t * 3.1 + r.Duration) * Math.Sin(t * 1.3);
                double rumble = r.Low * 6 * swell * Math.Exp(-t / (r.Duration * 0.45)) * Math.Min(1, t * 8);
                // Crack: bright noise in the first fifth of a second.
                double crack = r.Crack * white * Math.Exp(-t * 18) * 0.9;
                sample += (rumble + crack) * r.Loudness;
            }
            float s = (float)Math.Tanh(sample);   // soft clip when strikes overlap
            _playback.PushFrame(new Vector2(s, s));
        }
    }
}

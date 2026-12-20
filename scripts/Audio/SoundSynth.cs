using System;
using System.Collections.Generic;
using Godot;

namespace ForestCamp.Audio;

/// <summary>
/// Generates every sound effect in code (noise, filters, envelopes), so the game ships without
/// audio files. Ported from the Unity version. Streams are built on first use and cached.
/// </summary>
public static class SoundSynth
{
    private const int Rate = 44100;
    private static readonly Dictionary<string, AudioStreamWav> Cache = new();

    /// <summary>Looping night wind through the trees.</summary>
    public static AudioStreamWav Wind => Get("Wind", () =>
    {
        var d = Buffer(12f, out var rng);
        var lp = new OnePole(); var lp2 = new OnePole();
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)Rate;
            float gust = 0.55f + 0.45f * MathF.Sin(t * 0.6f) * MathF.Sin(t * 0.23f + 1f);
            float cutoff = 180f + 420f * gust;
            float n = lp.Low(Noise(rng), cutoff);
            d[i] = lp2.Low(n, cutoff * 1.5f) * gust;
        }
        return Loopable(Normalize(d, 0.8f));
    });

    /// <summary>Soft step on forest floor. variant 0..3.</summary>
    public static AudioStreamWav Footstep(int variant) => Get("Step" + variant, () =>
    {
        var d = Buffer(0.22f, out var rng, 100 + variant);
        var lp = new OnePole();
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)Rate;
            float crunch = lp.Low(Noise(rng), 900f + variant * 150f) * Env(t, 0.004f, 0.06f);
            float thump = MathF.Sin(Tau * 70f * t) * Env(t, 0.002f, 0.04f) * 0.6f;
            d[i] = crunch + thump;
        }
        return Normalize(d, 0.9f);
    });

    /// <summary>Wet slap step for The Drowned.</summary>
    public static AudioStreamWav WetStep => Get("WetStep", () =>
    {
        var d = Buffer(0.4f, out var rng, 7);
        var svf = new Svf();
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)Rate;
            float slap = svf.Band(Noise(rng), 1400f, 0.3f) * Env(t, 0.002f, 0.05f);
            float drip = MathF.Sin(Tau * (700f + 2500f * t) * t) * Env(t - 0.12f, 0.002f, 0.04f) * 0.5f;
            d[i] = slap + drip;
        }
        return Normalize(d, 0.9f);
    });

    /// <summary>Dry wood crack (Rootback moving, branches in the distance).</summary>
    public static AudioStreamWav Crack(int variant) => Get("Crack" + variant, () =>
    {
        var d = Buffer(0.35f, out var rng, 30 + variant);
        var svf = new Svf(); var hp = new OnePole();
        float ring = 260f + variant * 90f;
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)Rate;
            float snap = hp.High(Noise(rng), 1500f) * Env(t, 0.0005f, 0.012f);
            // A few splinters right after the main snap.
            for (int k = 1; k <= 3; k++) snap += hp.High(Noise(rng), 2000f) * Env(t - k * 0.03f * (1 + variant * 0.3f), 0.0005f, 0.006f) * 0.4f;
            d[i] = snap + svf.Band(snap, ring, 0.05f) * 0.6f;
        }
        return Normalize(d, 0.95f);
    });

    /// <summary>Hollow bone click (Antler Hollow).</summary>
    public static AudioStreamWav BoneClick(int variant) => Get("Bone" + variant, () =>
    {
        var d = Buffer(0.18f, out var rng, 50 + variant);
        var a = new Svf(); var b = new Svf();
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)Rate;
            float x = Noise(rng) * Env(t, 0.0003f, 0.004f);
            d[i] = a.Band(x, 1800f + variant * 300f, 0.02f) + b.Band(x, 3100f + variant * 200f, 0.03f) * 0.6f;
        }
        return Normalize(d, 0.9f);
    });

    /// <summary>Flashlight switch.</summary>
    public static AudioStreamWav Click => Get("Click", () =>
    {
        var d = Buffer(0.05f, out var rng, 3);
        var svf = new Svf();
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)Rate;
            d[i] = svf.Band(Noise(rng) * Env(t, 0.0002f, 0.003f), 4200f, 0.05f) + svf.Band(Noise(rng) * Env(t - 0.025f, 0.0002f, 0.002f), 3000f, 0.05f) * 0.5f;
        }
        return Normalize(d, 0.7f);
    });

    /// <summary>Metallic key chime: inharmonic partials with long decay.</summary>
    public static AudioStreamWav KeyChime => Get("Chime", () =>
    {
        var d = Buffer(2.2f, out _);
        float[] f = { 1320f, 1990f, 2640f, 3560f, 4870f };
        float[] g = { 1f, 0.6f, 0.45f, 0.3f, 0.2f };
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)Rate;
            float s = 0f;
            for (int k = 0; k < f.Length; k++) s += MathF.Sin(Tau * f[k] * t) * g[k] * MathF.Exp(-t * (2.2f + k));
            d[i] = s * Clamp01(t * 800f);
        }
        return Normalize(d, 0.6f);
    });

    /// <summary>Long rusty gate creak: stick-slip saw through a resonance.</summary>
    public static AudioStreamWav GateCreak => Get("Creak", () =>
    {
        var d = Buffer(3f, out var rng, 9);
        var svf = new Svf(); var svf2 = new Svf();
        float phase = 0f;
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)Rate;
            float pitch = 95f + 40f * MathF.Sin(t * 2.1f) + 25f * MathF.Sin(t * 5.3f) + (float)(rng.NextDouble() - 0.5) * 20f;
            phase = (phase + pitch / Rate) % 1f;
            float saw = phase * 2f - 1f;
            float stick = Clamp01(0.6f + 0.6f * MathF.Sin(t * 13f + MathF.Sin(t * 3f) * 2f));
            float x = saw * stick;
            float env = Clamp01(t * 3f) * Clamp01((3f - t) * 2f);
            d[i] = (svf.Band(x, 900f, 0.08f) + svf2.Band(x, 1700f, 0.1f) * 0.6f) * env;
        }
        return Normalize(d, 0.85f);
    });

    /// <summary>Chase stinger: a dissonant swell that hits hard.</summary>
    public static AudioStreamWav ChaseStinger => Get("Stinger", () =>
    {
        var d = Buffer(1.8f, out var rng, 11);
        float[] freqs = { 233f, 247f, 349f, 370f, 494f, 523f };
        var phases = new float[freqs.Length];
        var lp = new OnePole();
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)Rate;
            float s = 0f;
            for (int k = 0; k < freqs.Length; k++)
            {
                phases[k] = (phases[k] + freqs[k] * (1f + 0.01f * MathF.Sin(t * (5 + k))) / Rate) % 1f;
                s += phases[k] * 2f - 1f;
            }
            float env = Clamp01(t / 0.04f) * MathF.Exp(-t * 1.6f);
            d[i] = (lp.Low(s / freqs.Length, 2500f) + Noise(rng) * 0.15f * MathF.Exp(-t * 8f)) * env;
        }
        return Normalize(d, 0.95f);
    });

    /// <summary>Distant, inhuman howl played when a creature wakes.</summary>
    public static AudioStreamWav Howl => Get("Howl", () =>
    {
        var d = Buffer(3.5f, out var rng, 13);
        var lp = new OnePole(); var svf = new Svf();
        float phase = 0f;
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)Rate;
            float pitch = Lerp(170f, 320f, MathF.Sin(Clamp01(t / 3.5f) * MathF.PI)) * (1f + 0.02f * MathF.Sin(t * 31f));
            phase = (phase + pitch / Rate) % 1f;
            float voice = MathF.Sin(Tau * phase) + 0.4f * MathF.Sin(Tau * phase * 2.01f) + 0.25f * (phase * 2f - 1f);
            float breath = svf.Band(Noise(rng), pitch * 3f, 0.2f) * 0.5f;
            float env = Clamp01(t / 0.6f) * Clamp01((3.5f - t) / 1.2f);
            d[i] = lp.Low(voice + breath, 1600f) * env;
        }
        return Normalize(d, 0.9f);
    });

    /// <summary>Low beating drone with a whispering hiss (The Counselor's presence).</summary>
    public static AudioStreamWav Drone => Get("Drone", () =>
    {
        var d = Buffer(8f, out var rng, 17);
        var svf = new Svf();
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)Rate;
            float hum = MathF.Sin(Tau * 55f * t) + MathF.Sin(Tau * 55.75f * t) + 0.5f * MathF.Sin(Tau * 82.5f * t);
            float whisper = svf.Band(Noise(rng), 2200f + 800f * MathF.Sin(t * 0.9f), 0.25f) * (0.5f + 0.5f * MathF.Sin(t * 1.7f));
            d[i] = hum * 0.35f + whisper * 0.6f;
        }
        return Loopable(Normalize(d, 0.7f));
    });

    /// <summary>Bubbling, gurgling loop (The Drowned).</summary>
    public static AudioStreamWav Gurgle => Get("Gurgle", () =>
    {
        var d = Buffer(6f, out var rng, 19);
        float next = 0f;
        var lp = new OnePole();
        for (int i = 0; i < d.Length; i++) d[i] = lp.Low(Noise(rng), 300f) * 0.2f;
        while (next < 5.8f)
        {
            // Each bubble is a short rising sine chirp.
            int start = (int)(next * Rate);
            float f0 = 250f + (float)rng.NextDouble() * 500f;
            for (int j = 0; j < Rate * 0.06f && start + j < d.Length; j++)
            {
                float t = j / (float)Rate;
                d[start + j] += MathF.Sin(Tau * f0 * (1f + 8f * t) * t) * Env(t, 0.001f, 0.02f) * 0.6f;
            }
            next += 0.03f + (float)rng.NextDouble() * 0.25f;
        }
        return Loopable(Normalize(d, 0.7f));
    });

    /// <summary>Ragged breathing for when the player is out of stamina.</summary>
    public static AudioStreamWav Breath => Get("Breath", () =>
    {
        var d = Buffer(1.1f, out var rng, 23);
        var svf = new Svf();
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)Rate;
            float inhale = MathF.Sin(Clamp01(t / 0.4f) * MathF.PI) * (t < 0.4f ? 1f : 0f);
            float exhale = MathF.Sin(Clamp01((t - 0.5f) / 0.55f) * MathF.PI) * (t > 0.5f ? 1f : 0f);
            d[i] = svf.Band(Noise(rng), t < 0.45f ? 1800f : 1100f, 0.5f) * (inhale * 0.7f + exhale);
        }
        return Normalize(d, 0.6f);
    });

    /// <summary>Death hit: harsh noise burst and falling shriek.</summary>
    public static AudioStreamWav Death => Get("Death", () =>
    {
        var d = Buffer(2f, out var rng, 29);
        float phase = 0f;
        var lp = new OnePole();
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)Rate;
            float pitch = 900f * MathF.Exp(-t * 1.2f) + 120f;
            phase = (phase + pitch / Rate) % 1f;
            float shriek = (phase * 2f - 1f) * MathF.Exp(-t * 1.5f);
            float hit = Noise(rng) * MathF.Exp(-t * 6f);
            d[i] = lp.Low(shriek * 0.8f + hit, 3000f) * Clamp01(t * 300f);
        }
        return Normalize(d, 1f);
    });

    /// <summary>Calm, open chord for escaping.</summary>
    public static AudioStreamWav Escape => Get("Escape", () =>
    {
        var d = Buffer(4f, out _);
        float[] f = { 220f, 277.2f, 329.6f, 440f };
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)Rate;
            float s = 0f;
            foreach (var x in f) s += MathF.Sin(Tau * x * t) + 0.3f * MathF.Sin(Tau * x * 2f * t);
            d[i] = s * Clamp01(t / 0.8f) * Clamp01((4f - t) / 1.5f);
        }
        return Normalize(d, 0.5f);
    });


    /// <summary>"lub-dub": two short low thumps.</summary>
    public static AudioStreamWav Heartbeat => Get("Heartbeat", () =>
    {
        var d = Buffer(0.45f, out _);
        Thump(d, 0f, 55f, 1f);
        Thump(d, 0.2f, 48f, 0.7f);
        return Normalize(d, 0.95f);
    });

    private static void Thump(float[] d, float start, float freq, float gain)
    {
        int offset = (int)MathF.Round(start * Rate);
        int len = (int)MathF.Round(0.16f * Rate);
        for (int i = 0; i < len && offset + i < d.Length; i++)
        {
            float t = i / (float)Rate;
            float env = MathF.Exp(-t * 28f) * Clamp01(t * 400f);
            float f = freq * (1f + 0.6f * MathF.Exp(-t * 40f));
            d[offset + i] += MathF.Sin(2f * MathF.PI * f * t) * env * gain;
        }
    }

    // ------------------------------------------------------------ DSP helpers

    private const float Tau = MathF.PI * 2f;
    private static float Clamp01(float x) => x < 0 ? 0 : x > 1 ? 1 : x;
    private static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);

    private static AudioStreamWav Get(string name, Func<float[]> build) => Get(name, () => (build(), false));

    private static AudioStreamWav Get(string name, Func<(float[] data, bool loop)> build)
    {
        if (Cache.TryGetValue(name, out var s)) return s;
        var (d, loop) = build();
        var bytes = new byte[d.Length * 2];
        for (int i = 0; i < d.Length; i++)
        {
            short v = (short)(Math.Clamp(d[i], -1f, 1f) * 32767);
            bytes[i * 2] = (byte)(v & 0xff);
            bytes[i * 2 + 1] = (byte)((v >> 8) & 0xff);
        }
        s = new AudioStreamWav { Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = Rate, Stereo = false, Data = bytes };
        if (loop) { s.LoopMode = AudioStreamWav.LoopModeEnum.Forward; s.LoopBegin = 0; s.LoopEnd = d.Length; }
        Cache[name] = s;
        return s;
    }

    private static float[] Buffer(float seconds, out Random rng, int seed = 1)
    {
        rng = new Random(seed);
        return new float[(int)MathF.Ceiling(seconds * Rate)];
    }

    private static float Noise(Random rng) => (float)(rng.NextDouble() * 2.0 - 1.0);

    /// <summary>Attack then exponential decay (decay = time constant in seconds).</summary>
    private static float Env(float t, float attack, float decay)
    {
        if (t < 0f) return 0f;
        return Clamp01(t / attack) * MathF.Exp(-MathF.Max(0f, t - attack) / decay);
    }

    private static float[] Normalize(float[] d, float peak)
    {
        float max = 0.0001f;
        foreach (var s in d) max = MathF.Max(max, MathF.Abs(s));
        float g = peak / max;
        for (int i = 0; i < d.Length; i++) d[i] *= g;
        return d;
    }

    /// <summary>Crossfades the tail into the head so the clip loops without a click.</summary>
    private static (float[], bool) Loopable(float[] d)
    {
        int fade = Rate / 2;
        int n = d.Length - fade;
        var o = new float[n];
        for (int i = 0; i < n; i++) o[i] = d[i];
        for (int i = 0; i < fade; i++)
        {
            float k = i / (float)fade;
            o[i] = d[i] * k + d[n + i] * (1f - k);
        }
        return (o, true);
    }

    private class OnePole
    {
        private float _y;
        public float Low(float x, float cutoff)
        {
            float a = 1f - MathF.Exp(-Tau * cutoff / Rate);
            _y += a * (x - _y);
            return _y;
        }
        public float High(float x, float cutoff) => x - Low(x, cutoff);
    }

    private class Svf
    {
        private float _low, _band;
        public float Band(float x, float cutoff, float damping)
        {
            float f = 2f * MathF.Sin(MathF.PI * MathF.Min(cutoff, Rate / 6f) / Rate);
            _low += f * _band;
            float high = x - _low - damping * _band;
            _band += f * high;
            return _band;
        }
    }
}

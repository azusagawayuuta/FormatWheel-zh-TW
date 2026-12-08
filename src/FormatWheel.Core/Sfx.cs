namespace FormatWheel;

/// Every sound is synthesized here (no audio files): weapon handling, wheel ticks and the
/// mission-passed / wasted stings. Same recipes and noise sequence as the Mac app.
public static class Sfx
{
    const double Rate = 44_100.0;
    static uint seed = 0x9E37_79B9;
    static readonly Dictionary<SfxKind, byte[]> clips = new();
    static readonly object gate = new();

    /// WAV bytes (16-bit mono 44.1 kHz), rendered once in the Mac's order so the noise matches.
    public static byte[] Clip(SfxKind kind)
    {
        lock (gate)
        {
            if (clips.Count == 0)
                foreach (var k in Enum.GetValues<SfxKind>()) clips[k] = Wav(Render(k));
            return clips[kind];
        }
    }

    public static float Volume(SfxKind kind) => kind switch
    {
        SfxKind.Tick => 0.35f,
        SfxKind.Page => 0.4f,
        SfxKind.Open => 0.5f,
        SfxKind.Passed => 0.45f,
        SfxKind.Wasted => 0.75f,
        SfxKind.Denied => 0.35f,
        SfxKind.Wanted => 0.32f,
        SfxKind.Evaded => 0.4f,
        _ => 0.65f,
    };

    /// Writes every sound to a folder as .wav (used to audition them). Like the Mac app's --sounds,
    /// this renders a fresh pass after the cached one.
    public static void Export(string folder)
    {
        Directory.CreateDirectory(folder);
        Clip(SfxKind.Tick);
        foreach (var k in Enum.GetValues<SfxKind>())
        {
            var name = k.ToString();
            byte[] data;
            lock (gate) data = Wav(Render(k));
            File.WriteAllBytes(Path.Combine(folder, char.ToLowerInvariant(name[0]) + name[1..] + ".wav"), data);
        }
    }

    // MARK: - Synthesis kit

    static double Noise()
    {
        unchecked { seed = seed * 1_664_525 + 1_013_904_223; }
        return (double)seed / uint.MaxValue * 2 - 1;
    }

    /// State-variable band-pass: shapes noise into metal friction, swooshes and spray.
    sealed class BandPass
    {
        double low, band;
        public double Run(double x, double cutoff, double damping)
        {
            var f = 2 * Math.Sin(Math.PI * Math.Min(cutoff, Rate / 6.5) / Rate);
            low += f * band;
            var high = x - low - damping * band;
            band += f * high;
            return band;
        }
    }

    static double[] Samples(double seconds, Func<double, double> f)
    {
        var n = Math.Max(1, (int)(seconds * Rate));
        var out_ = new double[n];
        for (int i = 0; i < n; i++) out_[i] = f(i / Rate);
        return out_;
    }

    static float[] ClipOf(double seconds, Func<double, double> f) => Samples(seconds, f).Select(v => (float)v).ToArray();

    /// Lays parts down at their start times.
    static float[] Mix(double seconds, params (double At, double[] Part)[] parts)
    {
        var out_ = new double[(int)(seconds * Rate)];
        foreach (var (at, part) in parts)
        {
            var offset = (int)(at * Rate);
            for (int i = 0; i < part.Length && offset + i < out_.Length; i++) out_[offset + i] += part[i];
        }
        return out_.Select(v => (float)(Math.Tanh(v * 1.1) / 1.1)).ToArray();
    }

    static double Click(double t, double pitch)
    {
        if (t < 0) return 0;
        var body = Math.Exp(-t * 170) * (0.6 * Math.Sin(2 * Math.PI * pitch * t) + 0.22 * Math.Sin(2 * Math.PI * pitch * 2.01 * t));
        return body + Noise() * Math.Exp(-t * 1100) * 0.3;
    }

    /// A metal-on-metal clack: band-passed transient plus inharmonic ringing.
    static double[] Clack(double tone, double gain)
    {
        var bp = new BandPass();
        return Samples(0.16, u =>
        {
            var w = 2 * Math.PI * tone * u;
            var hit = bp.Run(Noise(), 3300, 0.6) * Math.Exp(-u * 380) * 1.3;
            var p1 = Math.Sin(w);
            var p2 = 0.5 * Math.Exp(-u * 30) * Math.Sin(w * 2.76);
            var p3 = 0.25 * Math.Exp(-u * 60) * Math.Sin(w * 5.4);
            var ring = (p1 + p2 + p3) * Math.Exp(-u * 55) * 0.32;
            var tick = Noise() * Math.Exp(-u * 2500) * 0.45;
            return (hit + ring + tick) * gain;
        });
    }

    /// Low body knock with a quick pitch drop.
    static double[] Thump(double freq, double decay, double gain)
    {
        var phase = 0.0;
        return Samples(Math.Min(2.6, 6 / decay), u =>
        {
            phase += 2 * Math.PI * freq * (1 + 0.8 * Math.Exp(-u * 50)) / Rate;
            return Math.Sin(phase) * Math.Exp(-u * decay) * gain;
        });
    }

    /// Sliding friction (a slide or bolt travelling), noise swept between two pitches.
    static double[] Scrape(double duration, double f0, double f1, double gain, double damping = 0.9)
    {
        var bp = new BandPass();
        return Samples(duration, u =>
        {
            var k = u / duration;
            var env = Math.Pow(Math.Sin(Math.PI * k), 0.7);
            return bp.Run(Noise(), f0 + (f1 - f0) * k, damping) * env * gain;
        });
    }

    /// A bell-like metal ring (blade, pin, spoon).
    static double[] Ring(double freq, double decay, double gain)
    {
        (double, double, double)[] partials = { (1, 1, 1), (2.41, 0.5, 1.4), (3.93, 0.3, 2), (5.6, 0.18, 3) };
        return Samples(Math.Min(2, 7 / decay), u =>
            partials.Aggregate(0.0, (sum, p) => sum + Math.Sin(2 * Math.PI * freq * p.Item1 * u) * p.Item2 * Math.Exp(-u * decay * p.Item3))
            * Math.Min(1, u / 0.002) * gain);
    }

    static double[] Whoosh(double duration, double f0, double f1, double gain)
    {
        var bp = new BandPass();
        return Samples(duration, u =>
        {
            var k = u / duration;
            return bp.Run(Noise(), f0 + (f1 - f0) * k, 1.2) * Math.Pow(Math.Sin(Math.PI * k), 1.5) * gain;
        });
    }

    // MARK: - Sounds

    public static float[] Render(SfxKind kind)
    {
        switch (kind)
        {
            case SfxKind.Tick:
                return ClipOf(0.04, t => Click(t, 2300));

            case SfxKind.Page:
                return ClipOf(0.1, t => Click(t, 2700) + Click(t - 0.045, 2000));

            case SfxKind.Denied:
                return ClipOf(0.12, t => (Math.Sin(2 * Math.PI * 140 * t) > 0 ? 1.0 : -1.0) * 0.25 * Math.Exp(-t * 22));

            case SfxKind.Open:
            {
                // Band-passed noise sweeping upward, over a soft low thump.
                var bp = new BandPass();
                const double duration = 0.24;
                return ClipOf(duration, t =>
                {
                    var swoosh = bp.Run(Noise(), 450 + 2600 * (t / duration), 0.5);
                    var envelope = Math.Min(1, t / 0.05) * Math.Exp(-Math.Max(0, t - 0.05) * 14);
                    var low = Math.Sin(2 * Math.PI * (120 - 160 * t) * t) * Math.Exp(-t * 18) * 0.5;
                    return swoosh * envelope * 0.55 + low;
                });
            }

            case SfxKind.Passed:
            {
                (double Start, double Freq)[] notes = { (0, 659.25), (0.12, 987.77), (0.12, 1318.5) };
                return ClipOf(1.0, t => notes.Aggregate(0.0, (sum, note) =>
                {
                    var u = t - note.Start;
                    if (u < 0) return sum;
                    var env = Math.Min(1, u / 0.006) * Math.Exp(-u * 3.2);
                    var voice = Math.Sin(2 * Math.PI * note.Freq * u) + 0.3 * Math.Sin(2 * Math.PI * note.Freq * 2 * u) + 0.1 * Math.Sin(2 * Math.PI * note.Freq * 3 * u);
                    return sum + voice * env * 0.28;
                }));
            }

            case SfxKind.Wanted:
                // Two quick police "wee-woo" blips.
                return ClipOf(0.5, t =>
                {
                    var high = (int)(t / 0.125) % 2 == 0;
                    var f = high ? 1180.0 : 860.0;
                    var tone = Math.Sin(2 * Math.PI * f * t) + 0.35 * Math.Sin(2 * Math.PI * f * 3 * t);
                    var gate = Math.Min(1, (t % 0.125) / 0.01);
                    return tone * gate * Math.Exp(-t * 2.4) * 0.3;
                });

            case SfxKind.Evaded:
            {
                (double Start, double Freq)[] notes = { (0, 987.77), (0.1, 783.99), (0.2, 587.33) };
                return ClipOf(0.75, t => notes.Aggregate(0.0, (sum, note) =>
                {
                    var u = t - note.Start;
                    if (u < 0) return sum;
                    return sum + Math.Sin(2 * Math.PI * note.Freq * u) * Math.Min(1, u / 0.005) * Math.Exp(-u * 6) * 0.3;
                }));
            }

            case SfxKind.Wasted:
            {
                // Time slows: a reversed swell and a sinking tone, then a huge reverberant boom.
                const double hitAt = 0.42;
                double lp = 0, swellPhase = 0;
                var swell = Samples(hitAt, u =>
                {
                    var k = u / hitAt;
                    lp += (0.02 + 0.12 * k) * (Noise() - lp);
                    swellPhase += 2 * Math.PI * (330 - 220 * k) / Rate;
                    return (lp * 1.6 + Math.Sin(swellPhase) * 0.22) * Math.Pow(k, 3);
                });
                var impact = Thump(46, 2.1, 1.25);
                var rumble = 0.0;
                for (int i = 0; i < impact.Length; i++)
                {
                    var u = i / Rate;
                    rumble += 0.03 * (Noise() - rumble);
                    impact[i] += rumble * Math.Exp(-u * 4.5) * 2.2 + Math.Sin(2 * Math.PI * (70 - 30 * Math.Min(u, 1)) * u) * Math.Exp(-u * 1.6) * 0.45;
                }
                var parts = new List<(double, double[])> { (0, swell), (hitAt, impact) };
                foreach (var (delay, gain) in new[] { (0.09, 0.34), (0.17, 0.25), (0.26, 0.18), (0.37, 0.12), (0.5, 0.08) })
                    parts.Add((hitAt + delay, impact.Select(v => v * gain).ToArray()));
                return Mix(3.0, parts.ToArray());
            }

            case SfxKind.RackPistol:
                return Mix(0.45, (0, Clack(2400, 0.7)), (0.015, Scrape(0.07, 1800, 2600, 0.45)),
                    (0.12, Clack(1900, 1.0)), (0.12, Thump(130, 30, 0.6)));

            case SfxKind.RackRifle:
                return Mix(0.55, (0, Scrape(0.09, 1200, 2000, 0.5)), (0, Clack(2100, 0.6)),
                    (0.2, Clack(1500, 1.1)), (0.2, Thump(95, 22, 0.8)), (0.2, Ring(1800, 14, 0.22)));

            case SfxKind.RackBolt:
                return Mix(0.75, (0, Clack(3000, 0.5)), (0.07, Scrape(0.1, 1500, 2400, 0.45)), (0.18, Clack(2200, 0.6)),
                    (0.3, Scrape(0.08, 2400, 1500, 0.45)), (0.4, Clack(1700, 1.0)), (0.4, Thump(110, 28, 0.5)));

            case SfxKind.RackPump:
                // The classic "chk-chk".
                return Mix(0.6, (0, Scrape(0.06, 900, 1600, 0.8, 0.7)), (0.05, Clack(1300, 0.9)), (0.05, Thump(90, 25, 0.7)),
                    (0.2, Scrape(0.05, 1600, 900, 0.8, 0.7)), (0.24, Clack(1100, 1.25)), (0.24, Thump(80, 22, 0.9)));

            case SfxKind.RackHeavy:
            {
                var phase = 0.0;
                var whir = Samples(0.75, u =>
                {
                    phase += 2 * Math.PI * (180 + 340 * Math.Min(u / 0.6, 1)) / Rate;
                    var motor = 0.6 + 0.4 * Math.Sin(2 * Math.PI * 38 * u);
                    return (Math.Sin(phase) + 0.3 * Math.Sin(phase * 2)) * motor * Math.Min(1, u / 0.1) * Math.Exp(-Math.Max(0, u - 0.55) * 12) * 0.16;
                });
                return Mix(0.95, (0, Thump(65, 10, 1.0)), (0, Clack(900, 1.0)), (0, Ring(600, 8, 0.28)), (0.12, whir));
            }

            case SfxKind.PinPull:
                return Mix(0.7, (0, Clack(4200, 0.3)), (0.02, Ring(3400, 9, 0.45)), (0.22, Ring(5200, 18, 0.25)),
                    (0.22, Clack(2600, 0.25)));

            case SfxKind.BladeDraw:
                return Mix(0.75, (0, Scrape(0.28, 2500, 7500, 0.9, 0.5)), (0.22, Ring(4100, 6, 0.33)),
                    (0.22, Ring(6200, 9, 0.18)));

            default: // MeleeSwing
                return Mix(0.5, (0, Whoosh(0.22, 500, 2200, 0.9)), (0.22, Thump(110, 26, 0.7)), (0.22, Clack(800, 0.4)));
        }
    }

    static byte[] Wav(float[] samples)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        var bytes = (uint)(samples.Length * 2);
        w.Write("RIFF"u8); w.Write(36 + bytes);
        w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16u); w.Write((ushort)1); w.Write((ushort)1); w.Write((uint)Rate); w.Write((uint)Rate * 2); w.Write((ushort)2); w.Write((ushort)16);
        w.Write("data"u8); w.Write(bytes);
        foreach (var s in samples) w.Write((short)(Math.Clamp(s, -1f, 1f) * 32_000));
        w.Flush();
        return ms.ToArray();
    }
}

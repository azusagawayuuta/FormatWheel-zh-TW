using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace FormatWheel.Win;

/// Overlapping playback of the synthesized clips through one always-running mixer.
sealed class SoundPlayer : IDisposable
{
    static readonly WaveFormat Format = WaveFormat.CreateIeeeFloatWaveFormat(44_100, 1);
    readonly Dictionary<SfxKind, float[]> samples = new();
    MixingSampleProvider? mixer;
    WaveOutEvent? output;

    public void Start()
    {
        try
        {
            foreach (var kind in Enum.GetValues<SfxKind>())
            {
                using var reader = new WaveFileReader(new MemoryStream(Sfx.Clip(kind)));
                var provider = reader.ToSampleProvider();
                var list = new List<float>();
                var buf = new float[4096];
                int n;
                while ((n = provider.Read(buf, 0, buf.Length)) > 0) list.AddRange(buf.AsSpan(0, n).ToArray());
                samples[kind] = list.ToArray();
            }
            mixer = new MixingSampleProvider(Format) { ReadFully = true };
            output = new WaveOutEvent { DesiredLatency = 70, NumberOfBuffers = 3 };
            output.Init(mixer);
            output.Play();
        }
        catch (Exception e)
        {
            Log.Write($"sound: unavailable ({e.Message})");
            output?.Dispose();
            output = null;
            mixer = null;
        }
    }

    public void Play(SfxKind kind, double after = 0)
    {
        if (!Settings.Shared.Sound || mixer == null || !samples.TryGetValue(kind, out var data)) return;
        ISampleProvider clip = new VolumeSampleProvider(new ArraySampleProvider(data)) { Volume = Sfx.Volume(kind) };
        if (after > 0) clip = new OffsetSampleProvider(clip) { DelayBy = TimeSpan.FromSeconds(after) };
        mixer.AddMixerInput(clip);
    }

    public void Dispose() => output?.Dispose();

    sealed class ArraySampleProvider(float[] data) : ISampleProvider
    {
        int position;
        public WaveFormat WaveFormat => Format;
        public int Read(float[] buffer, int offset, int count)
        {
            var n = Math.Min(count, data.Length - position);
            if (n <= 0) return 0;
            Array.Copy(data, position, buffer, offset, n);
            position += n;
            return n;
        }
    }
}

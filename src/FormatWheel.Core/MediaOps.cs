using System.Globalization;

namespace FormatWheel;

/// Video and audio through the bundled ffmpeg. The Mac version uses AVFoundation and VideoToolbox where it can;
/// here the fastest working H.264/HEVC encoder on this PC is picked once (graphics card first, then Windows' own).
public static class MediaOps
{
    // MARK: - Plumbing

    public static string Ffmpeg() => Shell.Ffmpeg ?? throw new FWError(Shell.InstallHint("ffmpeg"));

    static async Task<string?> Probe(string path, params string[] args)
    {
        var probe = Shell.Find("ffprobe");
        if (probe == null) return null;
        try { return (await Shell.Run(probe, new[] { "-v", "error" }.Concat(args).Append(path))).Trim(); }
        catch { return null; }
    }

    public static async Task<double> Duration(string path)
    {
        var s = await Probe(path, "-show_entries", "format=duration", "-of", "default=nw=1:nk=1");
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && d > 0 ? d : 0;
    }

    /// Video stream bitrate in bits per second (0 when unknown).
    public static async Task<long> VideoBitrate(string path)
    {
        foreach (var entry in new[] { new[] { "-select_streams", "v:0", "-show_entries", "stream=bit_rate" }, new[] { "-show_entries", "format=bit_rate" } })
        {
            var s = await Probe(path, entry.Concat(new[] { "-of", "default=nw=1:nk=1" }).ToArray());
            if (long.TryParse(s?.Split('\n')[0].Trim(), out var rate) && rate > 0) return rate;
        }
        return 0;
    }

    public static async Task<int> SampleRate(string path)
    {
        var s = await Probe(path, "-select_streams", "a:0", "-show_entries", "stream=sample_rate", "-of", "default=nw=1:nk=1");
        return int.TryParse(s?.Split('\n')[0].Trim(), out var r) && r > 0 ? r : 48_000;
    }

    static async Task<(string? video, string? audio)> Codecs(string path)
    {
        var v = await Probe(path, "-select_streams", "v:0", "-show_entries", "stream=codec_name", "-of", "default=nw=1:nk=1");
        var a = await Probe(path, "-select_streams", "a:0", "-show_entries", "stream=codec_name", "-of", "default=nw=1:nk=1");
        return (string.IsNullOrWhiteSpace(v) ? null : v.Split('\n')[0].Trim(), string.IsNullOrWhiteSpace(a) ? null : a.Split('\n')[0].Trim());
    }

    public static async Task<bool> HasAudio(string path) => (await Codecs(path)).audio != null;

    public static async Task Ff(string input, IEnumerable<string> args, string output, double? limit = null, ProgressFn? progress = null)
    {
        var exe = Ffmpeg();
        var total = await Duration(input);
        if (limit is double l && total > 0) total = Math.Min(total, l);
        var full = new[] { "-hide_banner", "-nostdin", "-y", "-loglevel", "error", "-progress", "pipe:1", "-nostats", "-i", input }
            .Concat(args).Append(output);
        try
        {
            await Shell.Run(exe, full, onLine: line =>
            {
                if (total <= 0 || progress == null || !line.StartsWith("out_time_us=")) return;
                if (double.TryParse(line["out_time_us=".Length..], NumberStyles.Float, CultureInfo.InvariantCulture, out var us))
                    progress(Math.Min(1, Math.Max(0, us / 1_000_000 / total)));
            });
        }
        catch
        {
            Out.TryDelete(output);
            throw;
        }
    }

    public static string ScaleFilter(int maxSide) =>
        $"scale='if(gt(iw,ih),min({maxSide},iw),-2)':'if(gt(iw,ih),-2,min({maxSide},ih))':flags=lanczos";

    // MARK: - Encoders

    static readonly SemaphoreSlim probeGate = new(1, 1);
    static readonly Dictionary<string, string?> chosen = new();

    static readonly string[] H264Candidates = OperatingSystem.IsMacOS()
        ? new[] { "h264_videotoolbox", "libopenh264" }
        : new[] { "h264_nvenc", "h264_qsv", "h264_amf", "h264_mf", "libopenh264" };
    static readonly string[] HevcCandidates = OperatingSystem.IsMacOS()
        ? new[] { "hevc_videotoolbox" }
        : new[] { "hevc_nvenc", "hevc_qsv", "hevc_amf", "hevc_mf" };

    static string[] PixFmt(string encoder) => encoder switch
    {
        "h264_qsv" or "hevc_qsv" or "h264_mf" or "hevc_mf" => new[] { "-pix_fmt", "nv12" },
        _ => new[] { "-pix_fmt", "yuv420p" },
    };

    static async Task<string?> Pick(string family, string[] candidates)
    {
        await probeGate.WaitAsync();
        try
        {
            if (chosen.TryGetValue(family, out var hit)) return hit;
            var exe = Ffmpeg();
            foreach (var encoder in candidates)
            {
                try
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                    await Shell.Run(exe, new[] { "-hide_banner", "-nostdin", "-loglevel", "error", "-f", "lavfi", "-i", "testsrc2=s=640x360:d=0.5:r=30" }
                        .Concat(new[] { "-frames:v", "10", "-c:v", encoder, "-b:v", "2M" }).Concat(PixFmt(encoder)).Concat(new[] { "-f", "null", "-" }), token: cts.Token);
                    chosen[family] = encoder;
                    Log.Write($"media: {family} encoder = {encoder}");
                    return encoder;
                }
                catch { }
            }
            chosen[family] = null;
            Log.Write($"media: no working {family} encoder");
            return null;
        }
        finally { probeGate.Release(); }
    }

    static async Task<string[]> H264(string bitrate)
    {
        var encoder = await Pick("h264", H264Candidates) ?? throw new FWError("這台電腦找不到可用的 H.264 編碼器");
        return new[] { "-c:v", encoder, "-b:v", bitrate }.Concat(PixFmt(encoder)).ToArray();
    }

    static async Task<string[]> Hevc(long bitrate)
    {
        var encoder = await Pick("hevc", HevcCandidates)
            ?? throw new FWError("這台電腦沒有 HEVC 編碼器：需要顯示卡支援，或從 Microsoft Store 安裝「HEVC 影片延伸模組」");
        return new[] { "-c:v", encoder, "-b:v", bitrate.ToString() }.Concat(PixFmt(encoder)).ToArray();
    }

    static readonly HashSet<string> Mp4Video = new() { "h264", "hevc", "mpeg4", "av1" };
    static readonly HashSet<string> Mp4Audio = new() { "aac", "mp3", "alac", "ac3", "eac3", "opus", "flac" };

    /// Re-wraps without re-encoding when the codecs fit the container, otherwise re-encodes (AVAssetExportSession's passthrough).
    static async Task ExportBest(string input, string container, string output, ProgressFn progress)
    {
        var (video, audio) = await Codecs(input);
        var videoOk = video != null && (Mp4Video.Contains(video) || (container == "mov" && video is "prores" or "mjpeg"));
        var audioOk = audio == null || Mp4Audio.Contains(audio) || (container == "mov" && audio.StartsWith("pcm_"));
        if (videoOk && audioOk)
        {
            var args = new List<string> { "-map", "0:v:0", "-map", "0:a?", "-c", "copy" };
            if (video == "hevc") args.AddRange(new[] { "-tag:v", "hvc1" });
            if (container == "mp4") args.AddRange(new[] { "-movflags", "+faststart" });
            try
            {
                await Ff(input, args, output, progress: progress);
                return;
            }
            catch { }
        }
        var encode = (await H264("5M")).Concat(new[] { "-c:a", "aac", "-b:a", "192k" }).ToList();
        if (container == "mp4") encode.AddRange(new[] { "-movflags", "+faststart" });
        await Ff(input, encode, output, progress: progress);
    }

    // MARK: - Video

    public static async Task<OpResult> Video(string id, string path, ProgressFn progress)
    {
        switch (id)
        {
            case "vid.to.mp4":
            {
                var output = Out.Url(path, "mp4");
                await ExportBest(path, "mp4", output, progress);
                return new OpResult(output);
            }
            case "vid.to.mov":
            {
                var output = Out.Url(path, "mov");
                await ExportBest(path, "mov", output, progress);
                return new OpResult(output);
            }
            case "vid.to.hevc":
            {
                var output = Out.Url(path, "mp4", "HEVC");
                // HEVC holds the same quality at roughly half the H.264 bitrate, so aim there.
                var source = await VideoBitrate(path);
                var target = Math.Max(1_200_000, Math.Min(25_000_000, (source > 0 ? source : 8_000_000) / 2));
                await Ff(path, (await Hevc(target)).Concat(new[] { "-tag:v", "hvc1", "-c:a", "aac", "-b:a", "192k", "-movflags", "+faststart" }), output, progress: progress);
                return new OpResult(output);
            }
            case "vid.to.webm":
            {
                var output = Out.Url(path, "webm");
                await Ff(path, new[] { "-c:v", "libvpx-vp9", "-crf", "32", "-b:v", "0", "-row-mt", "1", "-deadline", "good", "-cpu-used", "4",
                                       "-c:a", "libopus", "-b:a", "128k" }, output, progress: progress);
                return new OpResult(output);
            }
            case "vid.to.gif":
            {
                var output = Out.Url(path, "gif");
                var length = await Duration(path);
                var graph = $"fps=12,{ScaleFilter(540)},split[a][b];[a]palettegen=max_colors=200:stats_mode=diff[p];[b][p]paletteuse=dither=bayer:bayer_scale=4:diff_mode=rectangle";
                await Ff(path, new[] { "-t", "30", "-filter_complex", graph, "-loop", "0" }, output, limit: 30, progress: progress);
                return new OpResult(output, length > 30 ? "只取了前 30 秒" : null);
            }
            case "vid.to.mp3":
            {
                var output = Out.Url(path, "mp3");
                await Ff(path, new[] { "-vn", "-c:a", "libmp3lame", "-q:a", "2" }, output, progress: progress);
                return new OpResult(output);
            }
            case "vid.to.m4a":
            {
                var output = Out.Url(path, "m4a");
                var (_, audio) = await Codecs(path);
                if (audio == null) throw new FWError("這個影片沒有聲音");
                var codec = audio == "aac" ? new[] { "-c:a", "copy" } : new[] { "-c:a", "aac", "-b:a", "192k" };
                await Ff(path, new[] { "-vn" }.Concat(codec), output, progress: progress);
                return new OpResult(output);
            }
            case "vid.to.wav":
            {
                var output = Out.Url(path, "wav");
                await Ff(path, new[] { "-vn", "-c:a", "pcm_s16le" }, output, progress: progress);
                return new OpResult(output);
            }
            case "vid.compress":
            {
                var output = Out.Url(path, "mp4", "壓縮");
                await Ff(path, (await H264("3M")).Concat(new[] { "-vf", ScaleFilter(1920), "-c:a", "aac", "-b:a", "128k", "-movflags", "+faststart" }),
                         output, progress: progress);
                return ImageOps.ShrinkResult(path, output);
            }
            case "vid.mute":
            {
                var ext = Out.Ext(path).ToLowerInvariant();
                ext = new[] { "mp4", "mov", "m4v", "mkv", "webm" }.Contains(ext) ? ext : "mp4";
                var output = Out.Url(path, ext, "靜音");
                await Ff(path, new[] { "-map", "0:v", "-c", "copy", "-an" }, output, progress: progress);
                return new OpResult(output);
            }
            case "vid.720p":
            {
                var output = Out.Url(path, "mp4", "720P");
                await Ff(path, new[] { "-vf", ScaleFilter(1280) }.Concat(await H264("5M"))
                    .Concat(new[] { "-c:a", "aac", "-b:a", "192k", "-movflags", "+faststart" }), output, progress: progress);
                return new OpResult(output);
            }
            case "vid.cover":
            {
                var output = Out.Url(path, "jpg", "封面");
                var length = await Duration(path);
                var at = length > 2 ? Math.Min(1.0, length * 0.1) : 0;
                await Ff(path, new[] { "-ss", at.ToString(CultureInfo.InvariantCulture), "-frames:v", "1", "-q:v", "2" }, output, progress: progress);
                return new OpResult(output);
            }
            case "vid.fast" or "vid.slow":
            {
                var fast = id == "vid.fast";
                var output = Out.Url(path, "mp4", fast ? "2倍速" : "慢放");
                var args = new List<string> { "-filter:v", fast ? "setpts=0.5*PTS" : "setpts=2.0*PTS" };
                if (await HasAudio(path)) args.AddRange(new[] { "-filter:a", fast ? "atempo=2.0" : "atempo=0.5", "-c:a", "aac", "-b:a", "160k" });
                args.AddRange(await H264("5M"));
                args.AddRange(new[] { "-movflags", "+faststart" });
                await Ff(path, args, output, progress: p => progress(fast ? Math.Min(1, p * 2) : p / 2));
                return new OpResult(output);
            }
            default:
                throw new FWError($"未知操作 {id}");
        }
    }

    // MARK: - Audio

    /// Codec arguments that keep an audio file in its own format.
    static (string ext, string[] args) SameFormatAudio(string path) => Catalog.CanonicalExt(Out.Ext(path)) switch
    {
        "mp3" => ("mp3", new[] { "-c:a", "libmp3lame", "-q:a", "2" }),
        "wav" => ("wav", new[] { "-c:a", "pcm_s16le" }),
        "aiff" => ("aiff", new[] { "-c:a", "pcm_s16be" }),
        "flac" => ("flac", new[] { "-c:a", "flac" }),
        "opus" => ("opus", new[] { "-c:a", "libopus", "-b:a", "128k" }),
        _ => ("m4a", new[] { "-c:a", "aac", "-b:a", "192k" }),
    };

    public static async Task<OpResult> Audio(string id, string path, ProgressFn progress)
    {
        async Task<OpResult> Simple(string ext, string[] codec, string? suffix = null)
        {
            var output = Out.Url(path, ext, suffix);
            await Ff(path, new[] { "-vn" }.Concat(codec), output, progress: progress);
            return new OpResult(output);
        }
        switch (id)
        {
            case "aud.to.mp3": return await Simple("mp3", new[] { "-c:a", "libmp3lame", "-q:a", "2" });
            case "aud.to.m4a": return await Simple("m4a", new[] { "-c:a", "aac", "-b:a", "256k" });
            case "aud.to.wav": return await Simple("wav", new[] { "-c:a", "pcm_s16le" });
            case "aud.to.aiff": return await Simple("aiff", new[] { "-c:a", "pcm_s16be" });
            case "aud.to.flac": return await Simple("flac", new[] { "-c:a", "flac" });
            case "aud.to.opus": return await Simple("opus", new[] { "-c:a", "libopus", "-b:a", "128k" });
            case "aud.to.alac": return await Simple("m4a", new[] { "-c:a", "alac" }, "無損");
            case "aud.to.m4r":
            {
                var output = Out.Url(path, "m4r", "鈴聲");
                var length = await Duration(path);
                await Ff(path, new[] { "-vn", "-t", "40", "-c:a", "aac", "-b:a", "256k", "-f", "ipod" }, output, limit: 40, progress: progress);
                return new OpResult(output, length > 40 ? "擷取了前 40 秒" : null);
            }
            case "aud.compress":
            {
                var output = Out.Url(path, "m4a", "壓縮");
                await Ff(path, new[] { "-vn", "-c:a", "aac", "-b:a", "96k" }, output, progress: progress);
                return ImageOps.ShrinkResult(path, output);
            }
            case "aud.mono" or "aud.loud" or "aud.fast":
            {
                var same = SameFormatAudio(path);
                var rate = await SampleRate(path);
                var (suffix, filter) = id switch
                {
                    "aud.mono" => ("單聲道", new[] { "-ac", "1" }),
                    // loudnorm upsamples to 192 kHz internally; write back at the source rate.
                    "aud.loud" => ("響度統一", new[] { "-af", "loudnorm=I=-16:TP=-1.5:LRA=11", "-ar", rate.ToString() }),
                    _ => ("1.5倍速", new[] { "-af", "atempo=1.5" }),
                };
                var output = Out.Url(path, same.ext, suffix);
                await Ff(path, new[] { "-vn" }.Concat(filter).Concat(same.args), output,
                         progress: p => progress(id == "aud.fast" ? Math.Min(1, p * 1.5) : p));
                return new OpResult(output);
            }
            default:
                throw new FWError($"未知操作 {id}");
        }
    }
}

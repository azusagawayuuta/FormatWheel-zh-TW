using ImageMagick;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace FormatWheel;

/// 摳圖: the Mac uses Vision's foreground mask; here a bundled ISNet (DIS, Apache-2.0) model does the same job.
public static class Matting
{
    const int Side = 1024;
    static InferenceSession? session;
    static readonly object gate = new();

    public static string ModelPath => Path.Combine(Platform.ToolsDir, "models", "isnet-general-use.onnx");

    static InferenceSession Session()
    {
        lock (gate)
        {
            if (session != null) return session;
            if (!File.Exists(ModelPath)) throw new FWError("找不到摳圖模型：請保留 Tools\\models 資料夾");
            var options = new SessionOptions { GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL };
            session = new InferenceSession(ModelPath, options);
            return session;
        }
    }

    public static MagickImage RemoveBackground(MagickImage source)
    {
        var s = Session();
        int w = (int)source.Width, h = (int)source.Height;

        using var small = (MagickImage)source.Clone();
        ImageOps.Flatten(small);
        small.ColorSpace = ColorSpace.sRGB;
        small.FilterType = FilterType.Lanczos;
        small.Resize(new MagickGeometry(Side, Side) { IgnoreAspectRatio = true });
        var rgb = small.GetPixels().ToByteArray(PixelMapping.RGB) ?? throw new FWError("摳圖失敗");
        float max = 1e-6f;
        foreach (var v in rgb) if (v > max) max = v;

        var input = new DenseTensor<float>(new[] { 1, 3, Side, Side });
        for (int y = 0; y < Side; y++)
            for (int x = 0; x < Side; x++)
            {
                int p = (y * Side + x) * 3;
                for (int c = 0; c < 3; c++) input[0, c, y, x] = rgb[p + c] / max - 0.5f;
            }

        var name = s.InputMetadata.Keys.First();
        using var results = s.Run(new[] { NamedOnnxValue.CreateFromTensor(name, input) });
        var pred = results.First().AsTensor<float>();
        float lo = float.MaxValue, hi = float.MinValue;
        var mask = new float[Side * Side];
        for (int y = 0; y < Side; y++)
            for (int x = 0; x < Side; x++)
            {
                var v = pred[0, 0, y, x];
                mask[y * Side + x] = v;
                if (v < lo) lo = v;
                if (v > hi) hi = v;
            }
        var range = Math.Max(hi - lo, 1e-6f);
        var bytes = new byte[Side * Side];
        double covered = 0;
        for (int i = 0; i < mask.Length; i++)
        {
            var a = (mask[i] - lo) / range;
            bytes[i] = (byte)Math.Clamp(a * 255, 0, 255);
            covered += a;
        }
        if (hi - lo < 0.05 || covered / mask.Length < 0.004) throw new FWError("沒找到能摳出來的主體");

        using var alpha = new MagickImage(bytes, new MagickReadSettings { Width = Side, Height = Side, Format = MagickFormat.Gray, Depth = 8 });
        alpha.FilterType = FilterType.Lanczos;
        alpha.Resize(new MagickGeometry((uint)w, (uint)h) { IgnoreAspectRatio = true });
        alpha.ColorType = ColorType.Grayscale;

        var result = (MagickImage)source.Clone();
        result.ColorSpace = ColorSpace.sRGB;
        result.Alpha(AlphaOption.Set);
        result.Composite(alpha, CompositeOperator.CopyAlpha);
        result.Strip();
        return result;
    }
}

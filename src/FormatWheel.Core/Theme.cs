using System.Text.Json;
using SkiaSharp;

namespace FormatWheel;

/// Highlight colour, named after the GTA V crew whose HUD colour it borrows.
public enum Crew { Online, Michael, Franklin, Trevor }
public enum WheelSize { Small, Medium, Large }
public enum IconStyle { Formats, Weapons }

public static class Enums
{
    public static readonly Crew[] Crews = { Crew.Online, Crew.Michael, Crew.Franklin, Crew.Trevor };
    public static readonly WheelSize[] Sizes = { WheelSize.Small, WheelSize.Medium, WheelSize.Large };
    public static readonly IconStyle[] Styles = { IconStyle.Formats, IconStyle.Weapons };

    public static string Title(this Crew c) => c switch
    {
        Crew.Online => "線上模式 · 藍",
        Crew.Michael => "麥克 · 天藍",
        Crew.Franklin => "富蘭克林 · 綠",
        _ => "崔佛 · 橙",
    };

    public static SKColor Color(this Crew c) => c switch
    {
        Crew.Online => Col.Rgb(0.20, 0.50, 0.90),
        Crew.Michael => Col.Rgb(0.40, 0.71, 0.83),
        Crew.Franklin => Col.Rgb(0.42, 0.82, 0.45),
        _ => Col.Rgb(1.00, 0.60, 0.28),
    };

    public static string Title(this WheelSize s) => s switch { WheelSize.Small => "小", WheelSize.Medium => "中", _ => "大" };
    public static float Radius(this WheelSize s) => s switch { WheelSize.Small => 235, WheelSize.Medium => 285, _ => 330 };
    public static string Title(this IconStyle s) => s == IconStyle.Formats ? "格式圖示" : "GTA 武器";
}

public sealed class Settings
{
    public static Settings Shared { get; } = Load();

    public Crew Crew { get; set; } = Crew.Online;
    public WheelSize WheelSize { get; set; } = WheelSize.Medium;
    public IconStyle IconStyle { get; set; } = IconStyle.Formats;
    public bool Sound { get; set; } = true;
    public bool Blur { get; set; } = true;
    public bool Banner { get; set; } = true;
    public bool Welcomed { get; set; }
    public List<string> RecentOutputs { get; set; } = new();

    static string FilePath => Path.Combine(Platform.DataDir, "settings.json");

    static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
        }
        catch { }
        return new Settings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Platform.DataDir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }
}

/// The last few results, for the menu's "最近轉換" list.
public static class Recents
{
    public static IReadOnlyList<string> Items => Settings.Shared.RecentOutputs;

    public static void Add(IEnumerable<string> outputs)
    {
        var urls = outputs.ToList();
        if (urls.Count == 0) return;
        var merged = urls.Concat(Settings.Shared.RecentOutputs.Where(u => !urls.Contains(u))).Take(8).ToList();
        Settings.Shared.RecentOutputs = merged;
        Settings.Shared.Save();
    }
}

public static class Col
{
    public static SKColor Rgb(double r, double g, double b, double a = 1) =>
        new((byte)Math.Round(Math.Clamp(r, 0, 1) * 255), (byte)Math.Round(Math.Clamp(g, 0, 1) * 255),
            (byte)Math.Round(Math.Clamp(b, 0, 1) * 255), (byte)Math.Round(Math.Clamp(a, 0, 1) * 255));
    public static SKColor White(double w, double a = 1) => Rgb(w, w, w, a);
    public static SKColor Alpha(this SKColor c, double a) => c.WithAlpha((byte)Math.Round(Math.Clamp(a, 0, 1) * 255));
    /// NSColor.blended(withFraction:of:)
    public static SKColor Mixed(this SKColor c, SKColor other, double f) => new(
        (byte)Math.Round(c.Red + (other.Red - c.Red) * f), (byte)Math.Round(c.Green + (other.Green - c.Green) * f),
        (byte)Math.Round(c.Blue + (other.Blue - c.Blue) * f), (byte)Math.Round(c.Alpha + (other.Alpha - c.Alpha) * f));
    public static readonly SKColor WhiteC = SKColors.White;
    public static readonly SKColor BlackC = SKColors.Black;
}

public static class Theme
{
    public static SKColor Accent => Settings.Shared.Crew.Color();
    /// "Mission passed" gold.
    public static readonly SKColor Gold = Col.Rgb(0.96, 0.78, 0.27);
    /// "Wasted" red.
    public static readonly SKColor Wasted = Col.Rgb(0.80, 0.12, 0.12);
    /// Stat bar segment for an upgrade (GTA HUD blue).
    public static readonly SKColor Gain = Col.Rgb(0.36, 0.71, 0.90);
    /// Stat bar segment for a downgrade.
    public static readonly SKColor Loss = Col.Rgb(0.90, 0.24, 0.22);
}

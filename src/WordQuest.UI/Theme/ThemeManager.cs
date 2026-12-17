using System.Windows;
using System.Windows.Media;

namespace WordQuest.UI.Theme;

/// <summary>
/// Керує кольоровими палітрами інтерфейсу (світла, темна та платні теми).
/// Усі пензлі зберігаються в Application.Resources, а стилі посилаються на них через DynamicResource,
/// тому зміна теми застосовується миттєво до всіх відкритих вікон.
/// </summary>
public static class ThemeManager
{
    public const string DefaultTheme = "light";

    public sealed record Palette(
        string Id, string DisplayName, bool IsDark,
        string Bg, string BgAlt, string Surface, string SurfaceHover, string SurfaceAlt,
        string Border, string Text, string Muted, string Accent, string AccentHover, string AccentText,
        string Success, string SuccessBg, string Danger, string DangerBg, string Warning, string WarningBg,
        string Selection, string Overlay, string[] Heat, string Shadow);

    public static IReadOnlyList<Palette> Palettes { get; } = new List<Palette>
    {
        new("light", "Світла", false,
             "#F4F6FB", "#FFFFFF", "#FFFFFF", "#E9EEF7", "#F1F4FA",
            "#D5DCE8", "#1A2332", "#5C6A7E", "#3B6FE0", "#2E5CC4", "#FFFFFF",
            "#1E8E5A", "#DDF3E7", "#C43C3C", "#FBE3E3", "#A86A12", "#FBF0DC",
            "#DCE7FB", "#1A2332", new[] { "#E4EAF3", "#C6D7F6", "#8EB1EF", "#5A8AE6", "#2F5EC4" }, "#C9D3E3"),

        new("dark", "Темна", true,
            "#11151C", "#161B24", "#1B212C", "#252D3A", "#202733",
            "#2F3949", "#E8EDF5", "#98A5B8", "#6E9BFF", "#8FB3FF", "#0B1020",
            "#41D190", "#143528", "#F58A8A", "#3A1F22", "#E8B65E", "#3A2E16",
            "#253B63", "#0A0E15", new[] { "#1D2531", "#1F3A66", "#2A559E", "#3F76D6", "#6D9CFF" }, "#000000"),

        new("forest", "Ліс", false,
            "#F0F4EA", "#FBFDF7", "#FFFFFF", "#E7EFDD", "#F5F8EF",
            "#CBD8BD", "#1D2B1B", "#56684F", "#3D7C39", "#31652E", "#FFFFFF",
            "#2B7D46", "#DDF0E0", "#B74B3B", "#F9E2DC", "#9A6A1E", "#F7EEDB",
            "#D8E8CB", "#1D2B1B", new[] { "#E1EAD6", "#C3D9B4", "#98C282", "#68A555", "#3D7C39" }, "#C5D3B7"),

        new("ocean", "Океан", false,
            "#EDF4F9", "#F8FCFE", "#FFFFFF", "#E1EEF7", "#F2F8FC",
            "#C2D7E6", "#10283A", "#4C687D", "#0F6FA8", "#0B5B8B", "#FFFFFF",
            "#1B8A6A", "#DCF2EB", "#BE443C", "#FBE2DF", "#A2711B", "#F8F0DC",
            "#D1E6F4", "#10283A", new[] { "#DDEAF2", "#BBD9EB", "#8ABFDF", "#4C9BC9", "#0F6FA8" }, "#B9D1E2"),

        new("sunset", "Захід сонця", false,
            "#FAF0E8", "#FFF9F5", "#FFFFFF", "#F8E4D5", "#FDF4EE",
            "#E8CBB8", "#33201A", "#785A4D", "#D65F28", "#B54B1B", "#FFFFFF",
            "#2F8759", "#E0F0E5", "#C03E3E", "#FAE0DE", "#AE7616", "#F8EFDA",
            "#F7D6C0", "#33201A", new[] { "#F5E1D3", "#F1C3A4", "#EA9A6B", "#E1793F", "#D65F28" }, "#E4C3AE"),

        new("midnight", "Північ", true,
            "#0E0D1A", "#141327", "#1B1933", "#252246", "#201E3C",
            "#34305C", "#ECE9FF", "#A29CC9", "#9075FF", "#A790FF", "#0C0A1C",
            "#4CD59A", "#16362C", "#FF7B8E", "#3D1F2B", "#F0BE63", "#3C2E15",
            "#302A63", "#080713", new[] { "#1B1933", "#2D2962", "#493EA6", "#6956DD", "#9C8BFF" }, "#000000"),
    };

    public static string CurrentTheme { get; private set; } = DefaultTheme;

    public static Palette Get(string? id)
        => Palettes.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase))
           ?? Palettes[0];

    public static void Apply(string? themeId)
    {
        var p = Get(themeId);
        CurrentTheme = p.Id;
        var app = System.Windows.Application.Current;
        if (app is null) return;

        var r = app.Resources;
        SetBrush(r, "BgBrush", p.Bg);
        SetBrush(r, "BgAltBrush", p.BgAlt);
        SetBrush(r, "SurfaceBrush", p.Surface);
        SetBrush(r, "SurfaceHoverBrush", p.SurfaceHover);
        SetBrush(r, "SurfaceAltBrush", p.SurfaceAlt);
        SetBrush(r, "BorderBrush", p.Border);
        SetBrush(r, "TextBrush", p.Text);
        SetBrush(r, "MutedBrush", p.Muted);
        SetBrush(r, "AccentBrush", p.Accent);
        SetBrush(r, "AccentHoverBrush", p.AccentHover);
        SetBrush(r, "AccentTextBrush", p.AccentText);
        SetBrush(r, "SuccessBrush", p.Success);
        SetBrush(r, "SuccessBgBrush", p.SuccessBg);
        SetBrush(r, "DangerBrush", p.Danger);
        SetBrush(r, "DangerBgBrush", p.DangerBg);
        SetBrush(r, "WarningBrush", p.Warning);
        SetBrush(r, "WarningBgBrush", p.WarningBg);
        SetBrush(r, "SelectionBrush", p.Selection);
        SetBrush(r, "OverlayBrush", p.Overlay);
        SetBrush(r, "ShadowBrush", p.Shadow);
        SetBrush(r, "TransparentBrush", "#00000000");
        for (var i = 0; i < 5; i++)
            SetBrush(r, $"Heat{i}Brush", i < p.Heat.Length ? p.Heat[i] : p.Heat[^1]);
    }

    private static void SetBrush(ResourceDictionary r, string key, string hex)
    {
        var color = (Color)ColorConverter.ConvertFromString(hex)!;
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        r[key] = brush;
    }

    /// <summary>Колір пензля поточного рівня теплової карти (0–4).</summary>
    public static string HeatHex(int level)
    {
        var p = Get(CurrentTheme);
        return p.Heat[Math.Clamp(level, 0, p.Heat.Length - 1)];
    }
}

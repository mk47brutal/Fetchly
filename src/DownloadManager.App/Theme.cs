using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace DownloadManager.UI;

/// <summary>
/// Design tokens. Two warm neutral palettes (warm white / stone and deep charcoal) plus a choice of accent. The brushes
/// are swapped in Application.Resources, and every control references them with DynamicResource, so a theme change
/// is instant. Text and accent colours were checked against WCAG AA (4.5:1) on the surfaces they appear on; where the
/// brief's exact hex failed that check (secondary text #777870, terracotta #C58B65 and sage #657A68 as light-mode
/// fills) a slightly deeper shade of the same hue is used in light mode.
/// </summary>
internal static class Theme
{
    public static readonly string[] Accents = ["Terracotta", "Sage", "Forest", "Ink", "Mono"];

    // name -> (light, dark)
    private static readonly Dictionary<string, (string Light, string Dark)> AccentColors = new()
    {
        ["Terracotta"] = ("#9A5833", "#C58B65"),
        ["Sage"] = ("#55695A", "#8FB596"),
        ["Forest"] = ("#2E6B4F", "#5FB58A"),
        ["Ink"] = ("#2D5394", "#7DA5EA"),
        ["Mono"] = ("#2A2826", "#E9E5DD"),
    };

    public static bool IsDark(string preference) => preference switch
    {
        "Dark" => true,
        "Light" => false,
        _ => SystemUsesDark(),
    };

    private static bool SystemUsesDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int light && light == 0;
        }
        catch { return false; }
    }

    public static void Apply(string preference, string accent = "Terracotta")
    {
        var dark = IsDark(preference);
        var accentHex = AccentColors.TryGetValue(accent, out var pair) ? pair : AccentColors["Terracotta"];
        var accentColor = Parse(dark ? accentHex.Dark : accentHex.Light);

        var window = Parse(dark ? "#1C1D1B" : "#F5F3EE");           // warm white / deep charcoal
        var hover = Parse(dark ? "#282926" : "#EDEAE3");

        var map = new Dictionary<string, Color>
        {
            ["WindowBrush"] = window,
            ["SidebarBrush"] = Parse(dark ? "#20211F" : "#ECE9E1"),   // soft stone
            ["CardBrush"] = Parse(dark ? "#242522" : "#FAF9F6"),
            ["InputBrush"] = Parse(dark ? "#1E1F1D" : "#FFFFFF"),
            ["PopupBrush"] = Parse(dark ? "#2A2B28" : "#FFFFFF"),
            ["LineBrush"] = Parse(dark ? "#33342F" : "#DEDDD6"),
            ["StrongLineBrush"] = Parse(dark ? "#45463F" : "#CAC8BE"),
            ["TextBrush"] = Parse(dark ? "#ECEBE5" : "#242522"),       // charcoal
            ["MutedBrush"] = Parse(dark ? "#A4A59B" : "#62635C"),      // secondary text, >= 5:1 on every light surface
            ["FaintBrush"] = Parse(dark ? "#7C7D74" : "#7C7D74"),      // captions and placeholders
            ["AccentBrush"] = accentColor,
            ["AccentHoverBrush"] = Blend(accentColor, dark ? Colors.White : Colors.Black, 0.12),
            ["AccentFgBrush"] = Parse(dark ? "#151714" : "#FFFFFF"),
            ["PrimaryFillBrush"] = accentColor,
            ["OkBrush"] = Parse(dark ? "#6CC08F" : "#3A7855"),
            ["BadBrush"] = Parse(dark ? "#F0816F" : "#B03A2E"),
            ["WarnBrush"] = Parse(dark ? "#E0B04A" : "#98690F"),
            ["RowHoverBrush"] = hover,
            ["SelectedBrush"] = Blend(window, accentColor, dark ? 0.16 : 0.10),
            ["ScrollThumbBrush"] = Parse(dark ? "#484943" : "#CFCCC2"),
        };

        var resources = Application.Current.Resources;
        foreach (var (key, color) in map) resources[key] = new SolidColorBrush(color);

        resources["ControlRadius"] = new CornerRadius(6);
        resources["CardRadius"] = new CornerRadius(8);
    }

    private static Color Parse(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    /// <summary>Mixes <paramref name="b"/> into <paramref name="a"/> by <paramref name="amount"/> (0 to 1).</summary>
    private static Color Blend(Color a, Color b, double amount) => Color.FromRgb(
        (byte)Math.Round(a.R + (b.R - a.R) * amount),
        (byte)Math.Round(a.G + (b.G - a.G) * amount),
        (byte)Math.Round(a.B + (b.B - a.B) * amount));
}

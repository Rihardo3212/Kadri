using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace Kadri.Screenshots;

/// <summary>
/// Alternative colour schemes, applied over App.axaml for side-by-side previews (--palettes). The one chosen is then
/// written into App.axaml; these never ship.
/// </summary>
internal static class Palettes
{
    internal sealed record Theme(string Page, string Sidebar, string Card, string Inset, string Callout,
        string Accent, string Hover, string Pressed, string Disabled, string OnAccent);

    internal sealed record Palette(string Name, Theme Light, Theme Dark, IReadOnlyDictionary<string, (string Top, string Bottom)> Gradients,
        string? CheckDark = null);

    private static readonly (string, string) Logo = ("#F5A524", "#E5484D");
    private static readonly (string, string) Green = ("#4CD964", "#28A745");
    private static readonly (string, string) Grey = ("#A1A1A8", "#7C7C83");

    public static readonly Palette[] All =
    [
        new("blue",
            new("#F5F5F7", "#EBEBEF", "#FFFFFF", "#EFEFF3", "#E9F2FF", "#007AFF", "#0069DB", "#0058B8", "#9CC9FF", "#FFFFFF"),
            new("#1C1C1E", "#242427", "#2C2C2E", "#252528", "#172A40", "#0A84FF", "#3D9BFF", "#0070DB", "#1C3D63", "#FFFFFF"),
            new Dictionary<string, (string, string)>
            {
                ["TilePhoneBrush"] = ("#4AA3FF", "#0A6CFF"), ["TileDriveBrush"] = ("#9A97FF", "#5E5CE6"),
                ["TileFolderBrush"] = ("#6DD3FB", "#1E9BE0"), ["TileBrandBrush"] = Logo,
                ["TileGreenBrush"] = Green, ["TileGreyBrush"] = Grey, ["ChartBrush"] = ("#5AC8FA", "#007AFF"),
            }),
        new("graphite",
            new("#F5F5F7", "#ECECEE", "#FFFFFF", "#EFEFF2", "#EDEDF0", "#1D1D1F", "#3A3A3C", "#000000", "#C7C7CC", "#FFFFFF"),
            new("#1C1C1E", "#232325", "#2C2C2E", "#252528", "#2A2A2D", "#F5F5F7", "#FFFFFF", "#D1D1D6", "#48484A", "#1D1D1F"),
            new Dictionary<string, (string, string)>
            {
                ["TilePhoneBrush"] = ("#8E8E93", "#636366"), ["TileDriveBrush"] = ("#8E8E93", "#636366"),
                ["TileFolderBrush"] = ("#8E8E93", "#636366"), ["TileBrandBrush"] = ("#8E8E93", "#636366"),
                ["TileGreenBrush"] = ("#8E8E93", "#636366"), ["TileGreyBrush"] = ("#8E8E93", "#636366"),
                ["ChartBrush"] = ("#AEAEB2", "#636366"),
            },
            CheckDark: "#636366"),
        new("warm",
            new("#F7F5F2", "#EEEAE4", "#FFFFFF", "#F0ECE6", "#FDEEE6", "#F26B3A", "#E25A2A", "#C94C20", "#F9C3AE", "#FFFFFF"),
            new("#1D1B19", "#262320", "#2D2A27", "#262320", "#3A2A22", "#FF7A45", "#FF8E61", "#E5683A", "#5A3426", "#FFFFFF"),
            new Dictionary<string, (string, string)>
            {
                ["TilePhoneBrush"] = ("#FFA86B", "#F26B3A"), ["TileDriveBrush"] = ("#FFC75C", "#F5A524"),
                ["TileFolderBrush"] = ("#FF8F87", "#E5484D"), ["TileBrandBrush"] = Logo,
                ["TileGreenBrush"] = Green, ["TileGreyBrush"] = Grey, ["ChartBrush"] = ("#FFC75C", "#F26B3A"),
            }),
    ];

    public static void Apply(Palette palette)
    {
        var app = Application.Current!;
        var resources = (ResourceDictionary)app.Resources;
        foreach (var (variant, theme) in new[] { (ThemeVariant.Light, palette.Light), (ThemeVariant.Dark, palette.Dark) })
        {
            var dictionary = (IResourceDictionary)resources.ThemeDictionaries[variant];
            var colours = new Dictionary<string, string>
            {
                ["PageBrush"] = theme.Page,
                ["SidebarBrush"] = theme.Sidebar,
                ["SidebarTranslucentBrush"] = "#99" + theme.Sidebar[1..],
                ["CardBrush"] = theme.Card,
                ["InsetBrush"] = theme.Inset,
                ["CalloutBrush"] = theme.Callout,
                ["KadriAccentBrush"] = theme.Accent,
                ["AccentHoverBrush"] = theme.Hover,
                ["AccentPressedBrush"] = theme.Pressed,
                ["AccentDisabledBrush"] = theme.Disabled,
                ["AccentButtonBackground"] = theme.Accent,
                ["AccentButtonBackgroundPointerOver"] = theme.Hover,
                ["AccentButtonBackgroundPressed"] = theme.Pressed,
                ["AccentButtonBackgroundDisabled"] = theme.Disabled,
                ["AccentButtonForeground"] = theme.OnAccent,
                ["AccentButtonForegroundPointerOver"] = theme.OnAccent,
                ["AccentButtonForegroundPressed"] = theme.OnAccent,
            };
            foreach (var (key, hex) in colours)
            {
                resources.Remove(key); // a key outside the theme dictionaries would win over them
                dictionary[key] = new SolidColorBrush(Color.Parse(hex));
            }
        }

        foreach (var (key, (top, bottom)) in palette.Gradients)
        {
            resources[key] = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Color.Parse(top), 0), new GradientStop(Color.Parse(bottom), 1) },
            };
        }

        var fluent = app.Styles.OfType<FluentTheme>().Single();
        fluent.Palettes[ThemeVariant.Light].Accent = Color.Parse(palette.Light.Accent);
        fluent.Palettes[ThemeVariant.Dark].Accent = Color.Parse(palette.CheckDark ?? palette.Dark.Accent);
    }
}

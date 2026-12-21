using System.Globalization;
using System.Resources;

namespace Kadri.App.Resources;

/// <summary>
/// User-facing text. English lives in Strings.resx (neutral), Latvian in Strings.lv.resx.
/// Add every new string to both files.
/// </summary>
public static class Strings
{
    private static readonly ResourceManager Manager = new("Kadri.App.Resources.Strings", typeof(Strings).Assembly);

    /// <summary>The UI language. Null follows Windows.</summary>
    public static CultureInfo? Culture { get; set; }

    public static string AppTitle => Get(nameof(AppTitle));

    public static string AppTagline => Get(nameof(AppTagline));

    private static string Get(string name) => Manager.GetString(name, Culture) ?? name;
}

using Kadri.App.Localization;

namespace Kadri.App.ViewModels;

/// <summary>Numbers as people read them.</summary>
public static class Text
{
    /// <summary>"214 MB", "1.4 GB", "212 GB", with a space that never breaks over two lines.</summary>
    public static string Size(long bytes)
    {
        const double Mega = 1024 * 1024;
        var culture = Loc.Instance.Culture;
        var (value, unit) = bytes switch
        {
            >= 1000L * 1024 * 1024 * 1024 => (bytes / Mega / 1024 / 1024, "TB"),
            >= 1000L * 1024 * 1024 => (bytes / Mega / 1024, "GB"),
            _ => (Math.Max(1, bytes / Mega), "MB"),
        };
        return value.ToString(unit != "MB" && value < 9.95 ? "0.0" : "N0", culture) + "\u00A0" + unit;
    }
}

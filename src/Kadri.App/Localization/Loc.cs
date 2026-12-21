using System.ComponentModel;
using System.Globalization;
using System.Resources;

namespace Kadri.App.Localization;

/// <summary>
/// User-facing text in Latvian or English (PLAN.md 5.8), switched live. English is in
/// Resources/Strings.resx (the fallback), Latvian in Resources/Strings.lv.resx.
/// </summary>
public sealed class Loc : INotifyPropertyChanged
{
    private static readonly CultureInfo WindowsCulture = CultureInfo.CurrentUICulture;
    private readonly ResourceManager _resources = new("Kadri.App.Resources.Strings", typeof(Loc).Assembly);

    private Loc() => Culture = Pick("");

    public static Loc Instance { get; } = new();

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Raised after the language changed, on the thread that changed it.</summary>
    public event EventHandler? LanguageChanged;

    public CultureInfo Culture { get; private set; }

    public bool IsLatvian => Culture.TwoLetterISOLanguageName == "lv";

    public string this[string key] => _resources.GetString(key, Culture) ?? key;

    public string Format(string key, params object?[] args) => string.Format(Culture, this[key], args);

    /// <summary>"{0} photo" / "{0} photos", with Latvian rules (1, 21, 31… take the singular, 11 does not).</summary>
    /// <param name="more">Fills {1}, {2}…</param>
    public string Plural(string key, long count, params object?[] more)
    {
        var one = IsLatvian ? count % 10 == 1 && count % 100 != 11 : count == 1;
        return string.Format(Culture, this[key + (one ? ".One" : ".Other")], [count.ToString("N0", Culture), .. more]);
    }

    /// <param name="code">"lv", "en", or empty to follow Windows.</param>
    public void SetLanguage(string code)
    {
        Culture = Pick(code);
        CultureInfo.CurrentUICulture = Culture;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Culture)));
        LanguageChanged?.Invoke(this, EventArgs.Empty);
    }

    private static CultureInfo Pick(string code) => code switch
    {
        "lv" => CultureInfo.GetCultureInfo("lv-LV"),
        "en" => CultureInfo.GetCultureInfo("en-GB"),
        _ => WindowsCulture.TwoLetterISOLanguageName == "lv" ? CultureInfo.GetCultureInfo("lv-LV") : CultureInfo.GetCultureInfo("en-GB"),
    };
}

using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Kadri.App.Tests;

/// <summary>Every text exists in both Latvian and English (CLAUDE.md rules).</summary>
public partial class StringResourceTests
{
    private static Dictionary<string, string> Read(string file) =>
        XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Resources", file))
            .Root!.Elements("data")
            .ToDictionary(d => (string)d.Attribute("name")!, d => (string?)d.Element("value") ?? "");

    [Fact]
    public void Both_languages_have_the_same_keys()
    {
        var en = Read("Strings.resx");
        var lv = Read("Strings.lv.resx");

        Assert.NotEmpty(en);
        Assert.Empty(en.Keys.Except(lv.Keys));
        Assert.Empty(lv.Keys.Except(en.Keys));
    }

    [Fact]
    public void No_text_is_empty_or_untranslated_placeholder()
    {
        foreach (var (key, value) in Read("Strings.resx").Concat(Read("Strings.lv.resx")))
        {
            Assert.False(string.IsNullOrWhiteSpace(value), key);
        }
    }

    [Fact]
    public void Both_languages_use_the_same_placeholders()
    {
        var en = Read("Strings.resx");
        var lv = Read("Strings.lv.resx");
        foreach (var key in en.Keys)
        {
            Assert.True(Placeholders(en[key]).SetEquals(Placeholders(lv[key])), key);
        }
    }

    [Fact]
    public void Plural_texts_come_in_pairs()
    {
        var keys = Read("Strings.resx").Keys.ToHashSet();
        foreach (var key in keys.Where(k => k.EndsWith(".One", StringComparison.Ordinal)))
        {
            Assert.Contains(key[..^4] + ".Other", keys);
        }
    }

    private static HashSet<string> Placeholders(string text) => [.. PlaceholderRegex().Matches(text).Select(m => m.Groups[1].Value)];

    [GeneratedRegex(@"\{(\d+)[^}]*\}")]
    private static partial Regex PlaceholderRegex();
}

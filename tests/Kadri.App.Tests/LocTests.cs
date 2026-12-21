using Kadri.App.Localization;

namespace Kadri.App.Tests;

[Collection(nameof(LocTests))]
public class LocTests : IDisposable
{
    public void Dispose()
    {
        Loc.Instance.SetLanguage("en");
        GC.SuppressFinalize(this);
    }

    [Theory]
    [InlineData(1, "1 photo")]
    [InlineData(0, "0 photos")]
    [InlineData(2, "2 photos")]
    [InlineData(21, "21 photos")]
    public void English_plurals(int count, string expected)
    {
        Loc.Instance.SetLanguage("en");
        Assert.Equal(expected, Loc.Instance.Plural("Photos", count));
    }

    [Theory]
    [InlineData(1, "1 fotogrāfija")]
    [InlineData(21, "21 fotogrāfija")]
    [InlineData(11, "11 fotogrāfijas")]
    [InlineData(2, "2 fotogrāfijas")]
    public void Latvian_plurals_use_latvian_rules(int count, string expected)
    {
        Loc.Instance.SetLanguage("lv");
        Assert.Equal(expected, Loc.Instance.Plural("Photos", count));
    }

    [Fact]
    public void Latvian_singular_is_used_for_1_and_21_but_not_11()
    {
        Loc.Instance.SetLanguage("lv");
        var one = Loc.Instance["NewPhotos.One"];
        var other = Loc.Instance["NewPhotos.Other"];
        Assert.NotEqual(one, other);
        Assert.Equal(string.Format(Loc.Instance.Culture, one, "21"), Loc.Instance.Plural("NewPhotos", 21));
        Assert.Equal(string.Format(Loc.Instance.Culture, other, "11"), Loc.Instance.Plural("NewPhotos", 11));
    }

    [Fact]
    public void Switching_language_changes_text_and_notifies()
    {
        Loc.Instance.SetLanguage("en");
        var english = Loc.Instance["NavImport"];
        var changed = new List<string?>();
        Loc.Instance.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        Loc.Instance.SetLanguage("lv");

        Assert.NotEqual(english, Loc.Instance["NavImport"]);
        Assert.Contains("Item[]", changed);
        Assert.True(Loc.Instance.IsLatvian);
    }

    [Fact]
    public void Unknown_key_shows_the_key()
    {
        Assert.Equal("NoSuchKey", Loc.Instance["NoSuchKey"]);
    }
}

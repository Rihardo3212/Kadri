using Kadri.Core.Updates;

namespace Kadri.Core.Tests;

public class UpdateCheckerTests
{
    private const string Releases = """
        [
          { "tag_name": "v0.3.0", "html_url": "https://example/v0.3.0", "draft": true, "prerelease": false },
          { "tag_name": "v0.2.1", "html_url": "https://example/v0.2.1", "draft": false, "prerelease": true },
          { "tag_name": "v0.2.0", "html_url": "https://example/v0.2.0", "draft": false, "prerelease": false },
          { "tag_name": "nightly", "html_url": "https://example/nightly", "draft": false, "prerelease": true }
        ]
        """;

    [Fact]
    public void Finds_the_newest_published_release()
    {
        var update = UpdateChecker.FindNewer(Releases, new Version(0, 1, 0));

        Assert.Equal(new UpdateInfo(new Version(0, 2, 1), "v0.2.1", "https://example/v0.2.1"), update);
    }

    [Fact]
    public void Nothing_when_up_to_date()
    {
        Assert.Null(UpdateChecker.FindNewer(Releases, new Version(0, 2, 1)));
        Assert.Null(UpdateChecker.FindNewer("[]", new Version(0, 1, 0)));
    }

    [Theory]
    [InlineData("v0.1.0", "0.1.0")]
    [InlineData("1.2", "1.2.0")]
    [InlineData("v2.0.0-beta.1", "2.0.0")]
    public void Parses_tags(string tag, string expected)
    {
        Assert.Equal(Version.Parse(expected), UpdateChecker.ParseTag(tag));
    }

    [Fact]
    public void Ignores_tags_that_are_not_versions()
    {
        Assert.Null(UpdateChecker.ParseTag("nightly"));
    }
}

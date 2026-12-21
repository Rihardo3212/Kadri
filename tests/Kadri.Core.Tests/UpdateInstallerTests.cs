using System.Net;
using System.Security.Cryptography;
using System.Text;
using Kadri.Core.Tests.Helpers;
using Kadri.Core.Updates;

namespace Kadri.Core.Tests;

public class UpdateInstallerTests : IDisposable
{
    private const string ExeUrl = "https://github.com/Rihardo3212/Kadri/releases/download/v0.2.0/Kadri.exe";
    private const string SumUrl = "https://github.com/Rihardo3212/Kadri/releases/download/v0.2.0/Kadri.exe.sha256";
    private static readonly UpdateInfo Update = new(new Version(0, 2, 0), "v0.2.0", "https://github.com/Rihardo3212/Kadri/releases/tag/v0.2.0", ExeUrl, SumUrl);

    private readonly TempDir _temp = new();
    private readonly string _exe;

    public UpdateInstallerTests()
    {
        _exe = Path.Combine(_temp.Path, "Kadri.exe");
        File.WriteAllText(_exe, "old version");
    }

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    [Theory]
    [InlineData(ExeUrl, true)]
    [InlineData("http://github.com/Rihardo3212/Kadri/releases/download/v0.2.0/Kadri.exe", false)]
    [InlineData("https://github.com/someone/Kadri/releases/download/v0.2.0/Kadri.exe", false)]
    [InlineData("https://github.com.evil.example/Rihardo3212/Kadri/releases/download/v0.2.0/Kadri.exe", false)]
    [InlineData("https://example.com/Rihardo3212/Kadri/releases/download/v0.2.0/Kadri.exe", false)]
    [InlineData("not a url", false)]
    [InlineData(null, false)]
    public void Only_this_projects_release_downloads_are_trusted(string? url, bool trusted)
    {
        Assert.Equal(trusted, UpdateInstaller.IsTrustedUrl(url));
    }

    [Theory]
    [InlineData("533876e59d2aeab5cddfe460251e3d30ebb480ce249c6aee9fb5ba44c6f07c38  Kadri.exe")]
    [InlineData("533876E59D2AEAB5CDDFE460251E3D30EBB480CE249C6AEE9FB5BA44C6F07C38\r\n")]
    public void Reads_the_checksum_file(string text)
    {
        Assert.Equal("533876e59d2aeab5cddfe460251e3d30ebb480ce249c6aee9fb5ba44c6f07c38", UpdateInstaller.ParseChecksum(text));
    }

    [Theory]
    [InlineData("")]
    [InlineData("<html>Not found</html>")]
    [InlineData("533876e59d2aeab5  Kadri.exe")]
    public void Rejects_a_broken_checksum_file(string text)
    {
        Assert.Throws<UpdateChecksumException>(() => UpdateInstaller.ParseChecksum(text));
    }

    [Fact]
    public async Task Downloads_and_checks_the_new_exe()
    {
        var installer = new UpdateInstaller(Http(Encoding.UTF8.GetBytes("new version"), out _), _exe);
        var progress = new List<double>();

        await installer.DownloadAsync(Update, new SyncProgress<double>(progress.Add));

        Assert.Equal("new version", File.ReadAllText(installer.NewPath));
        Assert.Equal("old version", File.ReadAllText(_exe));
        Assert.Equal(1, progress[^1]);
        Assert.False(File.Exists(installer.NewPath + ".part"));
    }

    [Fact]
    public async Task A_damaged_download_is_thrown_away()
    {
        var http = Http(Encoding.UTF8.GetBytes("new version"), out _, checksumOf: Encoding.UTF8.GetBytes("something else"));
        var installer = new UpdateInstaller(http, _exe);

        await Assert.ThrowsAsync<UpdateChecksumException>(() => installer.DownloadAsync(Update));

        Assert.False(File.Exists(installer.NewPath));
        Assert.False(File.Exists(installer.NewPath + ".part"));
        Assert.Equal("old version", File.ReadAllText(_exe));
    }

    [Fact]
    public async Task Nothing_is_downloaded_from_elsewhere()
    {
        var http = Http([1, 2, 3], out var requests);
        var installer = new UpdateInstaller(http, _exe);
        var elsewhere = Update with { DownloadUrl = "https://example.com/Kadri.exe" };

        await Assert.ThrowsAsync<InvalidOperationException>(() => installer.DownloadAsync(elsewhere));
        await Assert.ThrowsAsync<InvalidOperationException>(() => installer.DownloadAsync(Update with { ChecksumUrl = null }));

        Assert.Empty(requests);
    }

    [Fact]
    public async Task Finish_puts_the_new_exe_in_place_and_clean_up_removes_the_rest()
    {
        var installer = new UpdateInstaller(Http(Encoding.UTF8.GetBytes("new version"), out _), _exe);
        await installer.DownloadAsync(Update);

        installer.Finish();

        Assert.Equal("new version", File.ReadAllText(_exe));
        Assert.Equal("old version", File.ReadAllText(installer.OldPath));
        Assert.True(File.Exists(installer.NewPath)); // the helper itself, still running

        Assert.True(installer.CleanUp());
        Assert.False(File.Exists(installer.OldPath));
        Assert.False(File.Exists(installer.NewPath));
        Assert.Equal("new version", File.ReadAllText(_exe));
    }

    [Fact]
    public void Finish_puts_the_old_exe_back_when_the_copy_fails()
    {
        var installer = new UpdateInstaller(new HttpClient(), _exe);
        File.WriteAllText(installer.NewPath, "new version");

        // The download is locked, so it cannot be copied.
        using (File.Open(installer.NewPath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.ThrowsAny<IOException>(installer.Finish);
        }

        Assert.Equal("old version", File.ReadAllText(_exe));
        Assert.False(File.Exists(installer.OldPath));
    }

    [Fact]
    public void Only_Kadri_exe_new_can_finish_an_update_and_only_next_to_itself()
    {
        var http = new HttpClient();
        var helper = UpdateInstaller.ForHelper(http, Path.Combine(_temp.Path, "Kadri.exe.new"));

        Assert.Equal(_exe, helper!.ExePath);
        Assert.Null(UpdateInstaller.ForHelper(http, _exe));
        Assert.Null(UpdateInstaller.ForHelper(http, Path.Combine(_temp.Path, "other.exe.new")));
        Assert.Null(UpdateInstaller.ForHelper(http, null));
    }

    [Fact]
    public void Finish_without_a_download_leaves_the_exe_alone()
    {
        var installer = new UpdateInstaller(new HttpClient(), _exe);

        Assert.Throws<FileNotFoundException>(installer.Finish);

        Assert.Equal("old version", File.ReadAllText(_exe));
    }

    [Fact]
    public void Only_the_single_file_exe_replaces_itself()
    {
        Assert.True(UpdateInstaller.CanReplace(_exe));
        Assert.False(UpdateInstaller.CanReplace(null));
        Assert.False(UpdateInstaller.CanReplace(Path.Combine(_temp.Path, "dotnet.exe")));

        File.WriteAllText(Path.Combine(_temp.Path, "Kadri.dll"), "");
        Assert.False(UpdateInstaller.CanReplace(_exe));
    }

    [Fact]
    public void The_update_check_finds_the_release_downloads()
    {
        var json = $$"""
            [{ "tag_name": "v0.2.0", "html_url": "https://github.com/Rihardo3212/Kadri/releases/tag/v0.2.0", "draft": false,
               "assets": [
                 { "name": "Kadri.exe.sha256", "browser_download_url": "{{SumUrl}}" },
                 { "name": "Kadri.exe", "browser_download_url": "{{ExeUrl}}" } ] }]
            """;

        var update = UpdateChecker.FindNewer(json, new Version(0, 1, 0))!;

        Assert.Equal(ExeUrl, update.DownloadUrl);
        Assert.Equal(SumUrl, update.ChecksumUrl);
        Assert.True(update.CanInstall);
    }

    [Fact]
    public void The_update_check_ignores_downloads_from_elsewhere()
    {
        const string json = """
            [{ "tag_name": "v0.2.0", "html_url": "https://github.com/Rihardo3212/Kadri/releases/tag/v0.2.0", "draft": false,
               "assets": [ { "name": "Kadri.exe", "browser_download_url": "https://example.com/Kadri.exe" } ] }]
            """;

        var update = UpdateChecker.FindNewer(json, new Version(0, 1, 0))!;

        Assert.Null(update.DownloadUrl);
        Assert.False(update.CanInstall);
    }

    private static HttpClient Http(byte[] exe, out List<Uri> requests, byte[]? checksumOf = null)
    {
        var sum = Convert.ToHexStringLower(SHA256.HashData(checksumOf ?? exe)) + "  Kadri.exe";
        var seen = new List<Uri>();
        requests = seen;
        return new HttpClient(new Handler(request =>
        {
            seen.Add(request.RequestUri!);
            var body = request.RequestUri!.ToString() switch
            {
                ExeUrl => exe,
                SumUrl => Encoding.ASCII.GetBytes(sum),
                _ => null,
            };
            return body is null
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };
        }));
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }

    private sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}

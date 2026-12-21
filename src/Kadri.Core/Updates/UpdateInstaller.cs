using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;

namespace Kadri.Core.Updates;

/// <summary>The downloaded file did not match the published checksum, so it was thrown away.</summary>
public sealed class UpdateChecksumException(string message) : IOException(message);

/// <summary>
/// Downloads a new <c>Kadri.exe</c> from GitHub Releases and checks it against the release's <c>Kadri.exe.sha256</c>.
/// <para>
/// A single-file exe reads parts of .NET from its own file while it runs, so no running exe is ever renamed.
/// Instead the running Kadri starts the download, <c>Kadri.exe.new</c>, with <see cref="FinishArgument"/> and
/// closes; the helper waits for it, puts itself in place as <c>Kadri.exe</c> (see <see cref="Finish"/>), starts it
/// and closes; the new Kadri deletes what is left (<see cref="CleanUp"/>).
/// </para>
/// </summary>
public sealed class UpdateInstaller(HttpClient http, string exePath)
{
    public const string ExeName = "Kadri.exe";

    /// <summary><c>Kadri.exe.new --finish-update &lt;pid&gt;</c>: wait for that process to close, then finish the update.</summary>
    public const string FinishArgument = "--finish-update";
    private const string DownloadPrefix = "/Rihardo3212/Kadri/releases/download/";
    private const int BufferSize = 81920;

    public string ExePath { get; } = Path.GetFullPath(exePath);

    public string NewPath => ExePath + ".new";

    public string OldPath => ExePath + ".old";

    /// <summary>Only files from this project's GitHub releases are downloaded.</summary>
    public static bool IsTrustedUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
        && uri.AbsolutePath.StartsWith(DownloadPrefix, StringComparison.Ordinal);

    /// <summary>
    /// True when <paramref name="exePath"/> is the single-file <c>Kadri.exe</c> (not a build from source, which has
    /// <c>Kadri.dll</c> next to it) and its folder can be written to.
    /// </summary>
    public static bool CanReplace(string? exePath)
    {
        if (string.IsNullOrEmpty(exePath) || !Path.GetFileName(exePath).Equals(ExeName, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var folder = Path.GetDirectoryName(Path.GetFullPath(exePath))!;
        if (File.Exists(Path.Combine(folder, "Kadri.dll")))
        {
            return false;
        }

        try
        {
            var probe = Path.Combine(folder, $".kadri-write-test-{Guid.NewGuid():N}");
            using (File.Create(probe, 1, FileOptions.DeleteOnClose))
            {
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Downloads and checks the update into <see cref="NewPath"/>. Progress is 0–1.</summary>
    /// <exception cref="UpdateChecksumException">The download did not match the checksum.</exception>
    public async Task DownloadAsync(UpdateInfo update, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        if (!update.CanInstall || !IsTrustedUrl(update.DownloadUrl) || !IsTrustedUrl(update.ChecksumUrl))
        {
            throw new InvalidOperationException("This release has no Kadri.exe to install.");
        }

        var expected = ParseChecksum(await GetStringAsync(update.ChecksumUrl!, cancellationToken).ConfigureAwait(false));
        var part = NewPath + ".part";
        try
        {
            using (var request = Request(update.DownloadUrl!))
            using (var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                var total = response.Content.Headers.ContentLength;
                using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                using var target = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, BufferSize, useAsync: true);
                using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var buffer = new byte[BufferSize];
                long done = 0;
                int read;
                while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    sha.AppendData(buffer, 0, read);
                    await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    done += read;
                    if (total > 0)
                    {
                        progress?.Report(Math.Min(1, (double)done / total.Value));
                    }
                }

                var actual = Convert.ToHexStringLower(sha.GetHashAndReset());
                if (actual != expected)
                {
                    throw new UpdateChecksumException($"Checksum mismatch: expected {expected}, got {actual}.");
                }
            }

            File.Move(part, NewPath, overwrite: true);
            progress?.Report(1);
        }
        finally
        {
            TryDelete(part);
        }
    }

    /// <summary>
    /// Run by the helper (<see cref="NewPath"/>) once the old Kadri has closed: keeps the old exe as
    /// <see cref="OldPath"/> and copies the new one to <see cref="ExePath"/>. If the copy fails, the old exe is put
    /// back, so Kadri always still starts.
    /// </summary>
    public void Finish()
    {
        if (!File.Exists(NewPath))
        {
            throw new FileNotFoundException("Download the update first.", NewPath);
        }

        TryDelete(OldPath);
        if (File.Exists(ExePath))
        {
            File.Move(ExePath, OldPath);
        }

        try
        {
            File.Copy(NewPath, ExePath);
        }
        catch
        {
            TryDelete(ExePath);
            if (File.Exists(OldPath))
            {
                File.Move(OldPath, ExePath);
            }

            throw;
        }
    }

    /// <summary>
    /// The installer for a helper running as <paramref name="helperPath"/>: only <c>Kadri.exe.new</c> may finish an
    /// update, and only into <c>Kadri.exe</c> in its own folder.
    /// </summary>
    public static UpdateInstaller? ForHelper(HttpClient http, string? helperPath)
    {
        if (string.IsNullOrEmpty(helperPath) || !Path.GetFileName(helperPath).Equals(ExeName + ".new", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return new UpdateInstaller(http, Path.Combine(Path.GetDirectoryName(Path.GetFullPath(helperPath))!, ExeName));
    }

    /// <summary>Deletes what an earlier update left behind (the old exe, the helper, an unfinished download).</summary>
    /// <returns>True when nothing is left.</returns>
    public bool CleanUp()
    {
        TryDelete(OldPath);
        TryDelete(NewPath);
        TryDelete(NewPath + ".part");
        return !File.Exists(OldPath) && !File.Exists(NewPath);
    }

    /// <summary>"<c>abc123…  Kadri.exe</c>" → "<c>abc123…</c>" (lower case).</summary>
    internal static string ParseChecksum(string text)
    {
        var hash = text.Trim().Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        if (hash.Length != 64 || !hash.All(Uri.IsHexDigit))
        {
            throw new UpdateChecksumException("The checksum file is not valid.");
        }

        return hash.ToLower(CultureInfo.InvariantCulture);
    }

    private async Task<string> GetStringAsync(string url, CancellationToken cancellationToken)
    {
        using var request = Request(url);
        using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
    }

    private static HttpRequestMessage Request(string url)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("Kadri", "update"));
        return request;
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Still in use or locked; tried again at the next start.
        }
    }
}

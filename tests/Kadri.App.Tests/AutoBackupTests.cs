using Kadri.App.Services;
using Kadri.App.ViewModels;
using Kadri.Core.Backup;
using Kadri.Core.Import;
using Kadri.Core.Settings;

namespace Kadri.App.Tests;

/// <summary>The automatic backup, with a folder in the place of Google Drive.</summary>
public sealed class AutoBackupTests : IAsyncDisposable
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "kadri-tests", Guid.NewGuid().ToString("N"));

    private MainViewModel? _main;

    private string Drive => Path.Combine(_temp, "Drive");

    public async ValueTask DisposeAsync()
    {
        if (_main is not null)
        {
            // The library is read again after a backup: wait for that before its folder goes.
            await _main.App.Photos.RefreshAsync();
            _main.Dispose();
        }

        Directory.Delete(_temp, recursive: true);
    }

    [Fact]
    public async Task Does_nothing_unless_turned_on()
    {
        var main = await StartAsync(AutoBackup.Off, last: null);

        await main.BackUpIfDueAsync();

        Assert.False(Directory.Exists(Drive));
        Assert.Null(main.App.Settings.LastAutoBackupUtc);
    }

    [Fact]
    public async Task Backs_up_when_due_and_then_waits()
    {
        var main = await StartAsync(AutoBackup.Daily, DateTime.UtcNow.AddDays(-2));

        await main.BackUpIfDueAsync();

        Assert.Single(Directory.GetFiles(Drive, "*.jpg", SearchOption.AllDirectories));
        Assert.InRange(main.App.Store.Load().LastAutoBackupUtc!.Value, DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow);
    }

    [Fact]
    public async Task Is_not_due_again_on_the_same_day()
    {
        var main = await StartAsync(AutoBackup.Daily, DateTime.UtcNow);

        await main.BackUpIfDueAsync();

        Assert.False(Directory.Exists(Drive));
    }

    [Fact]
    public async Task A_backup_that_failed_is_tried_again_later()
    {
        var main = await StartAsync(AutoBackup.Daily, last: null);
        await File.WriteAllTextAsync(Drive, "A file in the way of the folder.");

        await main.BackUpIfDueAsync();

        Assert.NotNull(main.Upload.DriveMessage);
        Assert.Null(main.App.Settings.LastAutoBackupUtc);
    }

    private async Task<MainViewModel> StartAsync(AutoBackup every, DateTime? last)
    {
        var source = Path.Combine(_temp, "Camera");
        var library = Path.Combine(_temp, "Photos");
        Directory.CreateDirectory(source);
        await File.WriteAllBytesAsync(Path.Combine(source, "IMG_20240712_120000.jpg"), [0xFF, 0xD8, 1, 2, 3, 0xFF, 0xD9]);
        new Importer(library).Import([new ImportSource(source, "Camera")]);

        var store = new SettingsStore(Path.Combine(_temp, "settings.json"));
        store.Save(new AppSettings
        {
            Language = "en",
            LibraryPath = library,
            DriveMirrorEnabled = true,
            DriveFolder = Drive,
            AutoBackup = every,
            LastAutoBackupUtc = last,
        });
        var main = _main = new MainViewModel(new AppServices(store, watchDevices: false));
        await main.App.Photos.RefreshAsync();
        Assert.True(main.Upload.CanBackUp);
        return main;
    }
}

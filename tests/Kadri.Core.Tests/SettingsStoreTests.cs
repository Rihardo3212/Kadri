using Kadri.Core.Backup;
using Kadri.Core.Settings;
using Kadri.Core.Sorting;
using Kadri.Core.Tests.Helpers;

namespace Kadri.Core.Tests;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly TempDir _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Missing_file_gives_defaults()
    {
        var settings = new SettingsStore(_temp.Combine("settings.json")).Load();

        Assert.Equal("", settings.Language);
        Assert.Null(settings.LibraryPath);
        Assert.Equal(FolderStyle.YearMonth, settings.FolderStyle);
        Assert.False(settings.DriveMirrorEnabled);
        Assert.Equal(AutoBackup.Off, settings.AutoBackup);
        Assert.False(settings.RunInBackground);
        Assert.False(settings.StartWithWindows);
        Assert.Equal("Kadri 2019", settings.AlbumName(2019));
    }

    [Fact]
    public void Saves_and_loads()
    {
        var store = new SettingsStore(_temp.Combine("Kadri", "settings.json"));
        store.Save(new AppSettings
        {
            Language = "lv",
            LibraryPath = @"D:\Photos",
            FolderStyle = FolderStyle.YearMonthName,
            FileNaming = FileNaming.DateTime,
            Folders = [@"E:\Old photos"],
            AlbumNameFormat = "Ģimene {year}",
        });

        var loaded = store.Load();

        Assert.Equal("lv", loaded.Language);
        Assert.Equal(@"D:\Photos", loaded.LibraryPath);
        Assert.Equal(FolderStyle.YearMonthName, loaded.FolderStyle);
        Assert.Equal(FileNaming.DateTime, loaded.FileNaming);
        Assert.Equal([@"E:\Old photos"], loaded.Folders);
        Assert.Equal("Ģimene 2020", loaded.AlbumName(2020));
        Assert.Contains("\"YearMonthName\"", File.ReadAllText(store.Path), StringComparison.Ordinal);
        Assert.False(File.Exists(store.Path + ".tmp"));
    }

    [Fact]
    public void Damaged_file_gives_defaults_and_is_kept_aside()
    {
        var path = _temp.Combine("settings.json");
        File.WriteAllText(path, "{ not json");

        var settings = new SettingsStore(path).Load();

        Assert.Null(settings.LibraryPath);
        Assert.True(File.Exists(path + ".bad"));
    }
}

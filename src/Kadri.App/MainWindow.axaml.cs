using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Kadri.App.Services;

namespace Kadri.App;

public partial class MainWindow : Window, IDialogs
{
    public MainWindow() => InitializeComponent();

    public async Task<string?> PickFolderAsync(string title, string? startFolder)
    {
        var options = new FolderPickerOpenOptions { Title = title, AllowMultiple = false };
        if (startFolder is not null && Directory.Exists(startFolder))
        {
            options.SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(startFolder);
        }

        var folders = await StorageProvider.OpenFolderPickerAsync(options);
        return folders.FirstOrDefault()?.TryGetLocalPath();
    }
}

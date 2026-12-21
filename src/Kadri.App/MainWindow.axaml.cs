using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Kadri.App.Services;
using Kadri.App.ViewModels;

namespace Kadri.App;

public partial class MainWindow : Window, IDialogs
{
    public MainWindow()
    {
        InitializeComponent();
        UpdateTranslucency();
    }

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

    /// <summary>In front, also when it was minimised.</summary>
    public void ComeForward()
    {
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ActualTransparencyLevelProperty)
        {
            UpdateTranslucency();
        }
        else if (change.Property == DataContextProperty && change.NewValue is MainViewModel viewModel)
        {
            viewModel.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(MainViewModel.Current))
                {
                    PageScroller.Offset = default; // Every page starts at its top.
                }
            };
        }
    }

    private void OnTitleBarPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (e.ClickCount == 2)
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        }
        else
        {
            BeginMoveDrag(e);
        }
    }

    /// <summary>With Mica or acrylic the sidebar lets the desktop colour through; without, everything is solid.</summary>
    private void UpdateTranslucency() =>
        Classes.Set("translucent", ActualTransparencyLevel != WindowTransparencyLevel.None);
}

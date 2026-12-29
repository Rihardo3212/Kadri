using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
using Kadri.App.Localization;

namespace Kadri.App.Services;

/// <summary>
/// "Keep Kadri running when I close the window": the window hides and an icon stays next to the clock. Without that setting
/// closing the window ends Kadri, as always.
/// </summary>
internal sealed class BackgroundMode
{
    private readonly IClassicDesktopStyleApplicationLifetime _desktop;
    private readonly MainWindow _window;
    private readonly AppServices _app;
    private readonly NativeMenuItem _open = new();
    private readonly NativeMenuItem _quit = new();
    private readonly TrayIcon _icon;

    public BackgroundMode(IClassicDesktopStyleApplicationLifetime desktop, MainWindow window, AppServices app)
    {
        (_desktop, _window, _app) = (desktop, window, app);
        _open.Click += (_, _) => ShowWindow();
        _quit.Click += (_, _) => desktop.Shutdown();
        _icon = new TrayIcon
        {
            Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://Kadri/Assets/Kadri.ico"))),
            Menu = new NativeMenu { Items = { _open, _quit } },
        };
        _icon.Clicked += (_, _) => ShowWindow();
        TrayIcon.SetIcons(Application.Current!, [_icon]);
        Update();

        window.Closing += (_, e) =>
        {
            // Not when Windows shuts down, or for Quit and an update.
            if (IsOn && e.CloseReason == WindowCloseReason.WindowClosing)
            {
                e.Cancel = true;
                window.Hide();
            }
        };
        app.SettingsChanged += (_, _) => Update();
        Loc.Instance.LanguageChanged += (_, _) => Update();
    }

    private bool IsOn => _app.Settings.RunInBackground;

    /// <param name="hidden">The icon is all there is, until somebody opens the window.</param>
    public void Start(bool hidden)
    {
        if (hidden)
        {
            _desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        }
        else
        {
            UseWindow();
        }
    }

    public void ShowWindow()
    {
        UseWindow();
        _window.Show();
        _window.ComeForward();
    }

    /// <summary>Avalonia shows the main window by itself at the start, so it only gets one when it should.</summary>
    private void UseWindow()
    {
        _desktop.MainWindow = _window;
        _desktop.ShutdownMode = ShutdownMode.OnMainWindowClose; // Also while the phone window is open.
    }

    private void Update()
    {
        _open.Header = Loc.Instance["TrayOpen"];
        _quit.Header = Loc.Instance["TrayQuit"];
        _icon.ToolTipText = Loc.Instance["AppTitle"];
        _icon.IsVisible = IsOn;
    }
}

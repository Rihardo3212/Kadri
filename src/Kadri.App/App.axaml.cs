using System.Diagnostics;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Kadri.App.Services;
using Kadri.App.ViewModels;
using Kadri.Core.Settings;
using Kadri.Core.Updates;

namespace Kadri.App;

public partial class App : Application
{
    /// <summary>The screenshot tool opens the app with a demo library in place of the user's own settings.</summary>
    internal static Func<AppServices> CreateServices { get; set; } = () => new AppServices(SettingsStore.Default);

    internal static event EventHandler<MainViewModel>? Started;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var services = CreateServices();
            var viewModel = new MainViewModel(services);
            var window = new MainWindow { DataContext = viewModel };
            services.Dialogs = window;
            var background = new BackgroundMode(desktop, window, services);
            var hidden = services.Settings.RunInBackground && desktop.Args?.Contains(Autostart.BackgroundArgument) == true;
            background.Start(hidden);
            viewModel.Connect.PollSlowly(hidden);
            window.PropertyChanged += (_, e) =>
            {
                if (e.Property == Visual.IsVisibleProperty)
                {
                    viewModel.Connect.PollSlowly(!window.IsVisible);
                }
            };
            services.ApplyAutostart();
            SingleInstance.WhenStartedAgain(() => Dispatcher.UIThread.Post(background.ShowWindow));
            viewModel.PhoneArrived += (_, arrival) =>
            {
                if (window.IsVisible || services.Settings.RunInBackground)
                {
                    new PhoneWindow { DataContext = arrival }.ShowBy(window);
                }
            };
            viewModel.ImportStarted += (_, _) => background.ShowWindow();
            desktop.Exit += (_, _) => viewModel.Dispose();
            viewModel.Updater.StartHelperAndExit = helper =>
            {
                var start = new ProcessStartInfo(helper) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(helper)! };
                start.ArgumentList.Add(UpdateInstaller.FinishArgument);
                start.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
                Process.Start(start)?.Dispose();
                desktop.Shutdown();
            };
            viewModel.Updater.StartCleanUp();
            _ = viewModel.InitializeAsync();
            Started?.Invoke(this, viewModel);
        }

        base.OnFrameworkInitializationCompleted();
    }
}

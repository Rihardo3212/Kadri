using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Kadri.App.Services;
using Kadri.App.ViewModels;
using Kadri.Core.Settings;

namespace Kadri.App;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var services = new AppServices(SettingsStore.Default);
            var viewModel = new MainViewModel(services);
            var window = new MainWindow { DataContext = viewModel };
            services.Dialogs = window;
            desktop.MainWindow = window;
            desktop.Exit += (_, _) => viewModel.Dispose();
            _ = viewModel.InitializeAsync();
        }

        base.OnFrameworkInitializationCompleted();
    }
}

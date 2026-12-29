using Avalonia;
using Kadri.App.Services;
using Kadri.Core.Updates;

namespace Kadri.App;

internal static class Program
{
    // Avalonia configuration; don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called.
    [STAThread]
    public static int Main(string[] args)
    {
        // Kadri.exe.new started by the updater: finish the update without opening a window.
        if (args.Length == 2 && args[0] == UpdateInstaller.FinishArgument)
        {
            return UpdateHelper.Run(args[1]);
        }

        if (!SingleInstance.TryStart(showOther: !args.Contains(Autostart.BackgroundArgument)))
        {
            return 0;
        }

        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    // Also used by the visual designer.
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}

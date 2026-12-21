using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Kadri.App;
using Kadri.App.Localization;
using Kadri.App.Services;
using Kadri.App.ViewModels;
using Kadri.Core.Phones;
using Kadri.Core.Settings;
using Kadri.Core.Tests.Helpers;

namespace Kadri.Screenshots;

internal static class Program
{
    private static readonly int[] IconSizes = [16, 20, 24, 32, 40, 48, 64, 128, 256];

    [STAThread]
    private static int Main(string[] args)
    {
        var repo = FindRepoRoot();
        AppBuilder.Configure<App.App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .SetupWithoutStarting();

        WriteIcon(Path.Combine(repo, "src", "Kadri.App", "Assets", "Kadri.ico"));
        WritePng(Path.Combine(repo, "assets", "logo-256.png"), 256);

        // --check <folder>: every screen at the smallest window size, light and dark, with an empty phone and the
        // update banner, to see that all text fits. --compare <folder>: English, normal size, light and dark.
        // Otherwise: the README screenshots.
        // --palettes <folder>: the alternative colour schemes in Palettes.cs, one sub-folder each.
        var mode = args.Length > 1 ? args[0] : "";
        if (mode == "--palettes")
        {
            foreach (var palette in Palettes.All)
            {
                var folder = Path.Combine(Path.GetFullPath(args[1]), palette.Name);
                Directory.CreateDirectory(folder);
                Palettes.Apply(palette);
                foreach (var theme in new[] { Avalonia.Styling.ThemeVariant.Light, Avalonia.Styling.ThemeVariant.Dark })
                {
                    Application.Current!.RequestedThemeVariant = theme;
                    Capture("en", theme == Avalonia.Styling.ThemeVariant.Dark ? "-dark" : "", folder, check: false);
                }
            }

            return 0;
        }

        var output = mode is "--check" or "--compare" ? Path.GetFullPath(args[1]) : Path.Combine(repo, "docs", "screenshots");
        Directory.CreateDirectory(output);
        var check = mode == "--check";
        var runs = mode switch
        {
            "--check" => [("en", "light"), ("lv", "light"), ("en", "dark"), ("lv", "dark")],
            "--compare" => [("en", "light"), ("en", "dark")],
            _ => new[] { ("en", "light"), ("lv", "light"), ("en", "dark") },
        };
        foreach (var (language, theme) in runs)
        {
            Application.Current!.RequestedThemeVariant = theme == "dark" ? Avalonia.Styling.ThemeVariant.Dark : Avalonia.Styling.ThemeVariant.Light;
            Capture(language, theme == "dark" ? "-dark" : "", output, check);
        }

        return 0;
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Kadri.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Run from inside the repository or pass its path.");
    }

    private static IImage Logo() =>
        Application.Current!.TryGetResource("Logo", null, out var logo) && logo is IImage image
            ? image
            : throw new InvalidOperationException("Logo resource not found.");

    private static byte[] RenderLogo(int size)
    {
        using var bitmap = new RenderTargetBitmap(new PixelSize(size, size), new Vector(96, 96));
        using (var context = bitmap.CreateDrawingContext())
        {
            Logo().Draw(context, new Rect(0, 0, 128, 128), new Rect(0, 0, size, size));
        }

        using var stream = new MemoryStream();
        bitmap.Save(stream);
        return stream.ToArray();
    }

    private static void WritePng(string path, int size) => File.WriteAllBytes(path, RenderLogo(size));

    /// <summary>A Windows .ico with PNG images (supported since Windows Vista).</summary>
    private static void WriteIcon(string path)
    {
        var images = IconSizes.Select(s => (Size: s, Png: RenderLogo(s))).ToList();
        using var stream = File.Create(path);
        using var writer = new BinaryWriter(stream);
        writer.Write((ushort)0);
        writer.Write((ushort)1);
        writer.Write((ushort)images.Count);
        var offset = 6 + (16 * images.Count);
        foreach (var (size, png) in images)
        {
            writer.Write((byte)(size >= 256 ? 0 : size));
            writer.Write((byte)(size >= 256 ? 0 : size));
            writer.Write((byte)0);
            writer.Write((byte)0);
            writer.Write((ushort)1);
            writer.Write((ushort)32);
            writer.Write(png.Length);
            writer.Write(offset);
            offset += png.Length;
        }

        foreach (var (_, png) in images)
        {
            writer.Write(png);
        }
    }

    private static void Capture(string language, string suffix, string output, bool check)
    {
        var temp = Path.Combine(Path.GetTempPath(), "kadri-screenshots-" + Guid.NewGuid().ToString("N")[..8]);
        var library = Path.Combine(temp, "Photos");
        var laptop = Path.Combine(temp, "Old laptop");
        Directory.CreateDirectory(library);
        MakeDemoPhotos(laptop);
        if (check)
        {
            // Shows the line about photos that were in the library folder already.
            File.WriteAllBytes(Path.Combine(library, "IMG_20180505_120000.jpg"), [1, 2, 3]);
            File.WriteAllBytes(Path.Combine(library, "IMG_20180506_120000.jpg"), [4, 5, 6]);
        }

        AppServices.DisplayPath = p => p.Replace(temp, @"D:", StringComparison.OrdinalIgnoreCase);

        try
        {
            var store = new SettingsStore(Path.Combine(temp, "settings.json"));
            store.Save(new AppSettings
            {
                Language = language,
                LibraryPath = library,
                Folders = [laptop],
                DriveMirrorEnabled = true,
                DriveFolder = Path.Combine(temp, "My Drive", "Kadri"),
            });

            using var vm = new MainViewModel(new AppServices(store, watchDevices: false));
            vm.Connect.AddDemoCard(SourceCardViewModel.ForPhone(new DemoPhone(), "demo", () => library), phone: true);
            if (check)
            {
                vm.Connect.AddDemoCard(SourceCardViewModel.ForPhone(new DemoPhone("Apple iPhone", 0), "locked", () => library), phone: true);
                vm.Updater.CanReplaceOverride = true;
                vm.Updater.ShowDemo(new Kadri.Core.Updates.UpdateInfo(new Version(0, 2, 0), "v0.2.0", "https://github.com/Rihardo3212/Kadri/releases/tag/v0.2.0", "https://github.com/x", "https://github.com/y"));
            }

            var window = check ? new MainWindow { DataContext = vm, Width = 900, Height = 600 } : new MainWindow { DataContext = vm, Width = 1120, Height = 860 };
            window.Show();
            Pump(() => vm.Connect.AllCards.All(c => !c.IsCounting));
            Save(window, output, $"connect-{language}{suffix}{(check ? "-small" : "")}.png");

            vm.Show(Page.Import);
            var import = vm.Import.ImportCommand.ExecuteAsync(null);
            Pump(() => import.IsCompleted);
            Save(window, output, $"import-{language}{suffix}{(check ? "-small" : "")}.png");

            vm.Show(Page.Upload);
            vm.Upload.ShowDemoState(PhotosState.SignedIn);
            Save(window, output, $"upload-{language}{suffix}{(check ? "-small" : "")}.png");

            vm.Show(Page.Settings);
            Save(window, output, $"settings-{language}{suffix}{(check ? "-small" : "")}.png");
            if (check)
            {
                // Scrolled, so a page sliding under the update banner would show.
                window.GetVisualDescendants().OfType<ScrollViewer>().First().Offset = new Vector(0, 520);
                Save(window, output, $"settings-{language}{suffix}-small-scrolled.png");
            }

            window.Close();
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }

    private static void Pump(Func<bool> done)
    {
        var clock = Stopwatch.StartNew();
        while (!done())
        {
            if (clock.Elapsed > TimeSpan.FromMinutes(1))
            {
                throw new TimeoutException("The demo took too long.");
            }

            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }

        Dispatcher.UIThread.RunJobs();
    }

    private static void Save(Window window, string folder, string name)
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("Nothing was rendered.");
        frame.Save(Path.Combine(folder, name));
        Console.WriteLine(name);
    }

    /// <summary>A few years of photos, some copied twice and a few without a date.</summary>
    private static void MakeDemoPhotos(string folder)
    {
        var perYear = new Dictionary<int, int> { [2016] = 9, [2017] = 14, [2018] = 22, [2019] = 31, [2020] = 18, [2021] = 26, [2022] = 35, [2023] = 29, [2024] = 40 };
        var seed = 1;
        foreach (var (year, count) in perYear)
        {
            for (var i = 0; i < count; i++)
            {
                var taken = new DateTime(year, 1 + (i % 12), 1 + (i % 27), 10 + (i % 9), i % 60, 0);
                var name = $"IMG_{taken:yyyyMMdd_HHmmss}.jpg";
                var bytes = TestFiles.Jpeg(original: taken.ToString("yyyy:MM:dd HH:mm:ss"), seed: seed++);
                TestFiles.Write(folder, name, bytes);
                if (i % 7 == 0)
                {
                    TestFiles.Write(Path.Combine(folder, "Copies"), name, bytes);
                }
            }
        }

        for (var i = 0; i < 6; i++)
        {
            TestFiles.Write(Path.Combine(folder, "Scans"), $"scan{i + 1:000}.jpg", TestFiles.Jpeg(seed: 1000 + i));
        }
    }

    /// <summary>A phone with recent photos, served from memory.</summary>
    private sealed class DemoPhone : IPhone
    {
        private readonly Dictionary<string, byte[]> _files = [];

        public DemoPhone(string name = "Pixel 8", int count = 48)
        {
            Name = name;
            for (var i = 0; i < count; i++)
            {
                var taken = new DateTime(2025, 1 + (i % 12), 1 + (i % 27), 9 + (i % 10), i, 0);
                _files[$@"\Internal shared storage\DCIM\Camera\PXL_{taken:yyyyMMdd_HHmmss}000.jpg"] =
                    [.. TestFiles.Jpeg(original: taken.ToString("yyyy:MM:dd HH:mm:ss"), seed: 5000 + i), .. new byte[200_000]]; // full-size, not a cloud preview
            }
        }

        public string Id => "demo-" + Name;

        public string Name { get; }

        public IReadOnlyList<PhoneFile> ListMedia(CancellationToken cancellationToken) =>
            [.. _files.Select(f => new PhoneFile(f.Key, f.Value.Length))];

        public void Download(PhoneFile file, Stream destination, CancellationToken cancellationToken) =>
            destination.Write(_files[file.Path]);
    }
}

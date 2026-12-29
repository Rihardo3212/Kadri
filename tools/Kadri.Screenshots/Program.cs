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
using Kadri.Core.Backup;
using Kadri.Core.Import;
using Kadri.Core.Library;
using Kadri.Core.Phones;
using Kadri.Core.Settings;
using Kadri.Core.Tests.Helpers;

namespace Kadri.Screenshots;

internal static class Program
{
    private static readonly DateTime Today = new(2026, 12, 21);
    private static readonly int[] IconSizes = [16, 20, 24, 32, 40, 48, 64, 128, 256];

    [STAThread]
    private static int Main(string[] args)
    {
        if (args is ["--try", ..])
        {
            return Try(copies: args.Length > 1 ? int.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture) : 1);
        }

        var repo = FindRepoRoot();
        AppBuilder.Configure<App.App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .SetupWithoutStarting();

        if (!OperatingSystem.IsWindows())
        {
            // There the previews come from Explorer.
            Thumbnails.LoadPreview = (path, size) =>
            {
                using var file = File.OpenRead(path);
                return path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ? WriteableBitmap.DecodeToWidth(file, size) : null;
            };
        }

        WriteIcon(Path.Combine(repo, "src", "Kadri.App", "Assets", "Kadri.ico"));
        WritePng(Path.Combine(repo, "assets", "logo-256.png"), 256);

        // --check <folder>: every screen at the smallest window size, light and dark, with an empty phone and the
        // update banner, to see that all text fits. --compare <folder>: English, normal size, light and dark.
        // Otherwise: the README screenshots.
        // --try [n]: see Try.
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

    /// <summary>
    /// --try [n]: opens the real app with the demo library (n times as many photos) and plugs in a demo phone after a few
    /// seconds. Nothing of the user's is read or changed; the demo is deleted when the window closes.
    /// </summary>
    private static int Try(int copies)
    {
        var temp = Path.Combine(Path.GetTempPath(), "kadri-try-" + Guid.NewGuid().ToString("N")[..8]);
        var library = Path.Combine(temp, "Photos");
        try
        {
            var pixel = new DemoPhone("Pixel 8", 84);
            MakeDemoLibrary(library, Path.Combine(temp, "Old laptop"), pixel, new DemoPhone("Anna's iPhone", 0), withFound: true, copies);
            var store = new SettingsStore(Path.Combine(temp, "settings.json"));
            store.Save(new AppSettings
            {
                Language = "en",
                LibraryPath = library,
                Folders = [Path.Combine(temp, "Old laptop")],
                DriveMirrorEnabled = true,
                DriveFolder = Path.Combine(temp, "My Drive", "Kadri"),
                CheckForUpdatesOnStart = false,
            });
            App.App.CreateServices = () => new AppServices(store, watchDevices: false) { DemoToday = Today };
            App.App.Started += (_, vm) => DispatcherTimer.RunOnce(
                () => vm.Connect.AddDemoCard(SourceCardViewModel.ForPhone(pixel, "demo", () => library), phone: true),
                TimeSpan.FromSeconds(4));
            return AppBuilder.Configure<App.App>().UsePlatformDetect().StartWithClassicDesktopLifetime([]);
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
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
        var end = $"-{language}{suffix}{(check ? "-small" : "")}.png";
        AppServices.DisplayPath = p => p.Replace(temp, @"D:", StringComparison.OrdinalIgnoreCase);

        try
        {
            var pixel = new DemoPhone("Pixel 8", 84);
            var iphone = new DemoPhone("Anna's iPhone", 0);
            MakeDemoLibrary(library, laptop, pixel, iphone, withFound: check);
            if (check)
            {
                pixel.BreakFirst(10); // To see the list of photos that could not be copied.
            }

            var store = new SettingsStore(Path.Combine(temp, "settings.json"));
            store.Save(new AppSettings
            {
                Language = language,
                LibraryPath = library,
                Folders = [laptop],
                DriveMirrorEnabled = true,
                DriveFolder = Path.Combine(temp, "My Drive", "Kadri"),
                Phones = [new KnownPhone { Id = iphone.Id, Name = iphone.Name }],
            });

            using var vm = new MainViewModel(new AppServices(store, watchDevices: false) { DemoToday = Today });
            vm.App.Photos.DemoFreeBytes = 212L << 30;
            vm.Connect.AddDemoCard(SourceCardViewModel.ForPhone(pixel, "demo", () => library, wasThereAtStart: true), phone: true);
            if (check)
            {
                vm.Connect.AddDemoCard(SourceCardViewModel.ForPhone(iphone, "locked", () => library), phone: true);
                vm.Updater.CanReplaceOverride = true;
                vm.Updater.ShowDemo(new Kadri.Core.Updates.UpdateInfo(new Version(9, 2, 0), "v9.2.0", "https://github.com/Rihardo3212/Kadri/releases/tag/v9.2.0", "https://github.com/x", "https://github.com/y"));
            }

            var window = check ? new MainWindow { DataContext = vm, Width = 900, Height = 600 } : new MainWindow { DataContext = vm, Width = 1120, Height = 780 };
            window.Show();
            Pump(() => vm.Connect.AllCards.All(c => !c.IsCounting));
            vm.Upload.ShowDemoState(PhotosState.SignedIn);
            var refresh = vm.App.Photos.RefreshAsync();
            Pump(() => refresh.IsCompleted);
            Save(window, output, "home" + end, check);

            vm.Show(Page.Library);
            Save(window, output, "library" + end, check);
            if (check)
            {
                vm.Library.GoToYearCommand.Execute(vm.Library.Years.First(y => y.Mark.Year == 2020));
                Save(window, output, "library-2020" + end);
                vm.Library.ShowOnlyCommand.Execute(LibraryFilter.Found);
                Save(window, output, "library-found" + end);

                vm.Library.FindSimilarCommand.Execute(null);
                Save(window, output, "similar-looking" + end);
                Pump(() => !vm.Similar.IsRunning);
                Save(window, output, "similar" + end, check);
                vm.App.Settings.RunInBackground = true; // Shows the choice below it in Settings.
            }

            vm.Show(Page.Dates);
            vm.Dates.ToggleCommand.Execute(vm.Dates.Photos[1]);
            vm.Dates.ToggleCommand.Execute(vm.Dates.Photos[2]);
            vm.Dates.ToggleCommand.Execute(vm.Dates.Photos[0]);
            vm.Dates.ToggleCommand.Execute(vm.Dates.Photos[0]);
            Pump(() => vm.Dates.Years.Count > 0);
            vm.Dates.ChooseYearCommand.Execute(vm.Dates.Years.First(y => y.Value == 2005));
            vm.Dates.ChooseMonthCommand.Execute(vm.Dates.Months[5]);
            Save(window, output, "dates" + end, check);

            vm.Show(Page.Settings);
            Save(window, output, "settings" + end, check);

            vm.Show(Page.Import);
            Save(window, output, "sources" + end, check);

            var phone = new PhoneWindow { DataContext = vm.CreateArrival(vm.Connect.Phones[0]) };
            phone.Show();
            var previews = ((PhoneArrivalViewModel)phone.DataContext).LoadPreviewsAsync();
            Pump(() => previews.IsCompleted);
            Save(phone, output, "phone" + end);
            phone.Close();

            var latest = vm.App.Photos.Current.Photos.Skip(3).Take(10).Select(p => vm.App.Library!.ToFull(p.File.LibraryPath));
            vm.Import.ShowDemoProgress(
                [
                    (new SourceProgressViewModel("Pixel 8", Kadri.App.ViewModels.SourceKind.Phone, 216), new ImportProgress("Pixel 8", ImportStage.Importing, 156, 216, null)),
                    (new SourceProgressViewModel("Old laptop", Kadri.App.ViewModels.SourceKind.Folder, 84), null),
                ],
                latest, 164, 22, 1_503_238_553);
            Save(window, output, "import" + end, check);
            vm.Import.EndDemoProgress();

            var import = vm.Import.ImportFromAsync([.. vm.Connect.AllCards.Where(c => c.NewCount > 0)]);
            Pump(() => import.IsCompleted);
            Save(window, output, "import-done" + end, check);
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

    /// <param name="scrolled">Save the page a second time, scrolled down.</param>
    private static void Save(Window window, string folder, string name, bool scrolled = false)
    {
        Render(window);
        Pump(() => Thumbnails.Pending == 0);
        Thread.Sleep(50);
        Render(window);
        var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("Nothing was rendered.");
        frame.Save(Path.Combine(folder, name));
        Console.WriteLine(name);
        if (scrolled && window.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault(s => s.IsEffectivelyVisible && s.Extent.Height > s.Viewport.Height + 20) is { } page)
        {
            // Also shows whether a page slides under the update banner.
            page.Offset = new Vector(0, 440);
            Save(window, folder, name.Replace(".png", "-scrolled.png", StringComparison.Ordinal));
            if (page.Extent.Height > page.Viewport.Height + 880)
            {
                // Settings: the part above About.
                page.Offset = new Vector(0, page.Extent.Height - page.Viewport.Height - 380);
                Save(window, folder, name.Replace(".png", "-later.png", StringComparison.Ordinal));
            }

            page.Offset = default;
        }
    }

    private static void Render(Window window)
    {
        for (var i = 0; i < 3; i++)
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    /// <summary>A family's library: ten years of photos, the latest not backed up, a few without a date.</summary>
    private static void MakeDemoLibrary(string library, string laptop, DemoPhone pixel, DemoPhone iphone, bool withFound, int copies = 1)
    {
        var camera = Path.Combine(Path.GetDirectoryName(library)!, "Camera");
        var perYear = new Dictionary<int, int>
        {
            [2016] = 21,
            [2017] = 33,
            [2018] = 51,
            [2019] = 73,
            [2020] = 43,
            [2021] = 60,
            [2022] = 82,
            [2023] = 69,
            [2024] = 95,
            [2025] = 112,
            [2026] = 143,
        };
        var seed = 0;
        void Add(DateTime taken)
        {
            var picture = DemoPictures.Names[seed % DemoPictures.Names.Count];
            TestFiles.Write(camera, $"PXL_{taken:yyyyMMdd_HHmmss}{seed % 1000:000}.jpg", DemoPictures.Jpeg(picture, taken, seed));
            seed++;
        }

        // The latest first, so that December starts with the same pictures as in the design.
        for (var i = 0; i < 42; i++)
        {
            Add(Today.AddHours(-3 - (i * 11)));
        }

        foreach (var (year, perCopy) in perYear)
        {
            var count = perCopy * copies;
            for (var i = 0; i < count; i++)
            {
                Add(new DateTime(year, 1, 5, 9, 0, 0).AddMinutes(i * (year == 2026 ? 460_000 : 500_000) / count));
            }
        }

        foreach (var (year, picture) in new[] { (2024, "snow"), (2021, "cake"), (2018, "mountain") })
        {
            var taken = new DateTime(year, 12, 21, 12, 0, 0);
            TestFiles.Write(camera, $"IMG_{taken:yyyyMMdd_HHmmss}.jpg", DemoPictures.Jpeg(picture, taken, 9000 + year));
        }

        var number = 14;
        foreach (var picture in new[] { "house", "dog", "poppy", "boat", "cake", "pair" })
        {
            var path = TestFiles.Write(Path.Combine(laptop, "Midsummer"), $"holiday {number++:000}.jpg", DemoPictures.Jpeg(picture, null, number));
            File.SetLastWriteTime(path, new DateTime(2005, 6, 24, 20, 15, 0));
        }

        if (withFound)
        {
            // Files that were in the library folder already.
            TestFiles.Write(library, "IMG_20180505_120000.jpg", DemoPictures.Jpeg("beach", null, 9100));
            TestFiles.Write(library, "IMG_20180506_120000.jpg", DemoPictures.Jpeg("city", null, 9101));

            // A Live Photo.
            var taken = Today.AddMinutes(-150);
            TestFiles.Write(camera, "IMG_0001.jpg", DemoPictures.Jpeg("dog", taken, 9102));
            TestFiles.Write(camera, "IMG_0001.mov", TestFiles.QuickTime(TestFiles.SecondsSince1904(taken.ToUniversalTime()), "qt  "));
        }

        new Importer(library).Import([new Kadri.Core.Import.ImportSource(camera, "Pixel 8"), new Kadri.Core.Import.ImportSource(laptop, "Old laptop")]);
        var paths = new LibraryPaths(library);
        var photos = LibrarySnapshot.Load(paths, includeFound: false).Photos;
        using var index = LibraryIndex.Open(paths);
        index.InTransaction(() =>
        {
            foreach (var photo in photos.Skip(36))
            {
                index.AddUpload(photo.File.Fingerprint, UploadTargets.GooglePhotos, "id", "album", new DateTime(2026, 12, 9, 9, 0, 0, DateTimeKind.Utc));
            }

            foreach (var photo in photos.Skip(44))
            {
                index.AddUpload(photo.File.Fingerprint, UploadTargets.GoogleDrive, "id", null, new DateTime(2026, 12, 2, 9, 0, 0, DateTimeKind.Utc));
            }

            index.AddPhoneImport(pixel.Id, "before", 1, new DateTime(2026, 12, 9, 9, 0, 0, DateTimeKind.Utc));
            index.AddPhoneImport(iphone.Id, "before", 1, new DateTime(2026, 11, 3, 9, 0, 0, DateTimeKind.Utc));
        });
        Directory.Delete(camera, recursive: true);
    }

    /// <summary>A phone with recent photos, served from memory.</summary>
    private sealed class DemoPhone : IPhone
    {
        private readonly Dictionary<string, byte[]> _files = [];

        public DemoPhone(string name, int count)
        {
            Name = name;
            for (var i = 0; i < count; i++)
            {
                var taken = Today.AddMinutes(-90 - (i * 200));
                _files[$@"\Internal shared storage\DCIM\Camera\PXL_{taken:yyyyMMdd_HHmmss}000.jpg"] =
                    [.. DemoPictures.Jpeg(DemoPictures.Names[(i + 7) % DemoPictures.Names.Count], taken, 5000 + i), .. new byte[200_000]]; // full-size, not a cloud preview
            }
        }

        private readonly HashSet<string> _broken = [];

        /// <summary>Every other of the first files can't be copied.</summary>
        public void BreakFirst(int count) => _broken.UnionWith(_files.Keys.Where((_, i) => i % 2 == 0).Take(count));

        public string Id => "demo-" + Name;

        public string Name { get; }

        public IReadOnlyList<PhoneFile> ListMedia(CancellationToken cancellationToken) =>
            [.. _files.Select(f => new PhoneFile(f.Key, f.Value.Length))];

        public void Download(PhoneFile file, Stream destination, CancellationToken cancellationToken)
        {
            if (_broken.Contains(file.Path))
            {
                throw new IOException($"{Name}: Element not found. (0x80070490)");
            }

            destination.Write(_files[file.Path]);
        }

        public bool TryDownloadThumbnail(PhoneFile file, Stream destination, CancellationToken cancellationToken)
        {
            destination.Write(_files[file.Path]);
            return true;
        }
    }
}

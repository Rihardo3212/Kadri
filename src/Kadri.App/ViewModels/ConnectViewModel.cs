using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kadri.App.Services;
using Kadri.Devices;

namespace Kadri.App.ViewModels;

/// <summary>Screen 1 (PLAN.md section 2): phones, USB drives, folders, and the library location on first run.</summary>
public sealed partial class ConnectViewModel : ViewModelBase, IDisposable
{
    private readonly AppServices _app;
    private readonly DispatcherTimer? _timer;
    private bool _polling;

    public ConnectViewModel(AppServices app)
    {
        _app = app;
        foreach (var folder in app.Settings.Folders)
        {
            AddFolderCard(folder);
        }

        Phones.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasNoPhones));
        Drives.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasNoDrives));
        Folders.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasNoFolders));

        if (app.WatchDevices)
        {
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _timer.Tick += async (_, _) => await PollDevicesAsync();
            _timer.Start();
            _ = PollDevicesAsync();
        }
    }

    public ObservableCollection<SourceCardViewModel> Phones { get; } = [];

    public ObservableCollection<SourceCardViewModel> Drives { get; } = [];

    public ObservableCollection<SourceCardViewModel> Folders { get; } = [];

    public IEnumerable<SourceCardViewModel> AllCards => Phones.Concat(Drives).Concat(Folders);

    public IReadOnlyList<SourceCardViewModel> SelectedCards => [.. AllCards.Where(c => c.IsSelected && c.State != CountState.Missing)];

    public bool HasNoPhones => Phones.Count == 0;

    public bool HasNoDrives => Drives.Count == 0;

    public bool HasNoFolders => Folders.Count == 0;

    public bool NeedsLibrary => _app.Settings.LibraryPath is null;

    public string LibraryPath => _app.Settings.LibraryPath is { } path ? AppServices.DisplayPath(path) : "";

    public string SuggestedLibrary { get; } = AppServices.SuggestedLibrary;

    [ObservableProperty]
    public partial string? Message { get; private set; }

    /// <summary>Set by the main view model to move to the Import screen.</summary>
    public Action? GoToImport { get; set; }

    [RelayCommand]
    private void UseSuggestedLibrary() => SetLibrary(SuggestedLibrary);

    [RelayCommand]
    private async Task ChooseLibraryAsync()
    {
        if (_app.Dialogs is null)
        {
            return;
        }

        var folder = await _app.Dialogs.PickFolderAsync(Loc["LibraryPickerTitle"], _app.Settings.LibraryPath);
        if (folder is not null)
        {
            SetLibrary(folder);
        }
    }

    /// <summary>Also used by Settings.</summary>
    public void SetLibrary(string folder)
    {
        Directory.CreateDirectory(folder);
        _app.Settings.LibraryPath = folder;
        _app.Save();
        OnPropertyChanged(nameof(NeedsLibrary));
        OnPropertyChanged(nameof(LibraryPath));
        RecountAll();
    }

    [RelayCommand]
    private async Task AddFolderAsync()
    {
        if (_app.Dialogs is null)
        {
            return;
        }

        var folder = await _app.Dialogs.PickFolderAsync(Loc["FolderPickerTitle"], null);
        if (folder is null)
        {
            return;
        }

        if (_app.Library is { } library && library.Contains(folder))
        {
            Message = Loc["FolderInsideLibrary"];
            return;
        }

        Message = null;
        if (_app.Settings.Folders.Contains(folder, StringComparer.OrdinalIgnoreCase))
        {
            return;
        }

        _app.Settings.Folders.Add(folder);
        _app.Save();
        AddFolderCard(folder);
    }

    [RelayCommand]
    private void Next() => GoToImport?.Invoke();

    /// <summary>Counts again, for example after an import or when the library changed.</summary>
    public void RecountAll()
    {
        foreach (var card in AllCards)
        {
            _ = card.CountAsync();
        }
    }

    private void AddFolderCard(string folder)
    {
        var card = SourceCardViewModel.ForFolder(folder, () => _app.Settings.LibraryPath, RemoveFolder);
        Folders.Add(card);
        _ = card.CountAsync();
    }

    private void RemoveFolder(SourceCardViewModel card)
    {
        Folders.Remove(card);
        _app.Settings.Folders.RemoveAll(f => string.Equals(f, card.Key, StringComparison.OrdinalIgnoreCase));
        _app.Save();
        card.Dispose();
    }

    private async Task PollDevicesAsync()
    {
        if (_polling)
        {
            return;
        }

        _polling = true;
        try
        {
            var (drives, deviceIds) = await Task.Run(() => (UsbDrives.List(), WpdPhone.ConnectedDeviceIds()));

            // Drives: the library's own drive is fine (the library itself is skipped when scanning).
            Sync(Drives, drives.Select(d => d.RootPath), root =>
            {
                var drive = drives.First(d => d.RootPath == root);
                return SourceCardViewModel.ForDrive(drive.RootPath, drive.Label, () => _app.Settings.LibraryPath);
            });

            var newIds = deviceIds.Where(id => Phones.All(p => p.Key != id)).ToList();
            var opened = await Task.Run(() => newIds.Select(id => (Id: id, Phone: WpdPhone.Open(id))).Where(x => x.Phone is not null).ToList());
            foreach (var gone in Phones.Where(p => !deviceIds.Contains(p.Key)).ToList())
            {
                Phones.Remove(gone);
                gone.Dispose();
            }

            foreach (var (id, phone) in opened)
            {
                var card = SourceCardViewModel.ForPhone(phone!, id, () => _app.Settings.LibraryPath);
                Phones.Add(card);
                _ = card.CountAsync();
            }

            foreach (var card in Phones.Where(c => c.ShouldRecount))
            {
                _ = card.CountAsync(quiet: true);
            }

        }
        finally
        {
            _polling = false;
        }
    }

    private static void Sync(ObservableCollection<SourceCardViewModel> cards, IEnumerable<string> keys, Func<string, SourceCardViewModel> create)
    {
        var wanted = keys.ToList();
        foreach (var gone in cards.Where(c => !wanted.Contains(c.Key, StringComparer.OrdinalIgnoreCase)).ToList())
        {
            cards.Remove(gone);
            gone.Dispose();
        }

        foreach (var key in wanted.Where(k => cards.All(c => !string.Equals(c.Key, k, StringComparison.OrdinalIgnoreCase))))
        {
            var card = create(key);
            cards.Add(card);
            _ = card.CountAsync();
        }
    }

    /// <summary>For screenshots: show a card without real hardware.</summary>
    internal void AddDemoCard(SourceCardViewModel card, bool phone)
    {
        (phone ? Phones : Drives).Add(card);
        _ = card.CountAsync();
    }

    public void Dispose()
    {
        _timer?.Stop();
        foreach (var card in AllCards.ToList())
        {
            card.Dispose();
        }
    }
}

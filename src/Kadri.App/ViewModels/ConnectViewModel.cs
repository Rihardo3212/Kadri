using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kadri.App.Services;
using Kadri.Devices;

namespace Kadri.App.ViewModels;

/// <summary>What can be imported from: phones, USB drives and folders. Also the library location on first run.</summary>
public sealed partial class ConnectViewModel : ViewModelBase, IDisposable
{
    private static readonly TimeSpan QuickPoll = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan SlowPoll = TimeSpan.FromSeconds(10);
    private readonly AppServices _app;
    private readonly DispatcherTimer? _timer;
    private bool _polling;
    private bool _polledOnce;

    public ConnectViewModel(AppServices app)
    {
        _app = app;
        foreach (var folder in app.Settings.Folders)
        {
            AddFolderCard(folder);
        }

        Phones.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasNoPhones));
            OnPropertyChanged(nameof(PhoneTipsTitle));
            PhonesChanged?.Invoke(this, EventArgs.Empty);
        };
        Drives.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasNoDrives));
        Folders.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasNoFolders));

        if (app.WatchDevices)
        {
            _timer = new DispatcherTimer { Interval = QuickPoll };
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

    /// <summary>"Anna's iPhone is connected, but Kadri can't see its photos", or null when all phones are fine.</summary>
    public string? PhoneTipsTitle => Phones.FirstOrDefault(p => p.NeedsTips) is { } phone ? Loc.Format("PhoneTipsTitle", phone.Title) : null;

    public bool HasNoDrives => Drives.Count == 0;

    public bool HasNoFolders => Folders.Count == 0;

    public bool NeedsLibrary => _app.Settings.LibraryPath is null;

    public string LibraryPath => _app.Settings.LibraryPath is { } path ? AppServices.DisplayPath(path) : "";

    public string SuggestedLibrary { get; } = AppServices.SuggestedLibrary;

    [ObservableProperty]
    public partial string? Message { get; private set; }

    /// <summary>A phone came, went or was counted.</summary>
    public event EventHandler? PhonesChanged;

    /// <summary>A phone was counted and has new photos. Raised again after each count until <see cref="SourceCardViewModel.IsAnnounced"/> is set.</summary>
    public event EventHandler<SourceCardViewModel>? PhoneHasNewPhotos;

    /// <summary>Without a window nobody waits for a phone to appear, so save some work.</summary>
    public void PollSlowly(bool slowly)
    {
        if (_timer is not null)
        {
            _timer.Interval = slowly ? SlowPoll : QuickPoll;
        }
    }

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
                AddPhone(SourceCardViewModel.ForPhone(phone!, id, () => _app.Settings.LibraryPath, wasThereAtStart: !_polledOnce));
            }

            _polledOnce = true;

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

    private void AddPhone(SourceCardViewModel card)
    {
        card.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(SourceCardViewModel.Status) || !Phones.Contains(card))
            {
                return;
            }

            OnPropertyChanged(nameof(PhoneTipsTitle));
            PhonesChanged?.Invoke(this, EventArgs.Empty);
            if (card.State == CountState.Counted && card.NewCount > 0 && !card.IsAnnounced && !NeedsLibrary)
            {
                PhoneHasNewPhotos?.Invoke(this, card);
            }
        };
        Phones.Add(card);
        _ = card.CountAsync();
    }

    /// <summary>For screenshots: show a card without real hardware.</summary>
    internal void AddDemoCard(SourceCardViewModel card, bool phone)
    {
        if (phone)
        {
            AddPhone(card);
            return;
        }

        Drives.Add(card);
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

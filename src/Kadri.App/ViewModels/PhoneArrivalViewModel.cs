using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kadri.App.Services;
using Kadri.Core;

namespace Kadri.App.ViewModels;

/// <summary>The small window that appears when a phone with new photos is plugged in while Kadri is open.</summary>
public sealed partial class PhoneArrivalViewModel : ViewModelBase, IDisposable
{
    private const int ThumbnailCount = 8;
    private readonly AppServices _app;
    private readonly Action<SourceCardViewModel> _import;
    private readonly CancellationTokenSource _cts = new();
    private bool _closed;

    public PhoneArrivalViewModel(AppServices app, SourceCardViewModel card, bool willBackUp, Action<SourceCardViewModel> import)
    {
        _app = app;
        _import = import;
        Card = card;
        WillBackUp = willBackUp;
        AlwaysImport = app.AlwaysImports(card.Phone!);
    }

    public SourceCardViewModel Card { get; }

    public bool WillBackUp { get; }

    /// <summary>The phone's own small previews of its newest photos; stays empty when the phone gives none.</summary>
    public ObservableCollection<IImage> Previews { get; } = [];

    public bool HasPreviews => Previews.Count > 0;

    [ObservableProperty]
    public partial bool AlwaysImport { get; set; }

    public string Title => Loc.Format("PhoneConnected", Card.Title);

    public string NewText => Loc.Plural("NewPhotos", Card.NewCount);

    public string SinceText =>
        _app.Photos.Current.LastPhoneImportsUtc.TryGetValue(Card.Phone!.Id, out var last)
            ? Loc.Format("SinceLastImport", _app.Day(last))
            : Loc["FirstImport"];

    public string ImportText => Loc[WillBackUp ? "ImportAndBackUp" : "ImportButton"];

    /// <summary>Raised once, when the window should go.</summary>
    public event EventHandler? Closed;

    public async Task LoadPreviewsAsync()
    {
        var phone = Card.Phone!;
        var token = _cts.Token;
        // Names on phones count up or hold the date, so the last ones are the newest.
        var newest = Card.NewFiles
            .Where(f => MediaTypes.IsPhoto(f.Path))
            .OrderByDescending(f => f.Path, StringComparer.OrdinalIgnoreCase)
            .Take(ThumbnailCount)
            .ToList();
        foreach (var file in newest)
        {
            try
            {
                var bitmap = await Task.Run(() =>
                {
                    using var stream = new MemoryStream();
                    if (!phone.TryDownloadThumbnail(file, stream, token))
                    {
                        return null;
                    }

                    stream.Position = 0;
                    return new Bitmap(stream);
                }, token);
                if (bitmap is not null && !token.IsCancellationRequested)
                {
                    Previews.Add(bitmap);
                    OnPropertyChanged(nameof(HasPreviews));
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException or ObjectDisposedException)
            {
                // No preview, or one that can't be read.
            }
        }
    }

    [RelayCommand]
    private void Import()
    {
        _app.SetAlwaysImport(Card.Phone!, AlwaysImport);
        Close();
        _import(Card);
    }

    [RelayCommand]
    private void NotNow()
    {
        _app.SetAlwaysImport(Card.Phone!, AlwaysImport);
        Close();
    }

    public void Close()
    {
        if (!_closed)
        {
            _closed = true;
            _cts.Cancel();
            Closed?.Invoke(this, EventArgs.Empty);
        }
    }

    public void Dispose()
    {
        Close();
        _cts.Dispose();
        StopFollowingLanguage();
    }
}

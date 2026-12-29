using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Kadri.App.Localization;
using Kadri.App.Services;
using Kadri.App.ViewModels;

namespace Kadri.App.Controls;

/// <summary>One <see cref="PhotoBand"/>: photos of different sizes on six columns.</summary>
public sealed class PhotoBandPanel : Panel
{
    public static readonly StyledProperty<PhotoBand?> BandProperty = AvaloniaProperty.Register<PhotoBandPanel, PhotoBand?>(nameof(Band));
    private const int Columns = 6;
    private const double Gap = 6;

    static PhotoBandPanel()
    {
        AffectsMeasure<PhotoBandPanel>(BandProperty);
    }

    public PhotoBand? Band
    {
        get => GetValue(BandProperty);
        set => SetValue(BandProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == BandProperty)
        {
            Children.Clear();
            foreach (var tile in Band?.Photos ?? [])
            {
                Children.Add(Tile(tile));
            }
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 700 : availableSize.Width;
        var cell = Cell(width);
        for (var i = 0; i < Children.Count; i++)
        {
            Children[i].Measure(Place(i, cell).Size);
        }

        var rows = Band?.Cells.Select(c => c.Row + c.Rows).DefaultIfEmpty(0).Max() ?? 0;
        return new Size(width, Math.Max(0, (rows * (cell + Gap)) - Gap));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var cell = Cell(finalSize.Width);
        for (var i = 0; i < Children.Count; i++)
        {
            Children[i].Arrange(Place(i, cell));
        }

        return finalSize;
    }

    private static double Cell(double width) => Math.Max(1, (width - (Gap * (Columns - 1))) / Columns);

    private static Button Tile(PhotoTile tile)
    {
        var loc = Loc.Instance;
        var content = new Panel { Children = { new PhotoView { Path = tile.FullPath } } };
        if (tile.ShowNotBackedUp)
        {
            var mark = new Border { Child = new Avalonia.Controls.Shapes.Path(), IsHitTestVisible = false };
            mark.Classes.Add("notBackedUp");
            content.Children.Add(mark);
        }

        if (tile.LiveVideoPath is not null)
        {
            var live = new Border { Child = new TextBlock { Text = "LIVE" }, IsHitTestVisible = false };
            live.Classes.Add("live");
            content.Children.Add(live);
        }

        var button = new Button { Content = content };
        button.Classes.Add("photo");
        string?[] about = [tile.Name, tile.LiveVideoPath is null ? null : loc["LivePhoto"], tile.ShowNotBackedUp ? loc["NotBackedUpYet"] : null];
        AutomationProperties.SetName(button, string.Join(", ", about.OfType<string>()));
        ToolTip.SetTip(button, string.Join('\n', about.OfType<string>()));
        button.Click += (_, _) => Shell.Open(tile.FullPath);
        var show = new MenuItem { Header = loc["ShowInFolder"] };
        show.Click += (_, _) => Shell.ShowInFolder(tile.FullPath);
        button.ContextMenu = new ContextMenu { Items = { show } };
        if (tile.LiveVideoPath is { } video)
        {
            var play = new MenuItem { Header = loc["PlayVideo"] };
            play.Click += (_, _) => Shell.Open(video);
            button.ContextMenu.Items.Insert(0, play);
        }

        return button;
    }

    private Rect Place(int index, double cell)
    {
        var c = Band!.Cells[index];
        return new Rect(
            c.Column * (cell + Gap),
            c.Row * (cell + Gap),
            (c.Columns * (cell + Gap)) - Gap,
            (c.Rows * (cell + Gap)) - Gap);
    }
}

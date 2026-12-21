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

        var button = new Button { Content = content };
        button.Classes.Add("photo");
        AutomationProperties.SetName(button, tile.ShowNotBackedUp ? $"{tile.Name}, {loc["NotBackedUpYet"]}" : tile.Name);
        ToolTip.SetTip(button, tile.ShowNotBackedUp ? $"{tile.Name}\n{loc["NotBackedUpYet"]}" : tile.Name);
        button.Click += (_, _) => Shell.Open(tile.FullPath);
        var show = new MenuItem { Header = loc["ShowInFolder"] };
        show.Click += (_, _) => Shell.ShowInFolder(tile.FullPath);
        button.ContextMenu = new ContextMenu { Items = { show } };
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

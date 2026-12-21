using Avalonia;
using Avalonia.Controls;
using Kadri.App.ViewModels;

namespace Kadri.App.Views;

public partial class LibraryView : UserControl
{
    private LibraryViewModel? _library;

    public LibraryView() => InitializeComponent();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_library is not null)
        {
            _library.ScrollTo -= OnScrollTo;
        }

        _library = DataContext as LibraryViewModel;
        if (_library is not null)
        {
            _library.ScrollTo += OnScrollTo;
        }
    }

    /// <summary>Puts a row at the top. Rows that were never on screen have an estimated place, so look again after going there.</summary>
    private void OnScrollTo(object? sender, int row)
    {
        if (row == 0)
        {
            Scroller.Offset = default;
            return;
        }

        for (var i = 0; i < 4; i++)
        {
            Photos.ScrollIntoView(row);
            Photos.UpdateLayout();
            if (Photos.ContainerFromIndex(row) is not { } container || container.TranslatePoint(default, Scroller) is not { } at || Math.Abs(at.Y) < 1)
            {
                return;
            }

            Scroller.Offset = new Vector(0, Math.Max(0, Scroller.Offset.Y + at.Y));
            Photos.UpdateLayout();
        }
    }

    private void OnScrolled(object? sender, ScrollChangedEventArgs e)
    {
        var top = Photos.GetRealizedContainers()
            .Where(c => c.TranslatePoint(new Point(0, c.Bounds.Height), Scroller) is { Y: > 1 })
            .Select(Photos.IndexFromContainer)
            .DefaultIfEmpty(-1)
            .Min();
        if (top >= 0 && _library is not null)
        {
            _library.AtRow(top);
            // The ruler can be longer than the window.
            if (_library.Years.FirstOrDefault(y => y.IsCurrent) is { } year)
            {
                Ruler.ContainerFromItem(year)?.BringIntoView();
            }
        }
    }
}

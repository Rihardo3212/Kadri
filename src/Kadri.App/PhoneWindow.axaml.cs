using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Kadri.App.ViewModels;

namespace Kadri.App;

/// <summary>"Pixel 8 is connected": appears in the corner of the screen, without taking the keyboard from what the user is doing.</summary>
public partial class PhoneWindow : Window
{
    private const int Edge = 16;

    public PhoneWindow() => InitializeComponent();

    /// <summary>Shows the window in the bottom right corner of the screen that <paramref name="main"/> is on.</summary>
    public void ShowBy(Window main)
    {
        if (DataContext is not PhoneArrivalViewModel phone)
        {
            return;
        }

        phone.Closed += (_, _) => Close();
        Closed += (_, _) => phone.Dispose();
        var screen = main.Screens.ScreenFromWindow(main) ?? main.Screens.Primary;
        SizeChanged += (_, _) => MoveToCorner(screen);
        Show();
        MoveToCorner(screen);
        _ = phone.LoadPreviewsAsync();
    }

    private void MoveToCorner(Avalonia.Platform.Screen? screen)
    {
        if (screen is not null)
        {
            var size = PixelSize.FromSize(FrameSize ?? ClientSize, screen.Scaling);
            Position = new PixelPoint(screen.WorkingArea.Right - size.Width - Edge, screen.WorkingArea.Bottom - size.Height - Edge);
        }
    }

    private void OnTitleBarPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            BeginMoveDrag(e);
        }
    }
}

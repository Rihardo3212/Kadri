using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Kadri.App.Services;
using Kadri.Core;

namespace Kadri.App.Controls;

/// <summary>A photo or video filling its box with rounded corners, loaded when it comes on screen.</summary>
public sealed class PhotoView : Control
{
    public static readonly StyledProperty<string?> PathProperty = AvaloniaProperty.Register<PhotoView, string?>(nameof(Path));
    public static readonly StyledProperty<IImage?> ImageProperty = AvaloniaProperty.Register<PhotoView, IImage?>(nameof(Image));
    public static readonly StyledProperty<double> CornerProperty = AvaloniaProperty.Register<PhotoView, double>(nameof(Corner), 8);
    public static readonly StyledProperty<IBrush?> PlaceholderProperty = AvaloniaProperty.Register<PhotoView, IBrush?>(nameof(Placeholder));
    public static readonly StyledProperty<IBrush?> PlaceholderIconProperty = AvaloniaProperty.Register<PhotoView, IBrush?>(nameof(PlaceholderIcon));

    public static readonly StyledProperty<double> RatioProperty = AvaloniaProperty.Register<PhotoView, double>(nameof(Ratio));

    private static readonly Geometry PlayIcon = Geometry.Parse("M9,6.5 L18,12 L9,17.5 Z");
    private static readonly Geometry PhotoIcon = Geometry.Parse(
        "M4,6.5 A2,2 0 0 1 6,4.5 H18 A2,2 0 0 1 20,6.5 V17.5 A2,2 0 0 1 18,19.5 H6 A2,2 0 0 1 4,17.5 Z M4,15.5 L8.75,11 L12.25,14.25 L14.75,12 L20,16.5");

    private static readonly IBrush Shade = new SolidColorBrush(Color.Parse("#99000000"));
    private Bitmap? _bitmap;
    private CancellationTokenSource? _loading;
    private (string Path, int Size)? _asked;

    static PhotoView()
    {
        AffectsMeasure<PhotoView>(RatioProperty);
        AffectsRender<PhotoView>(ImageProperty, CornerProperty, PlaceholderProperty, PlaceholderIconProperty);
    }

    /// <summary>The file to show.</summary>
    public string? Path
    {
        get => GetValue(PathProperty);
        set => SetValue(PathProperty, value);
    }

    /// <summary>A picture that is loaded already, in place of <see cref="Path"/>.</summary>
    public IImage? Image
    {
        get => GetValue(ImageProperty);
        set => SetValue(ImageProperty, value);
    }

    public double Corner
    {
        get => GetValue(CornerProperty);
        set => SetValue(CornerProperty, value);
    }

    /// <summary>Width divided by height, to take the height from the width; 0 to fill the space given.</summary>
    public double Ratio
    {
        get => GetValue(RatioProperty);
        set => SetValue(RatioProperty, value);
    }

    public IBrush? Placeholder
    {
        get => GetValue(PlaceholderProperty);
        set => SetValue(PlaceholderProperty, value);
    }

    public IBrush? PlaceholderIcon
    {
        get => GetValue(PlaceholderIconProperty);
        set => SetValue(PlaceholderIconProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var box = new Rect(Bounds.Size);
        using var clip = context.PushClip(new RoundedRect(box, Corner));
        context.FillRectangle(Placeholder ?? Brushes.Transparent, box);
        var isVideo = Path is not null && MediaTypes.IsVideo(Path);
        if ((Image ?? _bitmap) is { } image && image.Size.Width > 0 && image.Size.Height > 0)
        {
            var scale = Math.Max(box.Width / image.Size.Width, box.Height / image.Size.Height);
            var visible = new Size(box.Width / scale, box.Height / scale);
            using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.HighQuality }))
            {
                context.DrawImage(image, new Rect(image.Size).CenterRect(new Rect(visible)), box);
            }

            if (isVideo)
            {
                context.DrawEllipse(Shade, null, box.Center, 16, 16);
                DrawIcon(context, PlayIcon, box.Center, 1, Brushes.White, null);
            }
        }
        else
        {
            var pen = new Pen(PlaceholderIcon ?? Brushes.Gray, 1.6, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
            DrawIcon(context, isVideo ? PlayIcon : PhotoIcon, box.Center, Math.Clamp(Math.Min(box.Width, box.Height) / 90, 0.7, 2), null, pen);
        }
    }

    protected override Size MeasureOverride(Size availableSize) =>
        Ratio > 0 && !double.IsInfinity(availableSize.Width) ? new Size(availableSize.Width, availableSize.Width / Ratio) : default;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PathProperty)
        {
            Forget();
            Ask();
        }
        else if (change.Property == BoundsProperty)
        {
            Ask();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Ask();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Forget();
    }

    private static void DrawIcon(DrawingContext context, Geometry icon, Point centre, double scale, IBrush? fill, IPen? pen)
    {
        using var transform = context.PushTransform(Matrix.CreateTranslation(-12, -12) * Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(centre.X, centre.Y));
        context.DrawGeometry(fill, pen, icon);
    }

    private void Forget()
    {
        _loading?.Cancel();
        _loading?.Dispose();
        _loading = null;
        _asked = null;
        _bitmap = null;
        InvalidateVisual();
    }

    private void Ask()
    {
        if (Path is not { Length: > 0 } path || Bounds.Width < 1 || Bounds.Height < 1 || TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }

        // The box is filled, so the photo's longer side sticks out: ask for half as much again.
        var size = (int)(Math.Max(Bounds.Width, Bounds.Height) * top.RenderScaling * 1.4);
        if (_asked is { } asked && asked.Path == path && asked.Size >= Math.Min(size, 1024))
        {
            return;
        }

        _loading?.Cancel();
        _loading?.Dispose();
        _loading = new CancellationTokenSource();
        _asked = (path, size <= 256 ? 256 : size <= 512 ? 512 : 1024);
        _ = LoadAsync(path, size, _loading.Token);
    }

    private async Task LoadAsync(string path, int size, CancellationToken cancellationToken)
    {
        var bitmap = await Thumbnails.LoadAsync(path, size, cancellationToken);
        Dispatcher.UIThread.Post(() =>
        {
            if (!cancellationToken.IsCancellationRequested && bitmap is not null)
            {
                _bitmap = bitmap;
                InvalidateVisual();
            }
        });
    }
}

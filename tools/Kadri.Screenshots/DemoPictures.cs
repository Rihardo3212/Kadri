using System.Globalization;
using System.Xml.Linq;
using Kadri.Core.Tests.Helpers;
using SkiaSharp;

namespace Kadri.Screenshots;

/// <summary>Drawn holiday pictures (Scenes/*.svg) as JPEG files with a date, so no real person's photos are needed.</summary>
internal static class DemoPictures
{
    private const int Scale = 5;
    private static readonly Dictionary<string, byte[]> Rendered = [];

    public static IReadOnlyList<string> Names { get; } =
        ["snow", "cat", "cake", "city", "rain", "dog", "pair", "mountain", "house", "boat", "poppy", "beach"];

    /// <param name="taken">Written into the picture's EXIF, or null for a picture without a date.</param>
    /// <param name="seed">Makes pictures with the same drawing different files.</param>
    public static byte[] Jpeg(string name, DateTime? taken, int seed)
    {
        if (!Rendered.TryGetValue(name, out var picture))
        {
            Rendered[name] = picture = Draw(name);
        }

        // The test helper's file has the EXIF block but no picture: put that block into the picture.
        var extra = TestFiles.Jpeg(original: taken?.ToString("yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture), seed: seed);
        return [.. picture[..2], .. extra[2..^2], .. picture[2..]];
    }

    private static byte[] Draw(string name)
    {
        using var stream = typeof(DemoPictures).Assembly.GetManifestResourceStream($"Scenes.{name}.svg")
            ?? throw new InvalidOperationException($"No drawing {name}.");
        using var bitmap = new SKBitmap(120 * Scale, 90 * Scale);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.White);
            canvas.Scale(Scale);
            foreach (var element in XDocument.Load(stream).Root!.Elements())
            {
                Draw(canvas, element, []);
            }
        }

        using var data = bitmap.Encode(SKEncodedImageFormat.Jpeg, 88);
        return data.ToArray();
    }

    private static void Draw(SKCanvas canvas, XElement element, Dictionary<string, string> inherited)
    {
        var style = new Dictionary<string, string>(inherited);
        foreach (var attribute in element.Attributes())
        {
            style[attribute.Name.LocalName] = attribute.Value;
        }

        if (element.Name.LocalName == "g")
        {
            foreach (var child in element.Elements())
            {
                Draw(canvas, child, style);
            }

            return;
        }

        float Number(string key) => style.TryGetValue(key, out var value) ? float.Parse(value, CultureInfo.InvariantCulture) : 0;
        using var path = element.Name.LocalName == "path" ? SKPath.ParseSvgPathData(style["d"]) : new SKPath();
        switch (element.Name.LocalName)
        {
            case "circle":
                path.AddCircle(Number("cx"), Number("cy"), Number("r"));
                break;
            case "ellipse":
                path.AddOval(new SKRect(Number("cx") - Number("rx"), Number("cy") - Number("ry"), Number("cx") + Number("rx"), Number("cy") + Number("ry")));
                break;
            case "rect":
                path.AddRoundRect(SKRect.Create(Number("x"), Number("y"), Number("width"), Number("height")), Number("rx"), Number("rx"));
                break;
        }

        using var paint = new SKPaint { IsAntialias = true };
        var fill = style.GetValueOrDefault("fill", style.ContainsKey("stroke") ? "none" : "#000");
        if (fill != "none")
        {
            paint.Color = SKColor.Parse(fill);
            canvas.DrawPath(path, paint);
        }

        if (style.TryGetValue("stroke", out var stroke))
        {
            paint.Style = SKPaintStyle.Stroke;
            paint.Color = SKColor.Parse(stroke);
            paint.StrokeWidth = Number("stroke-width");
            paint.StrokeCap = style.GetValueOrDefault("stroke-linecap") == "round" ? SKStrokeCap.Round : SKStrokeCap.Butt;
            canvas.DrawPath(path, paint);
        }
    }
}

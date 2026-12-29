using System.Globalization;
using System.Numerics;

namespace Kadri.Core.Similar;

/// <summary>
/// What a picture looks like in 128 bits (a "difference hash"): on a grid of 9 by 9, whether each square is darker than the
/// one to its right and the one below. Another size, stronger compression or slightly other colours change few of them.
/// </summary>
/// <param name="Shape">Width divided by height, in thousandths.</param>
/// <param name="IsPlain">All one colour, such as a photo of the inside of a pocket: looks like every other plain picture.</param>
public readonly record struct PictureLook(ulong Across, ulong Down, int Shape, bool IsPlain)
{
    private const int Grid = 9;

    /// <summary>The bits that may differ. Two unrelated pictures differ in about 64 of 128.</summary>
    private const int MostDifferent = 10;

    /// <summary>The lightest and darkest squares of a plain picture are nearly the same, on a scale of 0 to 255.</summary>
    private const int PlainRange = 12;

    /// <param name="pixels">Four bytes per pixel, blue, green, red and one unused, rows from top to bottom.</param>
    public static PictureLook From(ReadOnlySpan<byte> pixels, int width, int height, int rowBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfLessThan(rowBytes, width * 4);

        Span<double> grid = stackalloc double[Grid * Grid];
        for (var row = 0; row < Grid; row++)
        {
            var (top, bottom) = Part(row, height);
            for (var column = 0; column < Grid; column++)
            {
                var (left, right) = Part(column, width);
                long sum = 0;
                for (var y = top; y < bottom; y++)
                {
                    var line = pixels.Slice(y * rowBytes, width * 4);
                    for (var x = left; x < right; x++)
                    {
                        // The usual weights for brightness.
                        sum += (line[x * 4] * 114) + (line[(x * 4) + 1] * 587) + (line[(x * 4) + 2] * 299);
                    }
                }

                grid[(row * Grid) + column] = sum / 1000.0 / ((bottom - top) * (right - left));
            }
        }

        ulong across = 0, down = 0;
        double darkest = 255, lightest = 0;
        for (var row = 0; row < Grid; row++)
        {
            for (var column = 0; column < Grid; column++)
            {
                var here = grid[(row * Grid) + column];
                darkest = Math.Min(darkest, here);
                lightest = Math.Max(lightest, here);
                if (row < Grid - 1 && column < Grid - 1)
                {
                    var bit = 1UL << ((row * (Grid - 1)) + column);
                    across |= here < grid[(row * Grid) + column + 1] ? bit : 0;
                    down |= here < grid[((row + 1) * Grid) + column] ? bit : 0;
                }
            }
        }

        return new PictureLook(across, down, (int)(1000L * width / height), lightest - darkest < PlainRange);
    }

    public bool IsLike(in PictureLook other) =>
        BitOperations.PopCount(Across ^ other.Across) + BitOperations.PopCount(Down ^ other.Down) <= MostDifferent
        && !IsPlain
        && !other.IsPlain
        // The same shape, give or take what rounding to whole pixels does.
        && Math.Abs(Shape - other.Shape) * 100L <= 3L * Math.Max(Shape, other.Shape);

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Across:x16} {Down:x16} {Shape} {(IsPlain ? 1 : 0)}");

    public static bool TryParse(ReadOnlySpan<char> text, out PictureLook look)
    {
        look = default;
        Span<Range> parts = stackalloc Range[5];
        if (text.Split(parts, ' ') != 4
            || !ulong.TryParse(text[parts[0]], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var across)
            || !ulong.TryParse(text[parts[1]], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var down)
            || !int.TryParse(text[parts[2]], NumberStyles.None, CultureInfo.InvariantCulture, out var shape)
            || text[parts[3]] is not ("0" or "1"))
        {
            return false;
        }

        look = new PictureLook(across, down, shape, text[parts[3]] is "1");
        return true;
    }

    /// <summary>The pixels of one square; at least one, also when the picture is smaller than the grid.</summary>
    private static (int From, int To) Part(int index, int length)
    {
        var from = Math.Min(index * length / Grid, length - 1);
        return (from, Math.Max(from + 1, (index + 1) * length / Grid));
    }
}

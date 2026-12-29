using Kadri.Core.Dates;
using Kadri.Core.Library;
using Kadri.Core.Similar;
using Kadri.Core.Tests.Helpers;

namespace Kadri.Core.Tests;

public sealed class SimilarPhotosTests : IDisposable
{
    private readonly TempDir _temp = new();

    public void Dispose() => _temp.Dispose();

    /// <summary>A made-up scene of soft light and dark patches; every seed gives another one.</summary>
    private static PictureLook Scene(int seed, int width = 256, int height = 192, double contrast = 1, int noise = 0, int padding = 0)
    {
        var random = new Random(seed);
        var spots = Enumerable.Range(0, 12).Select(_ => (X: random.NextDouble(), Y: random.NextDouble(), Size: 0.1 + (random.NextDouble() * 0.2), Light: (random.NextDouble() * 200) - 100)).ToArray();
        var grain = new Random(seed + 1000);
        var row = (width * 4) + padding;
        var pixels = new byte[row * height];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var light = 128.0;
                foreach (var s in spots)
                {
                    var (dx, dy) = (((double)x / width) - s.X, ((double)y / height) - s.Y);
                    light += s.Light * contrast * Math.Exp(-((dx * dx) + (dy * dy)) / (s.Size * s.Size));
                }

                var value = (byte)Math.Clamp(light + grain.Next(-noise, noise + 1), 0, 255);
                pixels.AsSpan((y * row) + (x * 4), 3).Fill(value);
            }
        }

        return PictureLook.From(pixels, width, height, row);
    }

    private static LibraryPhoto Photo(string name, long size) =>
        new(new IndexedFile(name, name, size, new DateTime(2024, 7, 12), DateSource.Exif, "Phone", default), false, false);

    [Fact]
    public void Copies_look_alike_and_other_pictures_do_not()
    {
        for (var seed = 0; seed < 20; seed++)
        {
            var original = Scene(seed);
            Assert.True(original.IsLike(Scene(seed, 160, 120)), $"smaller {seed}");
            Assert.True(original.IsLike(Scene(seed, noise: 6)), $"compressed {seed}");
            Assert.True(original.IsLike(Scene(seed, contrast: 0.8)), $"paler {seed}");
            Assert.True(original.IsLike(Scene(seed, padding: 12)), $"padded rows {seed}");
            for (var other = seed + 1; other < 20; other++)
            {
                Assert.False(original.IsLike(Scene(other)), $"{seed} and {other}");
            }
        }
    }

    [Fact]
    public void Another_shape_is_another_picture() => Assert.False(Scene(1).IsLike(Scene(1, 192, 192)));

    [Fact]
    public void Plain_pictures_are_like_nothing()
    {
        var black = PictureLook.From(new byte[64 * 64 * 4], 64, 64, 64 * 4);
        Assert.True(black.IsPlain);
        Assert.False(black.IsLike(black));
        Assert.False(Scene(1).IsPlain);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(3, 200)]
    [InlineData(200, 5)]
    public void Tiny_pictures_are_fine(int width, int height) =>
        Assert.True(PictureLook.From(new byte[width * height * 4], width, height, width * 4).IsPlain);

    [Fact]
    public void Groups_have_the_largest_file_first_and_leave_single_photos_out()
    {
        var groups = SimilarPhotos.Group(
        [
            (Photo("small copy", 100), Scene(1, 160, 120)),
            (Photo("other", 900), Scene(2)),
            (Photo("original", 5000), Scene(1)),
            (Photo("edited", 3000), Scene(1, contrast: 0.8)),
        ]);

        Assert.Equal(["original", "edited", "small copy"], Assert.Single(groups).Select(p => p.File.LibraryPath));
    }

    [Fact]
    public void Can_be_stopped() =>
        Assert.Throws<OperationCanceledException>(() => SimilarPhotos.Group([(Photo("a", 1), Scene(1))], new CancellationToken(true)));

    [Fact]
    public void Looks_are_remembered_and_damaged_lines_are_left_out()
    {
        var library = new LibraryPaths(_temp.Path);
        var cache = new LookCache(library);
        Assert.Empty(cache.Load());

        cache.Add([new("one", Scene(1)), new("two", Scene(2))]);
        File.AppendAllText(Path.Combine(library.KadriFolder, "looks.txt"), "\nthree 00ff"); // Cut off by a crash.
        cache.Add([new("four", Scene(4))]);

        var looks = cache.Load();
        Assert.Equal(["four", "one", "two"], looks.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(Scene(1), looks["one"]);
        Assert.Equal(Scene(4), looks["four"]);
    }
}

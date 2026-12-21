using Kadri.Core.Dates;
using Kadri.Core.Tests.Helpers;
using MetadataExtractor.Util;

namespace Kadri.Core.Tests;

public sealed class DateDetectorTests : IDisposable
{
    private readonly TempDir _temp = new();
    private readonly DateDetector _detector = new(clock: new TestClock(), zone: TestClock.PlusTwo);

    public void Dispose() => _temp.Dispose();

    [Theory]
    [InlineData("IMG_20190712_143005.jpg", "2024:03:01 10:00:00", "2019-07-12 14:30:05", DateSource.FileName)]
    [InlineData("IMG-20190712-WA0001.jpg", "2019:07:12 09:08:07", "2019-07-12 09:08:07", DateSource.Exif)]
    public void The_exif_change_date_only_adds_the_time_to_a_file_name_date(string name, string changed, string expected, DateSource source)
    {
        var path = TestFiles.Write(_temp.Path, name, TestFiles.Jpeg(dateTime: changed));

        var found = _detector.Detect(path);

        Assert.Equal(expected, found.Value?.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(source, found.Source);
    }

    [Theory]
    [InlineData("matroska", FileType.Mkv)]
    [InlineData("webm", FileType.WebM)]
    public void A_film_is_not_read_to_the_end_to_look_for_a_date(string docType, FileType type)
    {
        // An MKV of 1,000 blocks of 10 KB: header, one segment, one cluster.
        byte[] block = [0xA3, 0x67, 0x10, .. new byte[0x2710]];
        byte[] blocks = [.. Enumerable.Repeat(block, 1000).SelectMany(b => b)];
        byte[] cluster = [0x1F, 0x43, 0xB6, 0x75, .. EbmlSize(blocks.Length), .. blocks];
        byte[] header = [0x42, 0x82, (byte)(0x80 | docType.Length), .. System.Text.Encoding.ASCII.GetBytes(docType)];
        byte[] film =
        [
            0x1A, 0x45, 0xDF, 0xA3, (byte)(0x80 | header.Length), .. header,
            0x18, 0x53, 0x80, 0x67, .. EbmlSize(cluster.Length), .. cluster,
        ];
        Assert.Equal(type, FileTypeDetector.DetectFileType(new MemoryStream(film)));
        using var stream = new WatchedStream(film);

        DateDetector.ReadMetadata(stream);

        Assert.InRange(stream.ReadUpTo, 1, 100_000);
    }

    private static byte[] EbmlSize(int size) => [0x08, (byte)(size >> 24), (byte)(size >> 16), (byte)(size >> 8), (byte)size];

    private sealed class WatchedStream(byte[] data) : MemoryStream(data)
    {
        /// <summary>The furthest place that was read.</summary>
        public long ReadUpTo { get; private set; }

        public override int Read(byte[] buffer, int offset, int count) => Note(base.Read(buffer, offset, count));

        public override int Read(Span<byte> buffer) => Note(base.Read(buffer));

        public override int ReadByte()
        {
            var value = base.ReadByte();
            Note(1);
            return value;
        }

        private int Note(int read)
        {
            ReadUpTo = Math.Max(ReadUpTo, Position);
            return read;
        }
    }

    [Fact]
    public void Uses_exif_date_time_original()
    {
        var path = TestFiles.Write(_temp.Path, "DSC01234.JPG", TestFiles.Jpeg(original: "2019:07:12 14:30:05", digitized: "2018:01:01 00:00:00", dateTime: "2017:01:01 00:00:00"));

        Assert.Equal(new DateTaken(new DateTime(2019, 7, 12, 14, 30, 5), DateSource.Exif), _detector.Detect(path));
    }

    [Fact]
    public void Falls_back_to_exif_date_time_digitized()
    {
        var path = TestFiles.Write(_temp.Path, "DSC01234.JPG", TestFiles.Jpeg(digitized: "2018:03:04 05:06:07", dateTime: "2017:01:01 00:00:00"));

        Assert.Equal(new DateTaken(new DateTime(2018, 3, 4, 5, 6, 7), DateSource.Exif), _detector.Detect(path));
    }

    [Fact]
    public void Falls_back_to_exif_date_time()
    {
        var path = TestFiles.Write(_temp.Path, "DSC01234.JPG", TestFiles.Jpeg(dateTime: "2017:08:09 10:11:12"));

        Assert.Equal(new DateTaken(new DateTime(2017, 8, 9, 10, 11, 12), DateSource.Exif), _detector.Detect(path));
    }

    [Fact]
    public void Exif_beats_the_file_name()
    {
        var path = TestFiles.Write(_temp.Path, "IMG_20200101_000000.jpg", TestFiles.Jpeg(original: "2019:07:12 14:30:05"));

        Assert.Equal(DateSource.Exif, _detector.Detect(path).Source);
    }

    [Theory]
    [InlineData("1975:01:01 00:00:00")] // before 1980
    [InlineData("2030:01:01 00:00:00")] // in the future
    [InlineData("0000:00:00 00:00:00")] // camera without a clock
    public void Ignores_bad_exif_dates_and_uses_the_file_name(string exifDate)
    {
        var path = TestFiles.Write(_temp.Path, "IMG_20190712_143005.jpg", TestFiles.Jpeg(original: exifDate));

        Assert.Equal(new DateTaken(new DateTime(2019, 7, 12, 14, 30, 5), DateSource.FileName), _detector.Detect(path));
    }

    [Theory]
    [InlineData("VID_1.mp4", "isom")]
    [InlineData("IMG_0001.MOV", "qt  ")]
    public void Uses_video_creation_time_in_local_time(string name, string brand)
    {
        var seconds = TestFiles.SecondsSince1904(new DateTime(2019, 7, 12, 22, 30, 0, DateTimeKind.Utc));
        var path = TestFiles.Write(_temp.Path, name, TestFiles.QuickTime(seconds, brand));

        // 22:30 UTC is 00:30 the next day at UTC+2.
        Assert.Equal(new DateTaken(new DateTime(2019, 7, 13, 0, 30, 0), DateSource.Video), _detector.Detect(path));
    }

    [Fact]
    public void Video_without_creation_time_uses_the_file_name()
    {
        var path = TestFiles.Write(_temp.Path, "VID_20190712_143005.mp4", TestFiles.QuickTime(0));

        Assert.Equal(new DateTaken(new DateTime(2019, 7, 12, 14, 30, 5), DateSource.FileName), _detector.Detect(path));
    }

    [Fact]
    public void Video_with_a_future_creation_time_has_no_date()
    {
        var seconds = TestFiles.SecondsSince1904(new DateTime(2031, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var path = TestFiles.Write(_temp.Path, "clip.mp4", TestFiles.QuickTime(seconds));

        Assert.Equal(DateTaken.Unknown, _detector.Detect(path));
    }

    [Fact]
    public void Damaged_file_has_no_date_and_does_not_throw()
    {
        var path = TestFiles.Write(_temp.Path, "broken.jpg", TestFiles.Random(500, seed: 1));

        Assert.Equal(DateTaken.Unknown, _detector.Detect(path));
    }

    [Fact]
    public void Modified_date_is_not_used_by_default()
    {
        var path = TestFiles.Write(_temp.Path, "holiday.jpg", TestFiles.Jpeg());
        File.SetLastWriteTimeUtc(path, new DateTime(2015, 6, 1, 8, 0, 0, DateTimeKind.Utc));

        Assert.Equal(DateTaken.Unknown, _detector.Detect(path));
    }

    [Fact]
    public void Modified_date_is_used_when_turned_on()
    {
        var path = TestFiles.Write(_temp.Path, "holiday.jpg", TestFiles.Jpeg());
        File.SetLastWriteTimeUtc(path, new DateTime(2015, 6, 1, 8, 0, 0, DateTimeKind.Utc));
        var detector = new DateDetector(useModifiedDateFallback: true, clock: new TestClock(), zone: TestClock.PlusTwo);

        Assert.Equal(new DateTaken(new DateTime(2015, 6, 1, 10, 0, 0), DateSource.FileModified), detector.Detect(path));
    }
}

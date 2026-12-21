using Kadri.Core.Logging;
using Kadri.Core.Tests.Helpers;

namespace Kadri.Core.Tests;

public sealed class ImportLogTests : IDisposable
{
    private readonly TempDir _temp = new();

    public void Dispose() => _temp.Dispose();

    [Theory]
    [InlineData("plain", "plain")]
    [InlineData("a,b", "\"a,b\"")]
    [InlineData("say \"hi\"", "\"say \"\"hi\"\"\"")]
    [InlineData("two\nlines", "\"two\nlines\"")]
    public void Escapes_csv_fields(string field, string expected)
    {
        Assert.Equal(expected, ImportLog.Escape(field));
    }

    [Fact]
    public void Writes_a_header_and_rows_in_utf8_with_bom()
    {
        var started = new DateTime(2026, 12, 21, 14, 0, 0);
        string path;
        using (var log = ImportLog.Create(_temp.Path, started))
        {
            path = log.Path;
            log.Write(new ImportLogEntry(started, "Jāņa telefons", @"C:\a\IMG_1.jpg", @"D:\Photos\2019\2019-07\IMG_1.jpg", new DateTime(2019, 7, 12, 14, 30, 5), "Exif", "Copied"));
        }

        Assert.Equal("import-2026-12-21_14-00-00.csv", Path.GetFileName(path));
        var bytes = File.ReadAllBytes(path);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        var lines = File.ReadAllLines(path);
        Assert.Equal("time,source,from,to,date,date_source,result,message", lines[0]);
        Assert.Equal(@"2026-12-21 14:00:00,Jāņa telefons,C:\a\IMG_1.jpg,D:\Photos\2019\2019-07\IMG_1.jpg,2019-07-12 14:30:05,Exif,Copied,", lines[1]);
    }

    [Fact]
    public void Two_imports_in_the_same_second_get_separate_logs()
    {
        var started = new DateTime(2026, 12, 21, 14, 0, 0);
        using var first = ImportLog.Create(_temp.Path, started);
        using var second = ImportLog.Create(_temp.Path, started);

        Assert.NotEqual(first.Path, second.Path);
    }
}

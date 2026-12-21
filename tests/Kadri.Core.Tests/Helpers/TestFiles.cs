using System.Buffers.Binary;
using System.Text;

namespace Kadri.Core.Tests.Helpers;

/// <summary>Writes tiny but valid photo and video files.</summary>
public static class TestFiles
{
    /// <summary>
    /// A minimal JPEG whose EXIF holds the given dates ("yyyy:MM:dd HH:mm:ss").
    /// <paramref name="seed"/> changes the bytes so files with the same dates differ.
    /// </summary>
    public static byte[] Jpeg(string? original = null, string? digitized = null, string? dateTime = null, int seed = 0)
    {
        var bytes = new List<byte> { 0xFF, 0xD8 };
        var tiff = Tiff(original, digitized, dateTime);
        if (tiff is not null)
        {
            var length = 2 + 6 + tiff.Length;
            bytes.AddRange([0xFF, 0xE1, (byte)(length >> 8), (byte)length]);
            bytes.AddRange("Exif\0\0"u8.ToArray());
            bytes.AddRange(tiff);
        }

        // A comment segment carries the seed so otherwise equal files differ.
        var comment = Encoding.ASCII.GetBytes($"kadri test {seed}");
        var commentLength = comment.Length + 2;
        bytes.AddRange([0xFF, 0xFE, (byte)(commentLength >> 8), (byte)commentLength]);
        bytes.AddRange(comment);
        bytes.AddRange([0xFF, 0xD9]);
        return [.. bytes];
    }

    /// <summary>
    /// A minimal MP4 (brand "isom") or MOV (brand "qt  ") with only an <c>mvhd</c> box whose creation time
    /// is <paramref name="creationSeconds"/> since 1904-01-01 UTC.
    /// </summary>
    public static byte[] QuickTime(uint creationSeconds, string brand = "isom", int seed = 0)
    {
        using var ms = new MemoryStream();
        // ftyp
        WriteBox(ms, "ftyp", body =>
        {
            body.Write(Encoding.ASCII.GetBytes(brand));
            WriteUInt32(body, 0);
            body.Write(Encoding.ASCII.GetBytes(brand));
        });
        // moov > mvhd (version 0)
        WriteBox(ms, "moov", moov => WriteBox(moov, "mvhd", mvhd =>
        {
            WriteUInt32(mvhd, 0); // version + flags
            WriteUInt32(mvhd, creationSeconds);
            WriteUInt32(mvhd, creationSeconds); // modified
            WriteUInt32(mvhd, 1000); // time scale
            WriteUInt32(mvhd, 1000); // duration
            WriteUInt32(mvhd, 0x00010000); // rate 1.0
            mvhd.Write([0x01, 0x00]); // volume 1.0
            mvhd.Write(new byte[10]); // reserved
            foreach (var v in new uint[] { 0x00010000, 0, 0, 0, 0x00010000, 0, 0, 0, 0x40000000 })
            {
                WriteUInt32(mvhd, v); // matrix
            }

            mvhd.Write(new byte[24]); // pre-defined
            WriteUInt32(mvhd, 2); // next track id
        }));
        // free box carries the seed
        WriteBox(ms, "free", free => WriteUInt32(free, (uint)seed));
        return ms.ToArray();
    }

    /// <summary>Seconds since 1904-01-01 UTC for a UTC time.</summary>
    public static uint SecondsSince1904(DateTime utc) =>
        (uint)(utc - new DateTime(1904, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;

    /// <summary>Bytes that are no known format, different for each seed.</summary>
    public static byte[] Random(int length, int seed)
    {
        var bytes = new byte[length];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    public static string Write(string folder, string name, byte[] content)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name);
        File.WriteAllBytes(path, content);
        return path;
    }

    private static byte[]? Tiff(string? original, string? digitized, string? dateTime)
    {
        var ifd0 = new List<(ushort Tag, string Value)>();
        if (dateTime is not null)
        {
            ifd0.Add((0x0132, dateTime));
        }

        var sub = new List<(ushort Tag, string Value)>();
        if (original is not null)
        {
            sub.Add((0x9003, original));
        }

        if (digitized is not null)
        {
            sub.Add((0x9004, digitized));
        }

        if (ifd0.Count == 0 && sub.Count == 0)
        {
            return null;
        }

        var ifd0Count = ifd0.Count + (sub.Count > 0 ? 1 : 0);
        var ifd0Offset = 8;
        var subOffset = ifd0Offset + 2 + (12 * ifd0Count) + 4;
        var dataOffset = subOffset + (sub.Count > 0 ? 2 + (12 * sub.Count) + 4 : 0);

        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms); // little endian
        w.Write("II"u8);
        w.Write((ushort)42);
        w.Write((uint)ifd0Offset);

        var data = new List<byte>();
        uint NextString(string value)
        {
            var offset = (uint)(dataOffset + data.Count);
            data.AddRange(Encoding.ASCII.GetBytes(value.PadRight(19)[..19]));
            data.Add(0);
            return offset;
        }

        w.Write((ushort)ifd0Count);
        foreach (var (tag, value) in ifd0)
        {
            WriteEntry(w, tag, 2, 20, NextString(value));
        }

        if (sub.Count > 0)
        {
            WriteEntry(w, 0x8769, 4, 1, (uint)subOffset); // Exif SubIFD pointer
        }

        w.Write(0u);

        if (sub.Count > 0)
        {
            w.Write((ushort)sub.Count);
            foreach (var (tag, value) in sub)
            {
                WriteEntry(w, tag, 2, 20, NextString(value));
            }

            w.Write(0u);
        }

        w.Write(data.ToArray());
        w.Flush();
        return ms.ToArray();
    }

    private static void WriteEntry(BinaryWriter w, ushort tag, ushort type, uint count, uint value)
    {
        w.Write(tag);
        w.Write(type);
        w.Write(count);
        w.Write(value);
    }

    private static void WriteBox(Stream output, string type, Action<Stream> writeBody)
    {
        using var body = new MemoryStream();
        writeBody(body);
        WriteUInt32(output, (uint)(8 + body.Length));
        output.Write(Encoding.ASCII.GetBytes(type));
        body.Position = 0;
        body.CopyTo(output);
    }

    private static void WriteUInt32(Stream output, uint value)
    {
        Span<byte> buffer = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(buffer, value);
        output.Write(buffer);
    }
}

namespace Kadri.Google;

internal static class MimeTypes
{
    private static readonly Dictionary<string, string> ByExtension = new(StringComparer.OrdinalIgnoreCase)
    {
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".png"] = "image/png",
        [".heic"] = "image/heic",
        [".heif"] = "image/heif",
        [".gif"] = "image/gif",
        [".webp"] = "image/webp",
        [".tif"] = "image/tiff",
        [".tiff"] = "image/tiff",
        [".bmp"] = "image/bmp",
        [".dng"] = "image/x-adobe-dng",
        [".cr2"] = "image/x-canon-cr2",
        [".cr3"] = "image/x-canon-cr3",
        [".nef"] = "image/x-nikon-nef",
        [".arw"] = "image/x-sony-arw",
        [".orf"] = "image/x-olympus-orf",
        [".rw2"] = "image/x-panasonic-rw2",
        [".raf"] = "image/x-fuji-raf",
        [".mp4"] = "video/mp4",
        [".mov"] = "video/quicktime",
        [".m4v"] = "video/x-m4v",
        [".3gp"] = "video/3gpp",
        [".avi"] = "video/x-msvideo",
        [".mkv"] = "video/x-matroska",
        [".mts"] = "video/mp2t",
        [".m2ts"] = "video/mp2t",
        [".wmv"] = "video/x-ms-wmv",
    };

    public static string For(string path) =>
        ByExtension.TryGetValue(Path.GetExtension(path), out var mime) ? mime : "application/octet-stream";
}

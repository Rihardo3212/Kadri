using System.Text;
using Kadri.Core.Library;

namespace Kadri.Core.Similar;

/// <summary>
/// Remembers what pictures look like in <c>_kadri\looks.txt</c>, so that each is opened only once. A file of its own and
/// not a part of the index: it can be deleted at any time and is then made again.
/// </summary>
public sealed class LookCache(LibraryPaths library)
{
    private readonly string _path = Path.Combine(library.KadriFolder, "looks.txt");

    /// <summary>By the fingerprint of the file.</summary>
    public Dictionary<string, PictureLook> Load()
    {
        var looks = new Dictionary<string, PictureLook>(StringComparer.Ordinal);
        if (!File.Exists(_path))
        {
            return looks;
        }

        foreach (var line in File.ReadLines(_path))
        {
            // Lines that were cut off or damaged are left out, and the picture is looked at again.
            var space = line.IndexOf(' ', StringComparison.Ordinal);
            if (space > 0 && PictureLook.TryParse(line.AsSpan(space + 1), out var look))
            {
                looks[line[..space]] = look;
            }
        }

        return looks;
    }

    public void Add(IEnumerable<KeyValuePair<string, PictureLook>> looks)
    {
        var text = new StringBuilder();
        foreach (var (fingerprint, look) in looks)
        {
            // The line break comes first, so that a line cut off by a crash does not spoil this one.
            text.Append('\n').Append(fingerprint).Append(' ').Append(look);
        }

        Directory.CreateDirectory(library.KadriFolder);
        File.AppendAllText(_path, text.ToString());
    }
}

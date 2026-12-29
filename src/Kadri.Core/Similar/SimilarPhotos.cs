using Kadri.Core.Library;

namespace Kadri.Core.Similar;

/// <summary>Finds photos that look nearly the same: smaller copies from chat apps, edited copies, several shots of one moment.</summary>
public static class SimilarPhotos
{
    /// <summary>
    /// Groups of two or more, each with its largest file first. Every photo in a group looks like that group's newest one;
    /// going from photo to photo instead would chain together pictures that have nothing in common.
    /// </summary>
    /// <param name="photos">Newest first, as <see cref="LibrarySnapshot"/> gives them.</param>
    public static IReadOnlyList<IReadOnlyList<LibraryPhoto>> Group(
        IReadOnlyList<(LibraryPhoto Photo, PictureLook Look)> photos,
        CancellationToken cancellationToken = default)
    {
        var looks = photos.Select(p => p.Look).ToArray();
        var taken = new bool[looks.Length];
        var groups = new List<IReadOnlyList<LibraryPhoto>>();
        for (var i = 0; i < looks.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (taken[i] || looks[i].IsPlain)
            {
                continue;
            }

            List<LibraryPhoto>? group = null;
            for (var j = i + 1; j < looks.Length; j++)
            {
                if (!taken[j] && looks[i].IsLike(looks[j]))
                {
                    taken[j] = true;
                    (group ??= [photos[i].Photo]).Add(photos[j].Photo);
                }
            }

            if (group is not null)
            {
                groups.Add([.. group.OrderByDescending(p => p.File.Size)]);
            }
        }

        return groups;
    }
}

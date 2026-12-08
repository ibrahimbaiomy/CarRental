namespace BlazorKit.Media;

/// <summary>One photo: the full image, its small version for the thumbnail strip and its text alternative.</summary>
public sealed record GalleryPhoto(string Src, string ThumbnailSrc, string Alt);

/// <summary>The gallery's texts, given by the host in its language.</summary>
public sealed class GalleryTexts
{
    public required string Title { get; init; }

    public required string Previous { get; init; }

    public required string Next { get; init; }

    public required string Close { get; init; }

    /// <summary>Format with {0} = current position (1-based) and {1} = number of photos.</summary>
    public required string Counter { get; init; }

    public required string Thumbnails { get; init; }

    public required string StopSlideshow { get; init; }
}

/// <summary>Pure navigation rules of <see cref="PhotoGallery"/>: wrap around, keys and swipes mirrored in RTL.</summary>
public static class GalleryRules
{
    /// <summary>A swipe shorter than this (CSS pixels) is a tap.</summary>
    public const double SwipeThreshold = 40;

    /// <summary>The index <paramref name="delta"/> photos away, wrapping at both ends.</summary>
    public static int Step(int index, int count, int delta) =>
        count <= 0 ? 0 : (((index + delta) % count) + count) % count;

    /// <summary>
    /// +1 (next), −1 (previous) or 0 for a key. The arrow that points in the reading direction goes forward:
    /// ArrowRight in LTR, ArrowLeft in RTL.
    /// </summary>
    public static int KeyDelta(string key, bool rtl) => key switch
    {
        "ArrowRight" => rtl ? -1 : 1,
        "ArrowLeft" => rtl ? 1 : -1,
        _ => 0,
    };

    /// <summary>
    /// +1, −1 or 0 for a horizontal swipe of <paramref name="dx"/> pixels (end − start). Swiping against the
    /// reading direction brings the next photo: to the left in LTR, to the right in RTL.
    /// </summary>
    public static int SwipeDelta(double dx, bool rtl)
    {
        if (Math.Abs(dx) < SwipeThreshold)
        {
            return 0;
        }

        var towardsStart = rtl ? dx > 0 : dx < 0;
        return towardsStart ? 1 : -1;
    }
}

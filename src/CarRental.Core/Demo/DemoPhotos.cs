using System.Globalization;
using System.Text.RegularExpressions;

namespace CarRental.Core.Demo;

/// <summary>One photo in a demo car folder; <see cref="Open"/> returns a new readable stream.</summary>
public sealed record DemoPhoto(string FileName, Func<Stream> Open);

/// <summary>A demo car folder: its name gives make, model and optionally the year (D53).</summary>
public sealed record DemoCarFolder(string Name, IReadOnlyList<DemoPhoto> Photos);

/// <summary>
/// Demo car photos (D53). Implemented in CarRental.Web: one subfolder per car in <c>seed/demo-photos/</c>;
/// when that folder holds no car photos, drawn placeholders for <paramref name="placeholderNames"/>.
/// A folder without photos is returned too, so the seed can name it in the log.
/// </summary>
public interface IDemoPhotoSource
{
    IReadOnlyList<DemoCarFolder> Load(IReadOnlyList<string> placeholderNames);
}

public sealed record DemoCarName(string Make, string Model, int? Year);

public static partial class DemoCarNames
{
    /// <summary>
    /// "toyota-corolla" → Toyota Corolla; "BMW_320i_2024" → BMW 320i, 2024; "ToyotaCorolla" → Toyota Corolla;
    /// "MG5" → MG 5. Words split on '_', '-' and spaces (a single word on case and digit changes); a last
    /// four-digit word from 1990 to 2100 is the year; the first word is the make. Null without a model.
    /// </summary>
    public static DemoCarName? Parse(string folderName)
    {
        var words = Separators().Split(folderName.Trim()).Where(w => w.Length > 0).ToList();
        if (words.Count == 1)
        {
            words = WordParts().Matches(words[0]).Select(m => m.Value).ToList();
        }

        int? year = null;
        if (words.Count > 2 && words[^1].Length == 4
            && int.TryParse(words[^1], NumberStyles.None, CultureInfo.InvariantCulture, out var y) && y is >= 1990 and <= 2100)
        {
            year = y;
            words.RemoveAt(words.Count - 1);
        }

        if (words.Count < 2)
        {
            return null;
        }

        return new DemoCarName(Word(words[0]), string.Join(' ', words.Skip(1).Select(Word)), year);
    }

    /// <summary>Lower-case words get a capital first letter; words with capitals or digits stay as written.</summary>
    private static string Word(string word) =>
        word.All(char.IsLower) ? char.ToUpperInvariant(word[0]) + word[1..] : word;

    [GeneratedRegex(@"[_\-\s]+")]
    private static partial Regex Separators();

    [GeneratedRegex(@"[A-Z]{2,}(?=[A-Z][a-z]|\d|$)|[A-Z]?[a-z]+|\d+[A-Za-z]*|[A-Z]+")]
    private static partial Regex WordParts();
}

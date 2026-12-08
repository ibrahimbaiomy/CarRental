using System.Text;

namespace CarRental.Core.Common;

/// <summary>
/// Arabic-aware search keys (D68): أ إ آ → ا, ة → ه, ى → ي, tatweel and the diacritics (U+064B–U+0652, U+0670)
/// removed, lower case, trimmed. Applied to the stored search column (set with the text) and to the typed query,
/// so "اسامة" finds "أسامه". The migration that added the columns does the same in SQL (<see cref="SqlExpression"/>).
/// </summary>
public static class ArabicSearch
{
    private static readonly (char From, char To)[] Replaced =
    [
        ('أ', 'ا'), // أ
        ('إ', 'ا'), // إ
        ('آ', 'ا'), // آ
        ('ة', 'ه'), // ة
        ('ى', 'ي'), // ى
    ];

    private static readonly char[] Removed =
    [
        'ـ', // tatweel
        'ً', 'ٌ', 'ٍ', 'َ', 'ُ', 'ِ', 'ّ', 'ْ', // harakat, shadda, sukun
        'ٰ', // superscript alef
    ];

    /// <summary>The search key of a text; empty for null or blank.</summary>
    public static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(text.Length);
        foreach (var c in text.Trim().ToLowerInvariant())
        {
            if (Array.IndexOf(Removed, c) >= 0)
            {
                continue;
            }

            var mapped = c;
            foreach (var (from, to) in Replaced)
            {
                if (c == from)
                {
                    mapped = to;
                    break;
                }
            }

            builder.Append(mapped);
        }

        return builder.ToString();
    }

    /// <summary>The same rules as a T-SQL expression over <paramref name="column"/> (binary collation, so the marks are matched exactly).</summary>
    public static string SqlExpression(string column)
    {
        var sql = $"LOWER(TRIM({column})) COLLATE Latin1_General_BIN2";
        foreach (var (from, to) in Replaced)
        {
            sql = $"REPLACE({sql}, NCHAR({(int)from}), NCHAR({(int)to}))";
        }

        foreach (var c in Removed)
        {
            sql = $"REPLACE({sql}, NCHAR({(int)c}), N'')";
        }

        return sql;
    }
}

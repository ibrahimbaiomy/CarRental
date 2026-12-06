using System.Text;
using System.Text.RegularExpressions;

namespace CarRental.Web.Tests.Localization;

/// <summary>
/// Finds user-visible text written directly in a .razor file (D21: every string goes through IStringLocalizer).
/// Comments, <c>@code</c> blocks, scripts, styles and every Razor expression are blanked out (same length, line breaks
/// kept, so line numbers stay right); what is left in text nodes and in visible attributes must have no letters.
/// Arabic letters anywhere outside comments are reported too.
/// </summary>
public static partial class RazorTextScanner
{
    /// <summary>Attributes whose value a user sees or hears (HTML and the app's component parameters).</summary>
    private static readonly HashSet<string> VisibleAttributes = new(StringComparer.Ordinal)
    {
        "title", "placeholder", "alt", "aria-label", "aria-description", "aria-placeholder", "label",
        "Title", "Text", "Label", "Placeholder", "Message", "ConfirmText", "CancelText", "Heading", "ButtonText", "EmptyText",
        "data-tip", "Description", "Hint",
    };

    /// <summary>C# words that can stand between markup inside Razor control blocks.</summary>
    private static readonly HashSet<string> CSharpWords = new(StringComparer.Ordinal)
    {
        "else", "if", "case", "default", "break", "try", "catch", "finally", "return", "continue",
    };

    public sealed record Finding(int Line, string Text);

    public static IReadOnlyList<Finding> Scan(string razor)
    {
        var text = razor.ToCharArray();
        var findings = new List<Finding>();

        BlankMatches(text, RazorComment());
        BlankMatches(text, HtmlComment());

        foreach (Match m in Arabic().Matches(new string(text)))
        {
            findings.Add(new Finding(LineOf(razor, m.Index), m.Value));
        }

        BlankMatches(text, ScriptOrStyle());
        BlankMatches(text, DirectiveLine());
        BlankCodeBlocks(text);
        ScanMarkup(text, razor, findings);
        return findings;
    }

    private static void ScanMarkup(char[] text, string original, List<Finding> findings)
    {
        var i = 0;
        var textStart = 0;
        while (i < text.Length)
        {
            if (text[i] == '<' && i + 1 < text.Length && (char.IsLetter(text[i + 1]) || text[i + 1] == '/' || text[i + 1] == '!'))
            {
                CheckText(text, original, textStart, i, findings);
                i = ScanTag(text, original, i, findings);
                textStart = i;
                continue;
            }

            i++;
        }

        CheckText(text, original, textStart, text.Length, findings);
    }

    /// <summary>Skips one tag from its '&lt;', checking visible attributes; returns the index after its '&gt;'.</summary>
    private static int ScanTag(char[] text, string original, int start, List<Finding> findings)
    {
        var i = start + 1;
        while (i < text.Length && text[i] != '>')
        {
            if (text[i] == '@' && i + 1 < text.Length && text[i + 1] == '(')
            {
                i = SkipBalanced(text, i + 1, '(', ')');
                continue;
            }

            // name="value" or name='value'
            var nameMatch = AttributeStart().Match(new string(text, i, Math.Min(200, text.Length - i)));
            if (nameMatch.Success && nameMatch.Index == 0)
            {
                var name = nameMatch.Groups[1].Value;
                var quote = nameMatch.Groups[2].Value[0];
                var valueStart = i + nameMatch.Length;
                var valueEnd = Array.IndexOf(text, quote, valueStart);
                if (valueEnd < 0)
                {
                    return text.Length;
                }

                if (VisibleAttributes.Contains(name))
                {
                    var value = new string(text, valueStart, valueEnd - valueStart);
                    var visible = Visible(value);
                    if (visible.Length > 0)
                    {
                        findings.Add(new Finding(LineOf(original, valueStart), $"{name}=\"{value.Trim()}\""));
                    }
                }

                i = valueEnd + 1;
                continue;
            }

            i++;
        }

        return Math.Min(i + 1, text.Length);
    }

    private static void CheckText(char[] text, string original, int start, int end, List<Finding> findings)
    {
        if (end <= start)
        {
            return;
        }

        var chunk = new string(text, start, end - start);
        var visible = Visible(chunk);
        if (visible.Length > 0)
        {
            var offset = start + Math.Max(0, chunk.IndexOf(visible.Split(' ')[0], StringComparison.Ordinal));
            findings.Add(new Finding(LineOf(original, offset), visible));
        }
    }

    /// <summary>The letters a user would see once Razor code, entities and C# keywords are gone.</summary>
    private static string Visible(string chunk)
    {
        var s = chunk.Replace("@@", " ", StringComparison.Ordinal);
        s = CSharpLine().Replace(s, " "); // "var y = Y(tick);", "case Mode.Cancel:", "default:" inside control blocks
        s = BlankRazorExpressions(s);
        s = HtmlEntity().Replace(s, " ");
        var words = Word().Matches(s).Select(m => m.Value).Where(w => !CSharpWords.Contains(w));
        return string.Join(' ', words).Trim();
    }

    /// <summary>Removes <c>@(...)</c>, <c>@{...}</c>, <c>@if (...)</c> and friends, and <c>@a.b(c)[d]</c> chains.</summary>
    private static string BlankRazorExpressions(string s)
    {
        var chars = s.ToCharArray();
        var i = 0;
        while (i < chars.Length)
        {
            if (chars[i] != '@')
            {
                i++;
                continue;
            }

            var start = i;
            i++;
            if (i < chars.Length && chars[i] == '(')
            {
                i = SkipBalanced(chars, i, '(', ')');
            }
            else if (i < chars.Length && chars[i] == '{')
            {
                i = SkipBalanced(chars, i, '{', '}');
            }
            else
            {
                // keyword or identifier chain: @if (...), @foreach (...), @L["x"], @item.Name, @Format(x)[0]
                while (i < chars.Length)
                {
                    if (char.IsLetterOrDigit(chars[i]) || chars[i] == '_' || chars[i] == '.' || chars[i] == '!' || chars[i] == '?')
                    {
                        // a trailing '.' or '?' ends a sentence, not the expression ("?." and "?[" go on)
                        var next = i + 1 < chars.Length ? chars[i + 1] : ' ';
                        var goesOn = char.IsLetter(next) || next == '_' || next == '[' || next == '(' || (chars[i] == '?' && next == '.');
                        if ((chars[i] == '.' || chars[i] == '?') && !goesOn)
                        {
                            break;
                        }

                        i++;
                    }
                    else if (chars[i] == '(')
                    {
                        i = SkipBalanced(chars, i, '(', ')');
                    }
                    else if (chars[i] == '[')
                    {
                        i = SkipBalanced(chars, i, '[', ']');
                    }
                    else if (chars[i] == ' ' && IsControlKeyword(chars, start + 1, i))
                    {
                        i++; // "@if (" / "@foreach (" : take the condition too
                    }
                    else
                    {
                        break;
                    }
                }
            }

            for (var k = start; k < i && k < chars.Length; k++)
            {
                if (chars[k] != '\n')
                {
                    chars[k] = ' ';
                }
            }
        }

        // "} else if (x) {" between markup inside a control block
        return ElseIf().Replace(new string(chars), " ");
    }

    private static bool IsControlKeyword(char[] chars, int from, int to)
    {
        var word = new string(chars, from, to - from);
        return word is "if" or "foreach" or "for" or "while" or "switch" or "using" or "lock" or "else if";
    }

    private static int SkipBalanced(char[] chars, int openIndex, char open, char close)
    {
        var depth = 0;
        var i = openIndex;
        while (i < chars.Length)
        {
            var c = chars[i];
            if (c == '"' || c == '\'')
            {
                i = SkipString(chars, i);
                continue;
            }

            if (c == open)
            {
                depth++;
            }
            else if (c == close)
            {
                depth--;
                if (depth == 0)
                {
                    return i + 1;
                }
            }

            i++;
        }

        return chars.Length;
    }

    private static int SkipString(char[] chars, int quoteIndex)
    {
        var quote = chars[quoteIndex];
        var i = quoteIndex + 1;
        while (i < chars.Length && chars[i] != quote && chars[i] != '\n')
        {
            i += chars[i] == '\\' ? 2 : 1;
        }

        return i + 1;
    }

    /// <summary>Blanks <c>@code { ... }</c> and <c>@functions { ... }</c>.</summary>
    private static void BlankCodeBlocks(char[] text)
    {
        foreach (Match m in CodeBlockStart().Matches(new string(text)))
        {
            var brace = m.Index + m.Length - 1;
            var end = SkipBalanced(text, brace, '{', '}');
            Blank(text, m.Index, end);
        }
    }

    private static void BlankMatches(char[] text, Regex regex)
    {
        foreach (Match m in regex.Matches(new string(text)))
        {
            Blank(text, m.Index, m.Index + m.Length);
        }
    }

    private static void Blank(char[] text, int from, int to)
    {
        for (var k = from; k < to && k < text.Length; k++)
        {
            if (text[k] != '\n')
            {
                text[k] = ' ';
            }
        }
    }

    private static int LineOf(string s, int index) => s.AsSpan(0, Math.Min(index, s.Length)).Count('\n') + 1;

    [GeneratedRegex(@"@\*.*?\*@", RegexOptions.Singleline)]
    private static partial Regex RazorComment();

    [GeneratedRegex(@"<!--.*?-->", RegexOptions.Singleline)]
    private static partial Regex HtmlComment();

    [GeneratedRegex(@"<(script|style)\b.*?</\1>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex ScriptOrStyle();

    [GeneratedRegex(@"^\s*@(page|using|inject|attribute|implements|inherits|layout|rendermode|typeparam|namespace|preservewhitespace)\b.*$", RegexOptions.Multiline)]
    private static partial Regex DirectiveLine();

    [GeneratedRegex(@"@(code|functions)\s*\{")]
    private static partial Regex CodeBlockStart();

    [GeneratedRegex(@"^\s*([A-Za-z_:@][\w\-:.@]*)\s*=\s*([""'])")]
    private static partial Regex AttributeStart();

    [GeneratedRegex(@"&#?\w+;")]
    private static partial Regex HtmlEntity();

    [GeneratedRegex(@"\p{L}{2,}")]
    private static partial Regex Word();

    [GeneratedRegex(@"[؀-ۿ]+(\s+[؀-ۿ]+)*")]
    private static partial Regex Arabic();

    [GeneratedRegex(@"^[ \t]*(?:[^<>\n]*;|case\b[^<>\n]*:|default:)[ \t]*$", RegexOptions.Multiline)]
    private static partial Regex CSharpLine();

    [GeneratedRegex(@"\belse\s+if\s*\([^)]*\)")]
    private static partial Regex ElseIf();
}

using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace CarRental.Web.Tests.Localization;

/// <summary>
/// i18n pass (D21): no hardcoded Arabic or English text in .razor files, every resource key in both languages, and
/// every key the code asks for exists. Reads the source tree, so it runs without the web host.
/// </summary>
public partial class LocalizationTests
{
    private static readonly string Repo = FindRepo();
    private static readonly string Web = Path.Combine(Repo, "src", "CarRental.Web");
    private static readonly string Resources = Path.Combine(Web, "Resources");

    [Fact]
    public void Razor_files_have_no_hardcoded_text()
    {
        var files = RazorFiles();
        Assert.True(files.Count > 50, $"only {files.Count} .razor files found under {Web}");

        var findings = files
            .SelectMany(f => RazorTextScanner.Scan(File.ReadAllText(f))
                .Select(x => $"{Path.GetRelativePath(Repo, f)}:{x.Line}: {x.Text}"))
            .ToList();

        Assert.True(findings.Count == 0, "Hardcoded text (use IStringLocalizer, D21):\n" + string.Join('\n', findings));
    }

    [Theory]
    [InlineData("<p>Hello world</p>", "Hello world")]
    [InlineData("<button title=\"Delete\">@L[\"Delete\"]</button>", "title=\"Delete\"")]
    [InlineData("<span>مرحبا</span>", "مرحبا")]
    [InlineData("@code { private string X = \"مرحبا\"; }", "مرحبا")]
    [InlineData("<MyDialog Title=\"Confirm delete\" />", "Title=\"Confirm delete\"")]
    [InlineData("<div class=\"tooltip\" data-tip=\"Edit\"></div>", "data-tip=\"Edit\"")]
    public void Scanner_reports_hardcoded_text(string razor, string expected)
    {
        Assert.Contains(RazorTextScanner.Scan(razor), f => f.Text.Contains(expected, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("<p>@L[\"Hello\"]</p>")]
    [InlineData("<p class=\"text-end small\" title=\"@L[\"Tip\"]\">@item.Name · @(a > b ? x : y)</p>")]
    [InlineData("@if (show)\n{\n    <span>@L[\"X\"]</span>\n}\nelse if (other)\n{\n}\nelse\n{\n    <b>@Format(n)[0]</b>\n}")]
    [InlineData("@foreach (var c in Cars)\n{\n    <option value=\"@c.Id\">@c.Name</option>\n}")]
    [InlineData("@* old English note *@<!-- note --><script>let a = 'text';</script>@code { string s = \"English\"; }")]
    [InlineData("<span>&nbsp;&times; 12 %</span>")]
    [InlineData("<!DOCTYPE html>\n<p>@_details?.CarName @auth.User.Identity?.Name</p>")]
    [InlineData("@switch (Mode)\n{\n    case Mode.Cancel:\n        <p>@L[\"X\"]</p>\n        break;\n    case ReportKind.Bookings when _bookings is { } r:\n    default:\n        break;\n}")]
    [InlineData("@foreach (var tick in Ticks)\n{\n    var y = Y(tick);\n    <line y1=\"@F(y)\" />\n}")]
    public void Scanner_ignores_razor_code_markup_and_comments(string razor)
    {
        Assert.Empty(RazorTextScanner.Scan(razor));
    }

    [Fact]
    public void Every_resource_key_exists_in_Arabic_and_English_with_a_value()
    {
        var pairs = Directory.GetFiles(Resources, "*.resx")
            .GroupBy(f => Regex.Replace(Path.GetFileName(f), @"\.(ar|en)\.resx$", string.Empty, RegexOptions.IgnoreCase))
            .ToList();
        Assert.NotEmpty(pairs);

        foreach (var pair in pairs)
        {
            var ar = Load(Path.Combine(Resources, $"{pair.Key}.ar.resx"));
            var en = Load(Path.Combine(Resources, $"{pair.Key}.en.resx"));

            Assert.True(ar.Keys.Except(en.Keys).ToList() is { Count: 0 } a, $"{pair.Key}: only in ar: {string.Join(", ", ar.Keys.Except(en.Keys))}");
            Assert.True(en.Keys.Except(ar.Keys).ToList() is { Count: 0 }, $"{pair.Key}: only in en: {string.Join(", ", en.Keys.Except(ar.Keys))}");

            var empty = ar.Concat(en).Where(kv => string.IsNullOrWhiteSpace(kv.Value)).Select(kv => kv.Key).Distinct().ToList();
            Assert.True(empty.Count == 0, $"{pair.Key}: empty values: {string.Join(", ", empty)}");
        }
    }

    [Fact]
    public void Every_resource_key_used_in_the_code_exists()
    {
        var keys = Load(Path.Combine(Resources, "SharedResource.en.resx")).Keys.ToHashSet(StringComparer.Ordinal);
        var sources = RazorFiles().Concat(Directory.GetFiles(Web, "*.cs", SearchOption.AllDirectories).Where(NotBuildOutput));

        var missing = sources
            .SelectMany(f => LocalizerKey().Matches(RazorComment().Replace(File.ReadAllText(f), string.Empty))
                .Select(m => (File: Path.GetRelativePath(Repo, f), Key: m.Groups[1].Value)))
            .Where(x => !keys.Contains(x.Key))
            .Select(x => $"{x.File}: {x.Key}")
            .Distinct()
            .ToList();

        Assert.True(missing.Count == 0, "Keys missing from the resources:\n" + string.Join('\n', missing));
    }

    private static List<string> RazorFiles() =>
        Directory.GetFiles(Web, "*.razor", SearchOption.AllDirectories).Where(NotBuildOutput).ToList();

    private static bool NotBuildOutput(string path) =>
        !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
        && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal);

    private static Dictionary<string, string> Load(string resx) =>
        XDocument.Load(resx).Root!.Elements("data")
            .ToDictionary(d => (string)d.Attribute("name")!, d => (string?)d.Element("value") ?? string.Empty, StringComparer.Ordinal);

    private static string FindRepo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "CarRental.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Repository root (CarRental.slnx) not found.");
    }

    [GeneratedRegex(@"@\*.*?\*@", RegexOptions.Singleline)]
    private static partial Regex RazorComment();

    /// <summary>A literal key passed to a localizer: <c>L["Key"]</c>, <c>L["Key", arg]</c>, <c>localizer["Key"]</c>.</summary>
    [GeneratedRegex(@"\b(?:L|_?[lL]ocalizer|Localizer|T)\[""([A-Za-z][A-Za-z0-9_.]*)""")]
    private static partial Regex LocalizerKey();
}

using System.Text.RegularExpressions;
using CarRental.Web.Components.Shared;

namespace CarRental.Web.Tests.Ui;

/// <summary>
/// UI guidelines (D62): only logical direction utilities, no Bootstrap left in converted folders, no class names
/// built from pieces (Tailwind cannot find them), and every icon name exists. Reads the source tree.
/// </summary>
public partial class UiConventionTests
{
    private static readonly string Repo = FindRepo();
    private static readonly string Components = Path.Combine(Repo, "src", "CarRental.Web", "Components");
    private static readonly string BlazorKit = Path.Combine(Repo, "src", "BlazorKit");

    /// <summary>Every screen is on Tailwind + daisyUI (D62): the whole Components tree is checked.</summary>
    private static readonly string[] Converted = ["."];

    [Fact]
    public void Only_logical_direction_utilities_are_used()
    {
        var findings = Sources()
            .SelectMany(f => Tokens(f).Where(t => PhysicalUtility().IsMatch(Strip(t.Token)))
                .Select(t => $"{Rel(f)}:{t.Line}: {t.Token}"))
            .ToList();

        Assert.True(findings.Count == 0, "Physical left/right utilities (use ms/me/ps/pe/start/end, UI guidelines §1.4):\n" + string.Join('\n', findings));
    }

    [Fact]
    public void No_bootstrap_classes_anywhere()
    {
        var findings = Converted.SelectMany(folder => Sources(Path.Combine(Components, folder)))
            .SelectMany(f => Tokens(f).Where(t => IsBootstrap(Strip(t.Token)))
                .Select(t => $"{Rel(f)}:{t.Line}: {t.Token}")
                .Concat(File.ReadAllText(f).Contains("data-bs-", StringComparison.Ordinal) ? [$"{Rel(f)}: data-bs-*"] : []))
            .ToList();

        Assert.True(findings.Count == 0, "Bootstrap classes in converted folders (D62):\n" + string.Join('\n', findings));
    }

    /// <summary>
    /// Bootstrap names that Tailwind also defines with another meaning, anywhere (converted or not): h-100 / w-100
    /// are 25rem in Tailwind, not 100%, and cut content off (the car editor hid its Save button that way).
    /// </summary>
    [Fact]
    public void No_bootstrap_names_that_mean_something_else_in_tailwind()
    {
        var findings = Sources()
            .SelectMany(f => Tokens(f).Where(t => Strip(t.Token) is "h-100" or "w-100" or "h-50" or "w-50" or "w-75" or "w-25" or "h-25" or "h-75")
                .Select(t => $"{Rel(f)}:{t.Line}: {t.Token}"))
            .ToList();

        Assert.True(findings.Count == 0, "Use h-full / w-full (Bootstrap sizes are fixed rem sizes in Tailwind):\n" + string.Join('\n', findings));
    }

    [Fact]
    public void Class_attributes_are_not_built_from_pieces()
    {
        var findings = Sources().Where(f => f.EndsWith(".razor", StringComparison.Ordinal))
            .SelectMany(f => ClassAttribute().Matches(File.ReadAllText(f))
                .Where(m => PieceJoin().IsMatch(m.Groups[1].Value))
                .Select(m => $"{Rel(f)}: class=\"{m.Groups[1].Value}\""))
            .ToList();

        Assert.True(findings.Count == 0, "Class names built from pieces; write each class whole (UI guidelines §1.6):\n" + string.Join('\n', findings));
    }

    [Fact]
    public void Every_icon_name_used_exists()
    {
        var used = Sources().SelectMany(f => IconUse().Matches(File.ReadAllText(f)).Select(m => (File: f, Name: m.Groups["name"].Value)))
            .ToList();
        Assert.True(used.Count > 20, $"only {used.Count} icon uses found");

        var missing = used.Where(u => !IconPaths.All.ContainsKey(u.Name)).Select(u => $"{Rel(u.File)}: {u.Name}").Distinct().ToList();
        Assert.True(missing.Count == 0, "Unknown icons (add them to IconPaths):\n" + string.Join('\n', missing));
    }

    [Theory]
    [InlineData("ml-2", true)]
    [InlineData("md:pr-4", true)]
    [InlineData("left-0", true)]
    [InlineData("-right-2", true)]
    [InlineData("text-left", true)]
    [InlineData("rounded-r-box", true)]
    [InlineData("border-l", true)]
    [InlineData("ms-2", false)]
    [InlineData("pe-4", false)]
    [InlineData("start-0", false)]
    [InlineData("text-start", false)]
    [InlineData("rounded-s-box", false)]
    [InlineData("tooltip-end", false)]
    [InlineData("inset-x-0", false)]
    public void Physical_utility_rule(string token, bool physical)
    {
        Assert.Equal(physical, PhysicalUtility().IsMatch(Strip(token)));
    }

    [Theory]
    [InlineData("form-control", true)]
    [InlineData("text-bg-danger", true)]
    [InlineData("col-sm-6", true)]
    [InlineData("d-flex", true)]
    [InlineData("btn-outline-secondary", true)]
    [InlineData("btn-error", false)]
    [InlineData("btn-success", false)]
    [InlineData("sm:col-span-2", false)]
    [InlineData("badge-soft", false)]
    public void Bootstrap_rule(string token, bool bootstrap)
    {
        Assert.Equal(bootstrap, IsBootstrap(Strip(token)));
    }

    private static readonly HashSet<string> BootstrapWords = new(StringComparer.Ordinal)
    {
        "form-control", "form-select", "form-label", "form-check", "form-check-input", "form-check-label", "form-text",
        "form-floating", "input-group", "input-group-text", "row", "text-body-secondary", "text-muted",
        "text-danger", "text-success", "text-break", "fw-semibold", "fw-bold", "fs-5", "fs-6", "small",
        "visually-hidden", "table-responsive", "table-hover", "list-group", "list-group-item",
        "list-unstyled", "card-header", "navbar-nav", "nav-link", "nav-item", "btn-close", "alert-danger",
        "btn-danger", "btn-outline-primary", "btn-outline-secondary", "btn-outline-danger", "w-100",
        "offcanvas", "modal-dialog", "badge-pill",
    };

    private static bool IsBootstrap(string token) =>
        BootstrapWords.Contains(token)
        || token.StartsWith("text-bg-", StringComparison.Ordinal)
        || BootstrapPattern().IsMatch(token);

    /// <summary>Removes Tailwind variant prefixes ("md:", "hover:", "rtl:") and the important mark.</summary>
    private static string Strip(string token) => token[(token.LastIndexOf(':') + 1)..].Trim('!');

    /// <summary>Every whitespace-separated word inside a double-quoted string, with its line.</summary>
    private static IEnumerable<(string Token, int Line)> Tokens(string file)
    {
        var lines = File.ReadAllLines(file);
        for (var i = 0; i < lines.Length; i++)
        {
            foreach (Match quoted in Quoted().Matches(lines[i]))
            {
                if (quoted.Groups[1].Value.Contains("=>", StringComparison.Ordinal))
                {
                    continue; // a lambda parameter ("row => row.Id"), not a class list
                }

                foreach (var token in quoted.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    yield return (token, i + 1);
                }
            }
        }
    }

    /// <summary>The app's components and BlazorKit's (D65), or one folder.</summary>
    private static IEnumerable<string> Sources(string? root = null) =>
        (root is null ? [Components, BlazorKit] : new[] { root })
            .SelectMany(folder => Directory.GetFiles(folder, "*.*", SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(f => f.EndsWith(".razor", StringComparison.Ordinal) || f.EndsWith(".cs", StringComparison.Ordinal))
            .Where(f => !f.EndsWith("IconPaths.cs", StringComparison.Ordinal));

    private static string Rel(string file) => Path.GetRelativePath(Repo, file);

    private static string FindRepo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "CarRental.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Repository root (CarRental.slnx) not found.");
    }

    [GeneratedRegex(@"^-?(?:(?:m|p|scroll-m|scroll-p)[lr]-|left-|right-|text-(?:left|right)$|float-(?:left|right)$|clear-(?:left|right)$|(?:border|rounded)-(?:l|r|tl|tr|bl|br)(?:$|-))")]
    private static partial Regex PhysicalUtility();

    [GeneratedRegex(@"^(?:col(?:-(?:sm|md|lg|xl|xxl))?-\d+|col-auto|g-\d|g[xy]-\d|d-(?:none|flex|block|inline|inline-block|grid|table-cell)|d-(?:sm|md|lg|xl)-\w+|justify-content-\w+|align-items-\w+|align-self-\w+|flex-grow-\d|text-(?:sm|md|lg)-(?:start|end))$")]
    private static partial Regex BootstrapPattern();

    [GeneratedRegex("\"([^\"]*)\"")]
    private static partial Regex Quoted();

    [GeneratedRegex("\\sclass=\"([^\"]*)\"")]
    private static partial Regex ClassAttribute();

    /// <summary>A class word glued to a Razor value: "badge-@Tone", "btn-@(x)".</summary>
    [GeneratedRegex(@"[a-z0-9]-@")]
    private static partial Regex PieceJoin();

    [GeneratedRegex("(?:<Icon\\b[^>]*?\\sName|\\sIcon|ButtonIcon)=\"(?<name>[a-z0-9-]+)\"|@Item\\(\"[^\"]*\", \"(?<name>[a-z0-9-]+)\"")]
    private static partial Regex IconUse();
}

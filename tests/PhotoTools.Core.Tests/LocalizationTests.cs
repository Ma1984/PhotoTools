using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using PhotoTools.Core.Localization;
using PhotoTools.Core.Model;
using PhotoTools.Core.Planning;
using PhotoTools.Core.Settings;
using static PhotoTools.Core.Tests.TestPaths;

namespace PhotoTools.Core.Tests;

public partial class LocalizationTests
{
    public static TheoryData<string> ResourceFiles => new()
    {
        Path.Combine("PhotoTools.Core", "Localization", "CoreStrings"),
        Path.Combine("PhotoTools.App", "Localization", "Strings"),
    };

    private static Dictionary<string, string> ReadResx(string path)
    {
        return XDocument.Load(path).Root!.Elements("data")
            .ToDictionary(d => (string)d.Attribute("name")!, d => (string?)d.Element("value") ?? string.Empty, StringComparer.Ordinal);
    }

    [GeneratedRegex(@"\{(\d+)[^}]*\}")]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"\{l:Tr (\w+)\}")]
    private static partial Regex XamlKey();

    [GeneratedRegex(@"Loc\.Format\(""(\w+)""|Loc\.Instance\[""(\w+)""\]|new\([\w.]+, ""(\w+)""\)")]
    private static partial Regex CodeKey();

    private static SortedSet<string> Placeholders(string text)
    {
        return [.. Placeholder().Matches(text).Select(m => m.Groups[1].Value)];
    }

    [Theory]
    [MemberData(nameof(ResourceFiles))]
    public void Czech_resources_have_the_same_keys_and_placeholders_as_English(string baseName)
    {
        var english = ReadResx(RepoFiles.Src(baseName + ".resx"));
        var czech = ReadResx(RepoFiles.Src(baseName + ".cs.resx"));

        Assert.NotEmpty(english);
        Assert.Equal(english.Keys.Order(StringComparer.Ordinal), czech.Keys.Order(StringComparer.Ordinal));
        foreach (var (key, text) in english)
        {
            Assert.False(string.IsNullOrWhiteSpace(text), $"{key} (en) is empty");
            Assert.False(string.IsNullOrWhiteSpace(czech[key]), $"{key} (cs) is empty");
            Assert.True(Placeholders(text).SetEquals(Placeholders(czech[key])), $"{key}: placeholders differ between en and cs");
        }
    }

    [Fact]
    public void Every_key_used_by_the_app_exists_in_the_resources()
    {
        var keys = ReadResx(RepoFiles.Src("PhotoTools.App", "Localization", "Strings.resx")).Keys.ToHashSet(StringComparer.Ordinal);
        var appDir = RepoFiles.Src("PhotoTools.App");
        var used = new List<(string File, string Key)>();
        foreach (var file in Directory.EnumerateFiles(appDir, "*.*", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)))
        {
            var text = File.ReadAllText(file);
            if (file.EndsWith(".axaml", StringComparison.Ordinal))
            {
                used.AddRange(XamlKey().Matches(text).Select(m => (file, m.Groups[1].Value)));
            }
            else if (file.EndsWith(".cs", StringComparison.Ordinal))
            {
                used.AddRange(CodeKey().Matches(text)
                    .Select(m => (file, m.Groups.Values.Skip(1).First(g => g.Success).Value)));
            }
        }

        Assert.NotEmpty(used);
        var missing = used.Where(u => !keys.Contains(u.Key)).Select(u => $"{Path.GetFileName(u.File)}: {u.Key}").ToList();
        Assert.True(missing.Count == 0, "Missing resource keys: " + string.Join(", ", missing));
    }

    [GeneratedRegex(@"\b(Text|Content|Header|ToolTip\.Tip|PlaceholderText|Title)=""(?!\{|https?://)[^""]*[A-Za-z][^""]*""")]
    private static partial Regex XamlLiteral();

    [Fact]
    public void Views_have_no_hard_coded_texts()
    {
        var found = Directory.EnumerateFiles(RepoFiles.Src("PhotoTools.App", "Views"), "*.axaml")
            .SelectMany(f => XamlLiteral().Matches(File.ReadAllText(f)).Select(m => $"{Path.GetFileName(f)}: {m.Value}"))
            .ToList();
        Assert.True(found.Count == 0, "Hard-coded texts: " + string.Join(", ", found));
    }

    [Theory]
    [InlineData(AppLanguage.English, "cs-CZ", "en")]
    [InlineData(AppLanguage.Czech, "en-US", "cs")]
    [InlineData(AppLanguage.System, "cs-CZ", "cs")]
    [InlineData(AppLanguage.System, "cs", "cs")]
    [InlineData(AppLanguage.System, "en-GB", "en")]
    [InlineData(AppLanguage.System, "de-DE", "en")]
    [InlineData(AppLanguage.System, "sk-SK", "en")]
    public void Language_setting_resolves_to_a_supported_culture(AppLanguage language, string system, string expected)
    {
        Assert.Equal(expected, UiLanguage.Resolve(language, CultureInfo.GetCultureInfo(system)).Name);
    }

    [Fact]
    public void System_language_falls_back_to_English_for_the_invariant_culture()
    {
        Assert.Equal("en", UiLanguage.Resolve(AppLanguage.System, CultureInfo.InvariantCulture).Name);
    }

    [Fact]
    public void Planner_status_texts_follow_the_UI_culture()
    {
        var record = new ScanRecord(P("a.jpg"), null, null, null, null, null, null);
        var planner = new OffsetPlanner(new ZoneResolver("Europe/Prague", null), AmbiguousTimePolicy.Skip);
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = UiLanguage.English;
            Assert.Equal("Skip: no date", planner.PlanFile(Root, P("a.jpg"), record).StatusText);
            CultureInfo.CurrentUICulture = UiLanguage.Czech;
            Assert.Equal("Přeskočeno: chybí datum", planner.PlanFile(Root, P("a.jpg"), record).StatusText);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Fact]
    public void Language_and_theme_settings_round_trip()
    {
        var path = Path.Combine(Path.GetTempPath(), $"phototools-settings-{Guid.NewGuid():N}.json");
        try
        {
            var store = new SettingsStore(path);
            Assert.Equal(AppLanguage.System, store.Load().Language);
            Assert.Equal(AppTheme.System, store.Load().Theme);

            store.Save(new AppSettings { Language = AppLanguage.Czech, Theme = AppTheme.Lightroom });
            var loaded = store.Load();

            Assert.Equal(AppLanguage.Czech, loaded.Language);
            Assert.Equal(AppTheme.Lightroom, loaded.Theme);
            Assert.Contains("\"Lightroom\"", File.ReadAllText(path), StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }
}

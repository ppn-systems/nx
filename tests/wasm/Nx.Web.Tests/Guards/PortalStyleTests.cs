// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Web.Tests.Guards;

/// <summary>
/// Tree-wide rules of the portal's style sheets: every referenced file exists, nothing is left over, and both themes
/// keep text at 4.5:1 and control borders and focus at 3:1.
/// </summary>
public sealed partial class PortalStyleTests
{
    private const string LightBlock = "\n:root {";
    private const string SystemDarkBlock = "\n@media (prefers-color-scheme: dark) {\n    :root:not([data-theme=\"light\"]) {";
    private const string ChosenDarkBlock = "\n:root[data-theme=\"dark\"] {";

    [Fact]
    public void Css_EveryUrlPointsToAFileOfThePortal()
    {
        int seen = 0;
        foreach (string file in PortalAssets.WwwrootFiles("*.css"))
        {
            foreach (Match m in Url().Matches(File.ReadAllText(file)))
            {
                string url = m.Groups[1].Value;
                string path = url.StartsWith('/')
                    ? PortalAssets.WwwrootPath(url[1..])
                    : Path.Combine(Path.GetDirectoryName(file)!, url);
                Assert.True(File.Exists(path), $"{Path.GetFileName(file)}: url({url}) has no file");
                seen++;
            }
        }

        Assert.True(seen > 0);
    }

    [Fact]
    public void Css_EveryClassIsUsedByMarkupOrScript()
    {
        HashSet<string> words = [.. ClassValues().SelectMany(static v => Word().Matches(v)).Select(static m => m.Value)];
        HashSet<string> suffixes = new(
            PortalAssets.WasmSourceFiles().SelectMany(static f => Word().Matches(File.ReadAllText(f)).Select(static m => m.Value)),
            StringComparer.OrdinalIgnoreCase);
        // "badge badge--" + tone, "brand-mark--@Size": the modifier is composed from a stem and a value.
        string[] stems = [.. words.Where(static w => w.EndsWith("--", StringComparison.Ordinal))];

        List<string> unused = [];
        foreach (string file in PortalAssets.WwwrootFiles("*.css"))
        {
            foreach (string name in ClassesOf(File.ReadAllText(file)))
            {
                bool composed = stems.Any(stem => name.StartsWith(stem, StringComparison.Ordinal) && suffixes.Contains(name[stem.Length..]));
                if (!words.Contains(name) && !composed)
                {
                    unused.Add($"{Path.GetFileName(file)}: .{name}");
                }
            }
        }

        Assert.Empty(unused);
    }

    [Fact]
    public void Css_EveryCustomPropertyIsBothDefinedAndUsed()
    {
        string css = string.Join('\n', PortalAssets.WwwrootFiles("*.css").Select(static f => Comment().Replace(File.ReadAllText(f), string.Empty)));
        string scripts = string.Join('\n', PortalAssets.WwwrootFiles("*.js").Select(File.ReadAllText));
        HashSet<string> defined = [.. Definition().Matches(css).Select(static m => m.Groups[1].Value)];
        HashSet<string> used = [.. Use().Matches(css).Select(static m => m.Groups[1].Value)];

        Assert.Empty(defined.Except(used));
        // Set at run time: by the Blazor loader and by js/menu.js.
        Assert.DoesNotContain(used.Except(defined), name => name != "--blazor-load-percentage" && !scripts.Contains(name, StringComparison.Ordinal));
    }

    // Two rules for one selector silently merge: the later one wins wherever both set a property.
    [Theory]
    [InlineData("fonts.css", "boot.css", "tokens.css", "brands.css", "base.css", "controls.css", "lists.css",
        "dialogs.css", "overview.css", "audit.css", "auth.css", "crm.css", "setup.css", "people.css", "access.css", "person.css", "channels.css", "files.css", "layout.css")]
    [InlineData("fonts.css", "legal.css")]
    public void Css_NoSelectorHasASecondRuleOutsideAMediaQuery(params string[] sheets)
    {
        string css = Comment().Replace(string.Join('\n', sheets.Select(static s => PortalAssets.ReadWwwroot("css/" + s))), string.Empty);

        Assert.Empty(SecondRules(css));
    }

    [Theory]
    [InlineData(".a { color: red; } .a { margin: 0; }", ".a")]
    [InlineData(".a { font-size: 1px; } .b,\n.a { font-size: 9px; }", ".a { font-size }")]
    [InlineData(".a, .b { color: red; } .a { margin: 0; }", null)]
    [InlineData(":is(.a, .b) { color: red; } .b { color: blue; }", null)]
    [InlineData("@media print { .a { color: red; } } .a { color: blue; }", null)]
    public void SecondRules_AreFound_AlsoBehindASelectorList(string css, string? found)
        => Assert.Equal(found is null ? [] : [found], SecondRules(css));

    // A selector text that has two rules, and a property that two rules set for one selector of their lists.
    private static IEnumerable<string> SecondRules(string css)
    {
        (string Selectors, string Body)[] rules = [.. TopLevelRules(css)];
        IEnumerable<string> whole = rules.GroupBy(static r => r.Selectors, StringComparer.Ordinal)
            .Where(static g => g.Count() > 1).Select(static g => g.Key);
        IEnumerable<string> overridden = rules
            .SelectMany(static (rule, at) => SelectorList(rule.Selectors)
                .SelectMany(selector => Properties(rule.Body).Select(property => (Key: $"{selector} {{ {property} }}", At: at))))
            .GroupBy(static x => x.Key, StringComparer.Ordinal)
            .Where(static g => g.Select(static x => x.At).Distinct().Count() > 1)
            .Select(static g => g.Key);
        return whole.Concat(overridden);
    }

    // Split at the commas that are not inside :is(...) or [...].
    private static IEnumerable<string> SelectorList(string selectors)
    {
        int depth = 0;
        int start = 0;
        for (int i = 0; i < selectors.Length; i++)
        {
            depth += selectors[i] is '(' or '[' ? 1 : selectors[i] is ')' or ']' ? -1 : 0;
            if (selectors[i] == ',' && depth == 0)
            {
                yield return selectors[start..i].Trim();
                start = i + 1;
            }
        }

        yield return selectors[start..].Trim();
    }

    private static IEnumerable<string> Properties(string body)
        => body.Split(';').Where(static d => d.Contains(':', StringComparison.Ordinal))
            .Select(static d => d[..d.IndexOf(':', StringComparison.Ordinal)].Trim()).Distinct(StringComparer.Ordinal);

    // The rules that no at-rule block encloses.
    private static IEnumerable<(string Selectors, string Body)> TopLevelRules(string css)
    {
        int depth = 0;
        int start = 0;
        for (int i = 0; i < css.Length; i++)
        {
            if (css[i] == '{')
            {
                string selector = string.Join(' ', css[start..i].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
                if (depth == 0 && !selector.StartsWith('@'))
                {
                    yield return (selector, css[(i + 1)..css.IndexOf('}', i)]);
                }

                depth++;
                start = i + 1;
            }
            else if (css[i] is '}' or ';')
            {
                depth -= css[i] == '}' ? 1 : 0;
                start = i + 1;
            }
        }
    }

    // nx, whose colours are those of tokens.css, and every brand of brands/, each in both themes.
    public static TheoryData<string, bool> EveryBrandAndTheme()
    {
        TheoryData<string, bool> data = [];
        foreach (string brand in Brands().Prepend("nx"))
        {
            data.Add(brand, false);
            data.Add(brand, true);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(EveryBrandAndTheme))]
    public void Tokens_MeetTheContrastMinimum(string brand, bool dark)
    {
        ArgumentNullException.ThrowIfNull(brand);
        Dictionary<string, string> theme = Theme(dark, brand);
        string[] grounds = ["surface-page", "surface-1", "surface-2", "state-hover"];
        List<(string Fore, string Back, double Minimum)> pairs = [];
        foreach (string ground in grounds)
        {
            pairs.Add(("text-primary", ground, 4.5));
            pairs.Add(("text-secondary", ground, 4.5));
        }

        foreach (string state in new[] { "success", "warning", "danger", "info" })
        {
            pairs.Add((state, state + "-soft", 4.5));
            pairs.Add((state, "surface-1", 4.5));
        }

        pairs.AddRange(
        [
            ("link", "surface-1", 4.5), ("link", "surface-page", 4.5), ("link", "info-soft", 4.5),
            ("link", "accent-soft", 4.5), ("link", "surface-2", 4.5), ("link", "state-hover", 4.5),
            ("text-primary", "accent-soft", 4.5), ("text-secondary", "accent-soft", 4.5),
            ("accent-contrast", "accent", 4.5), ("accent-contrast", "accent-hover", 4.5),
            ("surface-1", "danger", 4.5),
            ("hero-text", "hero-bg", 4.5), ("hero-muted", "hero-bg", 4.5), ("hero-text", "hero-active", 4.5),
            ("control-border", "surface-1", 3), ("control-border", "surface-page", 3), ("control-border", "surface-2", 3),
            ("control-border", "state-hover", 3), ("accent", "state-hover", 3),
            ("accent", "surface-1", 3), ("accent", "surface-page", 3), ("accent", "surface-2", 3),
        ]);

        List<string> failures = [];
        foreach ((string fore, string back, double minimum) in pairs)
        {
            double ratio = Contrast(theme[fore], theme[back]);
            if (ratio < minimum)
            {
                failures.Add(string.Create(CultureInfo.InvariantCulture, $"{fore} on {back}: {ratio:F2} < {minimum}"));
            }
        }

        Assert.Empty(failures);
    }

    // The three blocks the generator writes for a brand: light, dark following the system, dark chosen.
    [Fact]
    public void Brands_EveryBrandHasItsThreeBlocksAndBothDarkFormsAreEqual()
    {
        Assert.NotEmpty(Brands());
        foreach (string brand in Brands())
        {
            Dictionary<string, string> light = Declarations(BrandBlock(brand, BrandForm.Light));
            Dictionary<string, string> system = Declarations(BrandBlock(brand, BrandForm.SystemDark));
            Dictionary<string, string> chosen = Declarations(BrandBlock(brand, BrandForm.ChosenDark));

            Assert.NotEmpty(light);
            Assert.Equal(light.Keys.Order(StringComparer.Ordinal), chosen.Keys.Order(StringComparer.Ordinal));
            Assert.Equal(system.OrderBy(static d => d.Key, StringComparer.Ordinal), chosen.OrderBy(static d => d.Key, StringComparer.Ordinal));
        }
    }

    // brands.css is what the generator wrote from brands/<slug>/brand.json: an edit of the one without the other shows.
    [Fact]
    public void Brands_TheSheetHoldsTheColoursOfTheirBrandFiles()
    {
        foreach (string brand in Brands())
        {
            using JsonDocument file = JsonDocument.Parse(File.ReadAllText(PortalAssets.RepositoryPath(Path.Combine("brands", brand, "brand.json"))));
            JsonElement colors = file.RootElement.GetProperty("portalColors");
            foreach ((string scheme, BrandForm form) in new[] { ("light", BrandForm.Light), ("dark", BrandForm.ChosenDark) })
            {
                Dictionary<string, string> block = Declarations(BrandBlock(brand, form));
                Dictionary<string, string> expected = colors.GetProperty(scheme).EnumerateObject().ToDictionary(
                    static c => "--" + CamelHump().Replace(c.Name, "-$0").ToLowerInvariant(),
                    static c => c.Value.GetString()!,
                    StringComparer.Ordinal);

                Assert.Equal(expected.OrderBy(static d => d.Key, StringComparer.Ordinal), block.OrderBy(static d => d.Key, StringComparer.Ordinal));
            }
        }
    }

    // The pages that do not read tokens.css name the page colour themselves.
    [Fact]
    public void PageColours_AreTheSameInTheLegalPagesTheShellAndTheManifest()
    {
        Dictionary<string, string> light = Theme(dark: false);
        Dictionary<string, string> dark = Theme(dark: true);

        string legal = Comment().Replace(PortalAssets.ReadWwwroot("css/legal.css"), string.Empty);
        int media = legal.IndexOf("@media (prefers-color-scheme: dark)", StringComparison.Ordinal);
        Assert.True(media > 0);
        foreach ((string block, Dictionary<string, string> theme) in new[] { (legal[..media], light), (legal[media..legal.IndexOf('}', media)], dark) })
        {
            Match[] colors = [.. HexToken().Matches(block).Cast<Match>()];
            Assert.NotEmpty(colors);
            Assert.All(colors, m => Assert.Equal(theme[m.Groups[1].Value], m.Groups[2].Value));
        }

        string index = PortalAssets.ReadWwwroot("index.html");
        Assert.Contains($"content=\"{light["surface-page"]}\" data-scheme=\"light\"", index, StringComparison.Ordinal);
        Assert.Contains($"content=\"{dark["surface-page"]}\" data-scheme=\"dark\"", index, StringComparison.Ordinal);

        using JsonDocument manifest = JsonDocument.Parse(PortalAssets.ReadWwwroot("manifest.webmanifest"));
        Assert.Equal(light["surface-page"], manifest.RootElement.GetProperty("theme_color").GetString());
        Assert.Equal(light["surface-page"], manifest.RootElement.GetProperty("background_color").GetString());
    }

    private enum BrandForm
    {
        Light,
        SystemDark,
        ChosenDark,
    }

    private static string[] Brands()
        => [.. Directory.GetDirectories(PortalAssets.RepositoryPath("brands"))
            .Where(static d => File.Exists(Path.Combine(d, "brand.json")))
            .Select(static d => Path.GetFileName(d))
            .Order(StringComparer.Ordinal)];

    private static string BrandBlock(string brand, BrandForm form)
    {
        string root = $":root[data-brand=\"{brand}\"]";
        string opening = form == BrandForm.Light ? $"\n{root} {{"
            : form == BrandForm.ChosenDark ? $"\n{root}[data-theme=\"dark\"] {{"
            : $"\n@media (prefers-color-scheme: dark) {{\n    {root}:not([data-theme=\"light\"]) {{";
        return Block(opening, "brands.css");
    }

    // What can put a class on an element: class attributes (and component parameters named ...Class), C# members
    // named ...Class, and classList / className in scripts. A word anywhere else does not count.
    private static IEnumerable<string> ClassValues()
    {
        foreach (string file in PortalAssets.RazorFiles().Concat(PortalAssets.WwwrootFiles("*.html")))
        {
            string text = File.ReadAllText(file);
            foreach (Match attribute in ClassAttribute().Matches(text))
            {
                yield return AttributeValue(text, attribute.Index + attribute.Length);
            }
        }

        foreach (string file in PortalAssets.WasmSourceFiles())
        {
            foreach (Match member in ClassMember().Matches(File.ReadAllText(file)))
            {
                yield return Literals(member.Groups[1].Value);
            }
        }

        foreach (string file in PortalAssets.WwwrootFiles("*.js"))
        {
            foreach (Match call in ScriptClass().Matches(File.ReadAllText(file)))
            {
                yield return Literals(call.Value);
            }
        }
    }

    // The text of an attribute up to its closing quote. Of a Razor @( ... ) expression only the string literals count.
    private static string AttributeValue(string text, int at)
    {
        StringBuilder value = new();
        while (at < text.Length && text[at] != '"')
        {
            if (text[at] == '@' && at + 1 < text.Length && text[at + 1] == '(')
            {
                int start = at + 2;
                int depth = 1;
                bool quoted = false;
                for (at = start; at < text.Length && depth > 0; at++)
                {
                    quoted ^= text[at] == '"';
                    depth += quoted ? 0 : text[at] == '(' ? 1 : text[at] == ')' ? -1 : 0;
                }

                _ = value.Append(' ').Append(Literals(text[start..(at - 1)])).Append(' ');
            }
            else if (text[at] == '@')
            {
                // A plain @Name: the stem before it stays, the name is not a class.
                for (at++; at < text.Length && (char.IsLetterOrDigit(text[at]) || text[at] is '_' or '.'); at++)
                {
                }

                _ = value.Append(' ');
            }
            else
            {
                _ = value.Append(text[at++]);
            }
        }

        return value.ToString();
    }

    private static string Literals(string code)
        => string.Join(' ', AnyQuoted().Matches(code).Select(static m => m.Value[1..^1]));

    private static IEnumerable<string> ClassesOf(string css)
    {
        string bare = Url().Replace(Comment().Replace(css, string.Empty), string.Empty);
        return Selector().Matches(bare)
            .SelectMany(static m => ClassName().Matches(QuotedText().Replace(m.Groups[1].Value, string.Empty)))
            .Select(static m => m.Groups[1].Value)
            .Distinct(StringComparer.Ordinal);
    }

    private static Dictionary<string, string> Theme(bool dark, string brand = "nx")
    {
        List<string> blocks = dark ? [Block(LightBlock), Block(ChosenDarkBlock)] : [Block(LightBlock)];
        if (brand != "nx")
        {
            blocks.Add(BrandBlock(brand, BrandForm.Light));
            if (dark)
            {
                blocks.Add(BrandBlock(brand, BrandForm.ChosenDark));
            }
        }

        Dictionary<string, string> theme = [];
        foreach (string block in blocks)
        {
            foreach (Match m in HexToken().Matches(block))
            {
                theme[m.Groups[1].Value] = m.Groups[2].Value;
            }
        }

        return theme;
    }

    // The body of the one rule of a sheet (tokens.css) that starts with this text.
    private static string Block(string opening, string sheet = "tokens.css")
    {
        string css = Comment().Replace(PortalAssets.ReadWwwroot("css/" + sheet), string.Empty).ReplaceLineEndings("\n");
        int start = css.IndexOf(opening, StringComparison.Ordinal);
        Assert.True(start >= 0 && css.IndexOf(opening, start + 1, StringComparison.Ordinal) < 0, sheet + " needs one " + opening);
        start += opening.Length;
        return css[start..css.IndexOf('}', start)];
    }

    private static Dictionary<string, string> Declarations(string block)
        => block.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(static d => d.Split(':', 2, StringSplitOptions.TrimEntries))
            .ToDictionary(static d => d[0], static d => d[1], StringComparer.Ordinal);

    // Without the attribute the media rule decides, with it the attribute: the two dark blocks say the same.
    [Fact]
    public void Tokens_TheTwoDarkBlocksAreEqual()
    {
        Dictionary<string, string> system = Declarations(Block(SystemDarkBlock));
        Dictionary<string, string> chosen = Declarations(Block(ChosenDarkBlock));

        Assert.True(chosen.Remove("color-scheme", out string? scheme) && scheme == "dark");
        Assert.NotEmpty(system);
        Assert.Equal(system.OrderBy(static d => d.Key, StringComparer.Ordinal), chosen.OrderBy(static d => d.Key, StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(LightBlock, "light dark")]
    [InlineData("\n:root[data-theme=\"light\"] {", "light")]
    [InlineData(ChosenDarkBlock, "dark")]
    public void Tokens_FormControlsAndScrollBarsFollowTheChoice(string block, string scheme)
    {
        ArgumentNullException.ThrowIfNull(block);

        Assert.Equal(scheme, Declarations(Block(block))["color-scheme"]);
    }

    // The white logo sits on the brand tile in both themes.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Tokens_TheLogoShowsOnItsTile(bool dark)
        => Assert.True(Contrast("#ffffff", Theme(dark)["brand-tile"]) >= 3);

    private static double Contrast(string first, string second)
    {
        double a = Luminance(first);
        double b = Luminance(second);
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    private static double Luminance(string hex)
    {
        double Channel(int at)
        {
            double value = int.Parse(hex.AsSpan(at, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
            return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Channel(1)) + (0.7152 * Channel(3)) + (0.0722 * Channel(5));
    }

    [GeneratedRegex(@"url\(\s*[""']?([^""')]+)[""']?\s*\)", RegexOptions.IgnoreCase)]
    private static partial Regex Url();

    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex Comment();

    [GeneratedRegex(@"([^{}]+)\{")]
    private static partial Regex Selector();

    [GeneratedRegex(@"""[^""]*""")]
    private static partial Regex QuotedText();

    [GeneratedRegex(@"\.([A-Za-z_][A-Za-z0-9_-]*)")]
    private static partial Regex ClassName();

    [GeneratedRegex(@"(?<![\w-])[\w-]*[Cc]lass=""")]
    private static partial Regex ClassAttribute();

    [GeneratedRegex(@"\b\w*Class\b(?:\s*\{[^}]*\})?\s*=>?([^;]*);")]
    private static partial Regex ClassMember();

    [GeneratedRegex(@"classList\.\w+\([^)]*\)|className\s*=[^;]*")]
    private static partial Regex ScriptClass();

    [GeneratedRegex(@"""[^""]*""|'[^']*'")]
    private static partial Regex AnyQuoted();

    [GeneratedRegex(@"[A-Za-z0-9_-]+")]
    private static partial Regex Word();

    [GeneratedRegex(@"(?<![\w(-])(--[a-z0-9-]+)\s*:")]
    private static partial Regex Definition();

    [GeneratedRegex(@"var\(\s*(--[a-z0-9-]+)")]
    private static partial Regex Use();

    [GeneratedRegex("[A-Z]")]
    private static partial Regex CamelHump();

    [GeneratedRegex(@"--([a-z0-9-]+):\s*(#[0-9a-fA-F]{6})\b")]
    private static partial Regex HexToken();
}

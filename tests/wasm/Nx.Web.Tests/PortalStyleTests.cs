// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Web.Tests;

/// <summary>
/// Tree-wide rules of the portal's style sheets: every referenced file exists, nothing is left over, and both themes
/// keep text at 4.5:1 and control borders and focus at 3:1.
/// </summary>
public sealed partial class PortalStyleTests
{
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
    [InlineData("fonts.css", "boot.css", "tokens.css", "components.css", "layout.css")]
    [InlineData("fonts.css", "legal.css")]
    public void Css_NoSelectorHasASecondRuleOutsideAMediaQuery(params string[] sheets)
    {
        string css = Comment().Replace(string.Join('\n', sheets.Select(static s => PortalAssets.ReadWwwroot("css/" + s))), string.Empty);
        string[] repeated =
        [
            .. TopLevelSelectors(css).GroupBy(static s => s, StringComparer.Ordinal).Where(static g => g.Count() > 1).Select(static g => g.Key),
        ];

        Assert.Empty(repeated);
    }

    // The selectors of the rules that no at-rule block encloses.
    private static IEnumerable<string> TopLevelSelectors(string css)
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
                    yield return selector;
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Tokens_MeetTheContrastMinimum(bool dark)
    {
        Dictionary<string, string> theme = Theme(dark);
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
            ("accent-contrast", "accent", 4.5), ("accent-contrast", "accent-hover", 4.5),
            ("surface-1", "danger", 4.5),
            ("hero-text", "hero-bg", 4.5), ("hero-muted", "hero-bg", 4.5),
            ("control-border", "surface-1", 3), ("control-border", "surface-page", 3), ("control-border", "surface-2", 3),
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

    private static Dictionary<string, string> Theme(bool dark)
    {
        string css = Comment().Replace(PortalAssets.ReadWwwroot("css/tokens.css"), string.Empty);
        int split = css.IndexOf("@media (prefers-color-scheme: dark)", StringComparison.Ordinal);
        Assert.True(split > 0);
        Dictionary<string, string> theme = [];
        foreach (string block in (string[])(dark ? [css[..split], css[split..]] : [css[..split]]))
        {
            foreach (Match m in HexToken().Matches(block))
            {
                theme[m.Groups[1].Value] = m.Groups[2].Value;
            }
        }

        return theme;
    }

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

    [GeneratedRegex(@"--([a-z0-9-]+):\s*(#[0-9a-fA-F]{6})\b")]
    private static partial Regex HexToken();
}

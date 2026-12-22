// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>A button without readable text has an automation name, so a screen reader can say what it does.</summary>
public sealed class ButtonAutomationNameGuardTests
{
    private const string Name = "AutomationProperties.Name";

    private static readonly string[] s_buttonTypes =
    [
        "Button", "ToggleButton", "RepeatButton", "RadioButton", "CheckBox", "ToggleSwitch",
        "SplitButton", "ToggleSplitButton", "DropDownButton", "HyperlinkButton",
    ];

    [Fact]
    public void EveryButtonInTheClientViews_HasReadableTextOrAnAutomationName()
    {
        string root = Path.Combine(RepositoryLayout.Root, "ui", "Nx.UI.Components");
        List<(string File, XDocument Document)> views =
        [
            .. Directory.EnumerateFiles(root, "*.axaml", SearchOption.AllDirectories)
                .Where(static f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                    && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal)
                .Select(f => (Path.GetRelativePath(RepositoryLayout.Root, f), XDocument.Load(f, LoadOptions.SetLineInfo))),
        ];

        List<string> unnamed = Unnamed(views);

        Assert.True(views.Count > 20, "The guard found no views to read.");
        Assert.True(
            unnamed.Count == 0,
            "These buttons have no readable text, or rename a type that names itself. Give each AutomationProperties.Name (the text of its tooltip where it has one):\n"
            + string.Join('\n', unnamed));
    }

    [Theory]
    [InlineData("<Button><PathIcon /></Button>", true)]
    [InlineData("<Button AutomationProperties.Name=\"\"><PathIcon /></Button>", true)]
    [InlineData("<Button AutomationProperties.Name=\" \" Content=\"{Binding L.Close}\" />", true)]
    [InlineData("<Button ToolTip.Tip=\"{Binding L.Close}\"><PathIcon /></Button>", true)]
    [InlineData("<ToggleSwitch OnContent=\"\" />", true)]
    [InlineData("<Button><TextBlock Text=\"B\" /></Button>", true)]
    [InlineData("<Button Content=\"{Binding Item}\" />", true)]
    [InlineData("<Button><PathIcon /><Button.Flyout><TextBlock Text=\"{Binding L.Menu}\" /></Button.Flyout></Button>", true)]
    [InlineData("<Button AutomationProperties.Name=\"{Binding L.Close}\"><PathIcon /></Button>", false)]
    [InlineData("<Button><AutomationProperties.Name><MultiBinding /></AutomationProperties.Name></Button>", false)]
    [InlineData("<Button Content=\"{Binding L.Close}\" />", false)]
    [InlineData("<CheckBox Content=\"Ctrl\" />", false)]
    [InlineData("<Button><StackPanel><TextBlock Text=\"{Binding Title}\" /></StackPanel></Button>", false)]
    public void Scanner_FlagsOnlyButtonsWithNeitherTextNorName(string markup, bool flagged)
        => Assert.Equal(flagged, Unnamed([("sample.axaml", XDocument.Parse(markup, LoadOptions.SetLineInfo))]).Count == 1);

    [Fact]
    public void Scanner_JudgesACustomButtonAtItsOwnRoot_OrAtEachUse()
    {
        const string Root = "<Button xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" x:Class=\"A.{0}\"{1} />";
        static (string, XDocument) Parse(string file, string markup) => (file, XDocument.Parse(markup, LoadOptions.SetLineInfo));

        List<string> unnamed = Unnamed(
        [
            Parse("named.axaml", string.Format(System.Globalization.CultureInfo.InvariantCulture, Root, "Named", " AutomationProperties.Name=\"{Binding Title}\"")),
            Parse("bare.axaml", string.Format(System.Globalization.CultureInfo.InvariantCulture, Root, "Bare", string.Empty)),
            Parse("use.axaml", "<Panel>\n<Named />\n<Bare />\n<Named AutomationProperties.Name=\"{Binding File}\" />\n</Panel>"),
        ]);

        Assert.Equal(["use.axaml:3 Bare", "use.axaml:4 Named"], unnamed);
    }

    private static List<string> Unnamed(IReadOnlyList<(string File, XDocument Document)> views)
    {
        // A custom button is judged where it is used, unless its own root names every instance.
        HashSet<string> types = new(s_buttonTypes, StringComparer.Ordinal);
        HashSet<string> namedTypes = new(StringComparer.Ordinal);
        HashSet<XElement> customRoots = [];
        foreach ((_, XDocument document) in views)
        {
            XElement element = document.Root!;
            string? type = element.Attributes().FirstOrDefault(static a => a.Name.LocalName == "Class")?.Value.Split('.')[^1];
            if (type is null || !s_buttonTypes.Contains(element.Name.LocalName, StringComparer.Ordinal))
            {
                continue;
            }

            _ = types.Add(type);
            _ = customRoots.Add(element);
            if (HasName(element))
            {
                _ = namedTypes.Add(type);
            }
        }

        List<string> unnamed = [];
        foreach ((string file, XDocument document) in views)
        {
            foreach (XElement element in document.Descendants())
            {
                string type = element.Name.LocalName;
                if (!types.Contains(type) || customRoots.Contains(element))
                {
                    continue;
                }

                // A type that names itself is not renamed where it is used: the override would hide what it says.
                bool named = namedTypes.Contains(type) ? !SetsName(element) : HasName(element) || (!SetsName(element) && HasReadableText(element));
                if (named)
                {
                    continue;
                }

                unnamed.Add($"{file}:{((IXmlLineInfo)element).LineNumber} {type}");
            }
        }

        return unnamed;
    }

    private static bool SetsName(XElement element)
        => element.Attribute(Name) is not null || element.Elements().Any(static e => e.Name.LocalName == Name);

    private static bool HasName(XElement element)
        => !string.IsNullOrWhiteSpace(element.Attribute(Name)?.Value)
            || element.Elements().Any(static e => e.Name.LocalName == Name && e.HasElements);

    // Readable: a bound string or a word. A single glyph, or content that only a template can turn into text, is not.
    private static bool HasReadableText(XElement button)
    {
        string? content = button.Attribute("Content")?.Value;
        if (content is not null)
        {
            return content.StartsWith('{')
                ? content.Contains(" L.", StringComparison.Ordinal)
                    || content.EndsWith("Label}", StringComparison.Ordinal)
                    || content.EndsWith("Text}", StringComparison.Ordinal)
                : content.Count(char.IsLetter) >= 3;
        }

        // Flyouts, menus and tooltips are property elements (their name has a dot): they are not the button's face.
        return button.Elements()
            .Where(static e => !e.Name.LocalName.Contains('.', StringComparison.Ordinal))
            .SelectMany(static e => e.DescendantsAndSelf())
            .Any(static e => e.Name.LocalName is "TextBlock" or "SelectableTextBlock"
                && e.Attribute("Text")?.Value.StartsWith('{') == true);
    }
}

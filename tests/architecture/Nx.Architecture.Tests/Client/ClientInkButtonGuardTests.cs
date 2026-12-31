// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace Nx.Architecture.Tests.Client;

/// <summary>Rules of the ink surfaces of the chat client that a contrast test of the palette cannot see in a view.</summary>
public sealed class ClientInkButtonGuardTests
{
    /// <summary>The button classes whose colours change with the state of the button.</summary>
    private static readonly string[] s_inkClasses = ["primary", "send"];

    private static readonly string[] s_navigationBars = ["RailSectionSwitcherView", "MobileTabBarView", "WorkspaceRailView"];

    private static IEnumerable<(string Path, XElement Root)> Views()
        => ((string[])["ui", "app"])
            .SelectMany(layer => Directory.EnumerateFiles(Path.Combine(RepositoryLayout.Root, layer), "*.axaml", SearchOption.AllDirectories))
            .Select(static file => (RepositoryLayout.Relative(file), file))
            .Where(static f => !f.Item1.Contains("/bin/", StringComparison.Ordinal) && !f.Item1.Contains("/obj/", StringComparison.Ordinal))
            .Select(static f => (f.Item1, XDocument.Load(f.file).Root!));

    private static bool IsInkButton(XElement element)
        => element.Name.LocalName == "Button"
            && (element.Attribute("Classes")?.Value.Split(' ').Any(c => s_inkClasses.Contains(c)) ?? false);

    [Fact]
    public void ChildrenOfAnInkButton_InheritItsForeground()
    {
        List<string> violations = [];
        int buttons = 0;
        foreach ((string path, XElement root) in Views())
        {
            foreach (XElement button in root.DescendantsAndSelf().Where(IsInkButton))
            {
                buttons++;
                violations.AddRange(button.Descendants()
                    .Where(static e => e.Attribute("Foreground") is not null)
                    .Select(e => $"{path}: {e.Name.LocalName} in a {button.Attribute("Classes")!.Value} button"));
            }
        }

        Assert.True(buttons > 0);
        Assert.True(
            violations.Count == 0,
            $"Set Foreground on the button only: a child that sets its own keeps the ink label when the button is disabled.{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    [Fact]
    public void UnreadBadgesOfTheNavigationBars_HaveARingOfTheBarColour()
    {
        XElement[] badges =
        [
            .. Views()
                .Where(static v => s_navigationBars.Any(n => v.Path.EndsWith("/" + n + ".axaml", StringComparison.Ordinal)))
                .SelectMany(static v => v.Root.Descendants())
                .Where(static e => e.Attribute("Background")?.Value == "{DynamicResource Nx.UnreadBadge}"),
        ];

        Assert.NotEmpty(badges);
        Assert.All(badges, static badge => Assert.Equal("{DynamicResource Nx.RailBg}", badge.Attribute("BorderBrush")?.Value));
    }

    [Fact]
    public void OnAccentContent_IsNotFilledWithTheTextBlue()
    {
        const string fill = "{DynamicResource Nx.Accent}";
        const string onAccent = "{DynamicResource Nx.TextOnAccent}";
        static bool Sets(XElement style, string property, string value)
            => style.Elements().Any(s => s.Attribute("Property")?.Value == property && s.Attribute("Value")?.Value == value);

        List<string> violations = [];
        foreach ((string path, XElement root) in Views())
        {
            foreach (XElement element in root.DescendantsAndSelf())
            {
                bool isStyle = element.Name.LocalName == "Style";
                if (!(isStyle ? Sets(element, "Background", fill) : element.Attribute("Background")?.Value == fill || element.Attribute("Fill")?.Value == fill))
                {
                    continue;
                }

                // A style of "X.Styles" paints X, so the content of X is drawn on its fill.
                XElement? painted = isStyle && element.Parent!.Name.LocalName.EndsWith(".Styles", StringComparison.Ordinal) ? element.Parent.Parent : element;
                if ((isStyle && Sets(element, "Foreground", onAccent))
                    || painted!.DescendantsAndSelf().Any(static e => e.Attribute("Foreground")?.Value == onAccent))
                {
                    violations.Add($"{path}: {element.Name.LocalName} {element.Attribute("Selector")?.Value}");
                }
            }
        }

        Assert.True(
            violations.Count == 0,
            $"White content sits on Nx.PrimaryButtonBg: Nx.Accent is the blue of text and marks, too light under it in the dark theme.{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }
}

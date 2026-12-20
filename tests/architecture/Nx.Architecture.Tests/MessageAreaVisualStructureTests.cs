// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Pins the structure of the message-area visuals: horizontal reaction picker and vector delivery ticks.</summary>
public sealed class MessageAreaVisualStructureTests
{
    private static string Components => Path.Combine(RepositoryLayout.Root, "ui", "Nx.UI.Components");

    [Fact]
    public void ConversationTimelineView_UsesPickerControlAndNoMenuFlyout()
    {
        string view = File.ReadAllText(Path.Combine(Components, "Views", "ConversationTimelineView.axaml"));

        Assert.DoesNotContain("MenuFlyout", view, StringComparison.Ordinal);
        Assert.DoesNotContain("ReactionChoices[", view, StringComparison.Ordinal);
        Assert.Equal(2, CountOf(view, "<controls:ReactionPickerControl"));
    }

    [Fact]
    public void DeliveryTicks_AreVectorIconsNotTextGlyphs()
    {
        string view = File.ReadAllText(Path.Combine(Components, "Views", "ConversationTimelineView.axaml"));
        string projector = File.ReadAllText(Path.Combine(RepositoryLayout.Root, "ui", "Nx.UI.ViewModels", "Timeline", "TimelineEntryProjector.cs"));
        string icons = File.ReadAllText(Path.Combine(Components, "Themes", "Icons.axaml"));

        Assert.DoesNotContain("Text=\"{Binding DeliveryGlyph}\"", view, StringComparison.Ordinal);
        Assert.DoesNotContain("\"\u2713\"", projector, StringComparison.Ordinal);
        Assert.Equal(1, CountOf(icons, "x:Key=\"Nx.Icon.DeliverySent\""));
        Assert.Equal(1, CountOf(icons, "x:Key=\"Nx.Icon.DeliveryDouble\""));
    }

    private static int CountOf(string text, string needle)
    {
        int count = 0;
        int index = text.IndexOf(needle, StringComparison.Ordinal);
        while (index >= 0)
        {
            count++;
            index = text.IndexOf(needle, index + needle.Length, StringComparison.Ordinal);
        }

        return count;
    }
}

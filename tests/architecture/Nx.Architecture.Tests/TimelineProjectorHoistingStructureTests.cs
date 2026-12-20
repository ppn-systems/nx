// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// Keeps per-message invariants (localized labels, local dates, mention names) hoisted out of the timeline projection loop.
/// File-based on purpose: the architecture project does not reference the UI projects.
/// </summary>
public sealed class TimelineProjectorHoistingStructureTests
{
    private const string LoopStart = "for (int i = 0; i < messages.Count; i++)";

    [Fact]
    public void ProjectionLoop_ResolvesNoLabelsAndConvertsNoDates()
    {
        string source = Read("TimelineEntryProjector.cs");

        Assert.Equal(1, Count(source, LoopStart));
        int start = source.IndexOf(LoopStart, StringComparison.Ordinal);
        int end = source.IndexOf("return entries;", start, StringComparison.Ordinal);
        Assert.True(end > start);
        string loop = source[start..end];

        Assert.DoesNotContain("loc.Get(", loop, StringComparison.Ordinal);
        Assert.DoesNotContain("loc.DeliveryPill", loop, StringComparison.Ordinal);
        Assert.DoesNotContain("ToLocalTime()", loop, StringComparison.Ordinal);
        Assert.DoesNotContain("BuildChoices(room.RoomId, msg, loc", loop, StringComparison.Ordinal);
        Assert.Equal(1, Count(source, "TimelineLabels.Create(loc)"));
        Assert.Equal(1, Count(source, "ToLocalTime()"));
    }

    [Fact]
    public void MentionSpanResolver_DoesNotRebuildNamesPerMessage()
        => Assert.DoesNotContain("directory.Values", Read("MentionSpanResolver.cs"), StringComparison.Ordinal);

    [Fact]
    public void ReactionBarBuilder_TakesPreResolvedNames()
    {
        string source = Read("ReactionBarBuilder.cs");

        Assert.DoesNotContain("loc.Get(", source[source.IndexOf("BuildChoices(", StringComparison.Ordinal)..], StringComparison.Ordinal);
        int signature = source.IndexOf("BuildChoices(", StringComparison.Ordinal);
        string parameters = source[signature..source.IndexOf(')', signature)];
        Assert.DoesNotContain("LocalizationService", parameters, StringComparison.Ordinal);
    }

    private static string Read(string file)
        => File.ReadAllText(Path.Combine(RepositoryLayout.Root, "ui", "Nx.UI.ViewModels", "Timeline", file));

    private static int Count(string text, string needle)
    {
        int count = 0;
        int index = 0;
        while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }

        return count;
    }
}

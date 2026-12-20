// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// Locks the client refresh hot paths: read receipts rebuild the timeline only on a threshold crossing,
/// and the conversation list resolves label colours from one per-refresh index.
/// File-based on purpose: the architecture project does not reference the UI projects.
/// </summary>
public sealed class ClientRefreshHotPathStructureTests
{
    private const string WorkspaceDir = "ui/Nx.UI.ViewModels/Workspace";

    [Fact]
    public void ConversationLabelManager_HasNoPerRoomLabelScan()
    {
        string source = Read(WorkspaceDir + "/ConversationLabelManagerViewModel.cs");

        Assert.DoesNotContain("TryResolvePrimaryLabel", source, StringComparison.Ordinal);
        Assert.Contains("BuildPrimaryLabelColorIndex(", source, StringComparison.Ordinal);
    }

    [Fact]
    public void RefreshConversationList_BuildsLabelIndexLazilyOncePerScope()
    {
        string source = Read(WorkspaceDir + "/WorkspaceViewModel.Sidebar.cs");
        int start = source.IndexOf("private void RefreshConversationList()", StringComparison.Ordinal);
        Assert.True(start >= 0, "RefreshConversationList not found.");
        int end = source.IndexOf("\n    private ", start + 10, StringComparison.Ordinal);
        string body = end > start ? source[start..end] : source[start..];

        Assert.DoesNotContain("TryResolvePrimaryLabel", body, StringComparison.Ordinal);
        Assert.Equal(1, Count(body, "??= this.OmnichannelLabels.BuildPrimaryLabelColorIndex()"));
        Assert.Equal(1, Count(body, "??= this.Labels.BuildPrimaryLabelColorIndex()"));
    }

    [Fact]
    public void RoomPresence_OnReadReceivedGatesRebuildOnCrossing()
    {
        string source = Read(WorkspaceDir + "/RoomPresenceViewModel.cs");
        int start = source.IndexOf("private void OnReadReceived(", StringComparison.Ordinal);
        Assert.True(start >= 0, "OnReadReceived not found.");
        int end = source.IndexOf("\n    private ", start + 10, StringComparison.Ordinal);
        string body = end > start ? source[start..end] : source[start..];

        Assert.True(Count(source, "CrossesLatestOwn(") >= 2, "CrossesLatestOwn must be defined and used.");
        Assert.Contains("CrossesLatestOwn(", body, StringComparison.Ordinal);
        Assert.Contains("SeenByProjector.FindLatestOwn(", source, StringComparison.Ordinal);
        Assert.Contains("RebuildActiveTimeline();", body, StringComparison.Ordinal);
        int rebuild = body.IndexOf("this.RebuildActiveTimeline();", StringComparison.Ordinal);
        int gate = body.IndexOf("if (CrossesLatestOwn(", StringComparison.Ordinal);
        Assert.True(gate >= 0 && gate < rebuild, "RebuildActiveTimeline must sit inside the CrossesLatestOwn gate.");
    }

    [Fact]
    public void SeenByProjector_HasSingleLatestOwnDefinition()
    {
        string source = Read("ui/Nx.UI.ViewModels/Timeline/SeenByProjector.cs");
        int start = source.IndexOf("public static SeenByResult? Project(", StringComparison.Ordinal);
        Assert.True(start >= 0, "Project not found.");
        int end = source.IndexOf("\n    /// <summary>", start, StringComparison.Ordinal);
        string project = source[start..end];

        Assert.True(Count(source, "FindLatestOwn(") >= 2, "FindLatestOwn must be defined and used.");
        Assert.Contains("FindLatestOwn(", project, StringComparison.Ordinal);
        Assert.DoesNotContain("for (int i = messages.Count - 1", project, StringComparison.Ordinal);
    }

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

    private static string Read(string relativePath) =>
        File.ReadAllText(Path.Combine(RepositoryLayout.Root, relativePath));
}

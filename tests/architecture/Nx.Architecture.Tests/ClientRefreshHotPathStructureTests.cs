// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// Locks the client refresh hot path: the conversation list resolves label colours from one index per refresh.
/// File-based on purpose: the architecture project does not reference the UI projects.
/// </summary>
public sealed class ClientRefreshHotPathStructureTests
{
    private const string WorkspaceDir = "ui/Nx.UI.ViewModels/Workspace";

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

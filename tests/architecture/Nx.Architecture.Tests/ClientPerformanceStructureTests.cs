// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.IO;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// Locks the client hot-path performance shapes (folded query hoisting, expiry index, skip-unchanged upserts).
/// File-based on purpose: the architecture project does not reference the UI projects.
/// </summary>
public sealed class ClientPerformanceStructureTests
{
    [Fact]
    public void ConversationSidebarFilter_FoldsQueryOnce()
    {
        string source = Read("ui/Nx.UI.ViewModels/Workspace/ConversationSidebarFilter.cs");

        Assert.Contains("VietnameseTextFolder.Fold(searchQuery)", source, System.StringComparison.Ordinal);
        Assert.Contains("ContainsPrefolded(", source, System.StringComparison.Ordinal);
        Assert.DoesNotContain("ContainsFolded(", source, System.StringComparison.Ordinal);
    }

    [Fact]
    public void ViewModels_NeverFoldTheQueryPerCandidate()
    {
        string root = System.IO.Path.Combine(RepositoryLayout.Root, "ui", "Nx.UI.ViewModels");
        foreach (string file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            string relative = System.IO.Path.GetRelativePath(root, file);
            if (relative.StartsWith("obj", System.StringComparison.Ordinal) || relative.StartsWith("bin", System.StringComparison.Ordinal))
            {
                continue;
            }

            Assert.DoesNotContain("ContainsFolded(", File.ReadAllText(file), System.StringComparison.Ordinal);
        }
    }

    [Fact]
    public void FoldedQuery_IsTheSingleDefinitionOfContainsFolded()
    {
        Assert.Contains("FoldedQuery.Create(", Read("ui/Nx.UI.Core/Text/VietnameseTextFolder.cs"), System.StringComparison.Ordinal);
        Assert.Contains("public readonly struct FoldedQuery", Read("ui/Nx.UI.Core/Text/FoldedQuery.cs"), System.StringComparison.Ordinal);
    }

    [Fact]
    public void JoinedGroups_SortsOnPrecomputedKeys()
    {
        string source = Read("ui/Nx.UI.ViewModels/Workspace/JoinedGroupsViewModel.cs");

        Assert.Contains("FoldedQuery.Create(", source, System.StringComparison.Ordinal);
        Assert.DoesNotContain("Fold(a.", source, System.StringComparison.Ordinal);
        Assert.DoesNotContain("Fold(b.", source, System.StringComparison.Ordinal);
        Assert.Equal(1, CountOccurrences(source, "VietnameseTextFolder.Fold("));
    }

    private static int CountOccurrences(string text, string needle)
    {
        int count = 0;
        int index = 0;
        while ((index = text.IndexOf(needle, index, System.StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }

        return count;
    }

    [Fact]
    public void LocalStoreSchema_DeclaresExpiryIndexAsForwardStep()
    {
        string source = Read("ui/Nx.UI.Storage/LocalStore/LocalStoreSchema.cs");

        Assert.Contains("ix_messages_expiry", source, System.StringComparison.Ordinal);
        Assert.Contains("V2", source, System.StringComparison.Ordinal);
        int v1Start = source.IndexOf("public const string V1", System.StringComparison.Ordinal);
        int v1End = source.IndexOf("\"\"\";", v1Start, System.StringComparison.Ordinal);
        Assert.True(v1Start >= 0 && v1End > v1Start);
        Assert.DoesNotContain("ix_messages_expiry", source[v1Start..v1End], System.StringComparison.Ordinal);
    }

    [Fact]
    public void LocalStore_RoomAndMessageUpserts_SkipUnchangedRows()
    {
        string source = Read("ui/Nx.UI.Storage/LocalStore/SqliteLocalWorkspaceStore.cs");

        Assert.Contains("ON CONFLICT(room_id) DO UPDATE", source, System.StringComparison.Ordinal);
        Assert.Contains("WHERE rooms.sort_key <> excluded.sort_key", source, System.StringComparison.Ordinal);
        Assert.Contains("excluded.payload <> messages.payload", source, System.StringComparison.Ordinal);
        Assert.DoesNotContain("INSERT OR REPLACE INTO rooms", source, System.StringComparison.Ordinal);
    }

    [Fact]
    public void ConversationList_ReconcilesInPlace_NeverResets()
    {
        string sidebar = Read("ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.Sidebar.cs");
        string list = Read("ui/Nx.UI.ViewModels/Collections/ObservableRangeList.cs");

        Assert.Contains("Conversations.SynchronizeTo(", sidebar, System.StringComparison.Ordinal);
        Assert.Contains("HasSameImmutableShape(", sidebar, System.StringComparison.Ordinal);
        Assert.DoesNotContain("Conversations.ReplaceAll(", sidebar, System.StringComparison.Ordinal);
        Assert.DoesNotContain("sameSequence", sidebar, System.StringComparison.Ordinal);
        Assert.Contains("public void SynchronizeTo(", list, System.StringComparison.Ordinal);
    }

    [Fact]
    public void ConversationListItemViewModel_ChannelBadgeMappingIsSingleSource()
    {
        string source = Read("ui/Nx.UI.ViewModels/Workspace/ConversationListItemViewModel.cs");

        int first = source.IndexOf("ChannelPresentationTable.For(", System.StringComparison.Ordinal);
        Assert.True(first >= 0);
        Assert.Equal(-1, source.IndexOf("ChannelPresentationTable.For(", first + 1, System.StringComparison.Ordinal));
        Assert.DoesNotContain("\"Z\"", source, System.StringComparison.Ordinal);
        Assert.DoesNotContain("\"M\"", source, System.StringComparison.Ordinal);
    }

    private static string Read(string relativePath) =>
        File.ReadAllText(Path.Combine(RepositoryLayout.Root, relativePath));
}

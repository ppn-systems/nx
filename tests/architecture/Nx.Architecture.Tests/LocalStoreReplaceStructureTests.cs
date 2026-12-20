// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// Locks the diff-based member and label replace shapes of the local workspace store.
/// File-based on purpose: the architecture project does not reference the UI projects.
/// </summary>
public sealed class LocalStoreReplaceStructureTests
{
    private const string StorePath = "ui/Nx.UI.Storage/LocalStore/SqliteLocalWorkspaceStore.cs";

    [Fact]
    public void ReplaceMembersAsync_UpsertsOnlyChangedRows()
    {
        string body = Body(Read(StorePath), "public Task ReplaceMembersAsync(");

        Assert.Contains("ON CONFLICT(room_id, member_id) DO UPDATE", body, StringComparison.Ordinal);
        Assert.Contains("members.payload <> excluded.payload", body, StringComparison.Ordinal);
        Assert.Contains("members.ordinal <> excluded.ordinal", body, StringComparison.Ordinal);
        Assert.DoesNotContain("INSERT OR REPLACE", body, StringComparison.Ordinal);
        Assert.DoesNotContain("DELETE FROM members WHERE room_id = $room\"", body, StringComparison.Ordinal);
    }

    [Fact]
    public void ReplaceLabelsAsync_UpsertsOnlyChangedRows()
    {
        string body = Body(Read(StorePath), "public Task ReplaceLabelsAsync(");

        Assert.Contains("ON CONFLICT(label_id) DO UPDATE", body, StringComparison.Ordinal);
        Assert.Contains("labels.payload <> excluded.payload", body, StringComparison.Ordinal);
        Assert.Contains("labels.ordinal <> excluded.ordinal", body, StringComparison.Ordinal);
        Assert.DoesNotContain("INSERT OR REPLACE", body, StringComparison.Ordinal);
        Assert.DoesNotContain("DELETE FROM labels\"", body, StringComparison.Ordinal);
    }

    [Fact]
    public void LocalStore_NeverUsesInsertOrReplaceForReplicatedLists()
    {
        string source = Read(StorePath);

        Assert.DoesNotContain("INSERT OR REPLACE INTO rooms", source, StringComparison.Ordinal);
        Assert.DoesNotContain("INSERT OR REPLACE INTO members", source, StringComparison.Ordinal);
        Assert.DoesNotContain("INSERT OR REPLACE INTO labels", source, StringComparison.Ordinal);
    }

    [Fact]
    public void LocalStoreSchema_IsUnchangedByThisPass()
    {
        string source = Read("ui/Nx.UI.Storage/LocalStore/LocalStoreSchema.cs");

        Assert.Contains("CurrentVersion = 2", source, StringComparison.Ordinal);
    }

    [Fact]
    public void ReplaceMembersAndLabels_CollapseDuplicateIds_InBothStores()
    {
        foreach (string path in new[] { StorePath, "ui/Nx.UI.Storage/LocalStore/InMemoryLocalWorkspaceStore.cs" })
        {
            string source = Read(path);
            Assert.Contains("LastOccurrenceWins.Collapse(", Body(source, "public Task ReplaceMembersAsync("), StringComparison.Ordinal);
            Assert.Contains("LastOccurrenceWins.Collapse(", Body(source, "public Task ReplaceLabelsAsync("), StringComparison.Ordinal);
        }

        Assert.Contains("internal static class LastOccurrenceWins", Read("ui/Nx.UI.Storage/LocalStore/LastOccurrenceWins.cs"), StringComparison.Ordinal);
    }

    private static string Body(string source, string startMarker)
    {
        int start = source.IndexOf(startMarker, StringComparison.Ordinal);
        Assert.True(start >= 0, startMarker);
        int end = source.IndexOf("/// <inheritdoc />", start, StringComparison.Ordinal);
        Assert.True(end > start);
        return source[start..end];
    }

    private static string Read(string relativePath) =>
        File.ReadAllText(Path.Combine(RepositoryLayout.Root, relativePath));
}

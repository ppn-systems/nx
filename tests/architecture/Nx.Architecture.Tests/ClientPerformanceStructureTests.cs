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

    private static string Read(string relativePath) =>
        File.ReadAllText(Path.Combine(RepositoryLayout.Root, relativePath));
}

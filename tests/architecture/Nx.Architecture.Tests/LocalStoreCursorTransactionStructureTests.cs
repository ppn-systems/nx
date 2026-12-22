// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// Keeps the room sync on the one atomic store member, and the local stores free of any database delete.
/// File-based on purpose: the architecture project does not reference the UI projects.
/// </summary>
public sealed class LocalStoreCursorTransactionStructureTests
{
    private const string StorePath = "ui/Nx.UI.Storage/LocalStore/SqliteLocalWorkspaceStore.cs";

    [Fact]
    public void RoomSync_UsesTheAtomicStoreMember()
    {
        string source = Read("app/Nx.Shell/Services/RoomSyncSessionService.cs");
        int start = source.IndexOf("public async Task<IReadOnlyList<ChatMessageItem>> LoadMessagesAsync(", StringComparison.Ordinal);
        Assert.True(start >= 0);
        int end = source.IndexOf("/// <summary>", start, StringComparison.Ordinal);
        Assert.True(end > start);
        string body = source[start..end];

        Assert.Contains("ApplyRoomSyncAsync(", body, StringComparison.Ordinal);
        Assert.Contains("GetHighestModSeqAsync(", body, StringComparison.Ordinal);
        Assert.DoesNotContain("SetHighestModSeqAsync(", body, StringComparison.Ordinal);
        Assert.DoesNotContain("UpsertMessagesAsync(", body, StringComparison.Ordinal);
        Assert.DoesNotContain("ReplaceRoomMessagesAsync(", body, StringComparison.Ordinal);
    }

    [Fact]
    public void StoreClasses_NeverDeleteTheDatabase_SoLogoutKeepsLocalData()
    {
        foreach (string path in new[] { StorePath, "ui/Nx.UI.Storage/LocalStore/InMemoryLocalWorkspaceStore.cs" })
        {
            string source = Read(path);
            Assert.DoesNotContain("File.Delete(", source, StringComparison.Ordinal);
            Assert.DoesNotContain("Directory.Delete(", source, StringComparison.Ordinal);
            Assert.DoesNotContain("DeleteDatabase", source, StringComparison.Ordinal);
        }
    }

    private static string Read(string relativePath) =>
        File.ReadAllText(Path.Combine(RepositoryLayout.Root, relativePath));
}

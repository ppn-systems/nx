// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// Locks the atomic push-persist shape: one store member, one SQLite transaction on the worker.
/// File-based on purpose: the architecture project does not reference the UI projects.
/// </summary>
public sealed partial class LocalStoreCursorTransactionStructureTests
{
    private static readonly string[] s_roots = ["ui", "app"];

    private const string StorePath = "ui/Nx.UI.Storage/LocalStore/SqliteLocalWorkspaceStore.cs";
    private const string LocalCachePath = "app/Nx.Shell/Services/SocketWorkspaceSession.LocalCache.cs";

    [Fact]
    public void PushPersist_UsesTheAtomicStoreMember()
    {
        string source = Read(LocalCachePath);
        int start = source.IndexOf("private async Task PersistPushCoreAsync(", StringComparison.Ordinal);
        Assert.True(start >= 0);
        string body = source[start..];

        Assert.Contains("UpsertPushedMessageAsync(", body, StringComparison.Ordinal);
        Assert.DoesNotContain("GetHighestModSeqAsync(", body, StringComparison.Ordinal);
        Assert.DoesNotContain("SetHighestModSeqAsync(", body, StringComparison.Ordinal);
        Assert.DoesNotContain("UpsertMessagesAsync(", body, StringComparison.Ordinal);
    }

    [Fact]
    public void SqliteStore_UpsertPushedMessage_IsOneTransactionOnTheWorker()
    {
        string source = Read(StorePath);
        int start = source.IndexOf("public Task<bool> UpsertPushedMessageAsync(", StringComparison.Ordinal);
        Assert.True(start >= 0);
        int end = source.IndexOf("/// <inheritdoc />", start, StringComparison.Ordinal);
        Assert.True(end > start);
        string body = source[start..end];

        Assert.Equal(1, Regex.Count(body, Regex.Escape("BeginAsync(")));
        Assert.Equal(1, Regex.Count(body, Regex.Escape("CommitAsync(")));
        Assert.Contains("UpsertMessagesCoreAsync(", body, StringComparison.Ordinal);
        Assert.Contains("room_sync_state", body, StringComparison.Ordinal);
        Assert.DoesNotContain("this.UpsertMessagesAsync(", body, StringComparison.Ordinal);
        Assert.DoesNotContain("this.GetHighestModSeqAsync(", body, StringComparison.Ordinal);
        Assert.DoesNotContain("this.SetHighestModSeqAsync(", body, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryProductionStore_ImplementsTheAtomicMember()
    {
        Regex implementer = StoreImplementer();
        string[] files = [.. s_roots
            .SelectMany(dir => Directory.EnumerateFiles(Path.Combine(RepositoryLayout.Root, dir), "*.cs", SearchOption.AllDirectories))
            .Where(static f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(f => implementer.IsMatch(File.ReadAllText(f)))];

        Assert.Contains(files, static f => f.EndsWith("SqliteLocalWorkspaceStore.cs", StringComparison.Ordinal));
        Assert.Contains(files, static f => f.EndsWith("InMemoryLocalWorkspaceStore.cs", StringComparison.Ordinal));
        foreach (string file in files)
        {
            string text = File.ReadAllText(file);
            Assert.Contains("Task<bool> UpsertPushedMessageAsync(", text, StringComparison.Ordinal);
            Assert.Contains("Task ApplyRoomSyncAsync(", text, StringComparison.Ordinal);
        }
    }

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
    public void SqliteStore_ApplyRoomSync_IsOneTransactionOnTheWorker()
    {
        string source = Read(StorePath);
        int start = source.IndexOf("public Task ApplyRoomSyncAsync(", StringComparison.Ordinal);
        Assert.True(start >= 0);
        int end = source.IndexOf("/// <inheritdoc />", start, StringComparison.Ordinal);
        Assert.True(end > start);
        string body = source[start..end];

        Assert.Equal(1, Regex.Count(body, Regex.Escape("BeginAsync(")));
        Assert.Equal(1, Regex.Count(body, Regex.Escape("CommitAsync(")));
        Assert.Contains("UpsertMessagesCoreAsync(", body, StringComparison.Ordinal);
        Assert.Contains("room_sync_state", body, StringComparison.Ordinal);
        Assert.DoesNotContain("this.UpsertMessagesAsync(", body, StringComparison.Ordinal);
        Assert.DoesNotContain("this.ReplaceRoomMessagesAsync(", body, StringComparison.Ordinal);
        Assert.DoesNotContain("this.GetHighestModSeqAsync(", body, StringComparison.Ordinal);
        Assert.DoesNotContain("this.SetHighestModSeqAsync(", body, StringComparison.Ordinal);
    }

    [Fact]
    public void ILocalWorkspaceStore_HasNoMemberWithABody()
    {
        string source = Read("ui/Nx.UI.Core/Abstractions/ILocalWorkspaceStore.cs");

        Assert.Contains("Task ApplyRoomSyncAsync(", source, StringComparison.Ordinal);
        Assert.DoesNotMatch(MemberWithBody(), source);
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

    [Fact]
    public void LocalStoreSchema_StillVersion2()
        => Assert.Contains("CurrentVersion = 2", Read("ui/Nx.UI.Storage/LocalStore/LocalStoreSchema.cs"), StringComparison.Ordinal);

    [GeneratedRegex(@"\)\s*(=>|\{)", RegexOptions.CultureInvariant)]
    private static partial Regex MemberWithBody();

    [GeneratedRegex(@"class\s+\w+\s*:[^{;(]*\bILocalWorkspaceStore\b", RegexOptions.CultureInvariant)]
    private static partial Regex StoreImplementer();

    private static string Read(string relativePath) =>
        File.ReadAllText(Path.Combine(RepositoryLayout.Root, relativePath));
}

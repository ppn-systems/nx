// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// Locks the shell session hot-path shapes: concurrent profile media, allocation-free cached names, pure sync cursor policy.
/// File-based on purpose: the architecture project does not reference the app projects.
/// </summary>
public sealed class ClientSyncHotPathStructureTests
{
    [Fact]
    public void ProfileMediaDownload_StartsBothTransfersBeforeAwaiting()
    {
        string body = Slice(Read("app/Nx.Shell/Services/WorkspaceObjectTransferService.cs"), "DownloadProfileMediaAsync(");

        Assert.Contains("Task.WhenAll(", body, StringComparison.Ordinal);
        Assert.DoesNotContain("await this.DownloadBytesAsync(", body, StringComparison.Ordinal);
    }

    [Fact]
    public void CachedNames_NeverAllocatesAnEmptyMap()
    {
        string source = Read("app/Nx.Shell/Services/MemberDirectoryService.cs");
        string body = Slice(source, "CachedNames()");

        Assert.Contains("s_noNames", body, StringComparison.Ordinal);
        Assert.DoesNotContain("new Dictionary", body, StringComparison.Ordinal);
        Assert.Contains("FrozenDictionary<Guid, string>.Empty", source, StringComparison.Ordinal);
    }

    [Fact]
    public void ConversationSyncCursor_IsPureAndOwnsTheRule()
    {
        string cursor = Read("app/Nx.Shell/Services/ConversationSyncCursor.cs");
        foreach (string forbidden in new[] { "async ", "await ", "ISocketSession", "ILocalWorkspaceStore", "TimeProvider", "Task" })
        {
            Assert.DoesNotContain(forbidden, cursor, StringComparison.Ordinal);
        }

        string service = Read("app/Nx.Shell/Services/OmnichannelRoomSessionService.cs");
        Assert.Contains("ConversationSyncCursor.Start(", service, StringComparison.Ordinal);
        Assert.Contains("ConversationSyncCursor.Advance(", service, StringComparison.Ordinal);
        Assert.Contains("ConversationSyncCursor.HasNextPage(", service, StringComparison.Ordinal);
        Assert.DoesNotContain("Math.Max(0, room.LastSeq", service, StringComparison.Ordinal);
    }

    [Fact]
    public void ConversationSync_ReadsTheHighestSeqWithoutLoadingMessages()
    {
        string service = Slice(Read("app/Nx.Shell/Services/OmnichannelRoomSessionService.cs"), "LoadMessagesAsync(Guid roomId, CancellationToken ct)");
        int loop = service.IndexOf("for (int page", StringComparison.Ordinal);
        Assert.True(loop > 0);
        string beforeLoop = service[..loop];
        Assert.Contains("GetHighestRoomSeqAsync(", beforeLoop, StringComparison.Ordinal);
        Assert.DoesNotContain("store.LoadMessagesAsync(", beforeLoop, StringComparison.Ordinal);

        string cursor = Read("app/Nx.Shell/Services/ConversationSyncCursor.cs");
        Assert.Contains("long? highestCachedSeq", cursor, StringComparison.Ordinal);
        Assert.DoesNotContain("ChatMessageItem", cursor, StringComparison.Ordinal);
        Assert.DoesNotContain("IReadOnlyList", cursor, StringComparison.Ordinal);

        Assert.Contains("Task<long?> GetHighestRoomSeqAsync(", Read("ui/Nx.UI.Core/Abstractions/ILocalWorkspaceStore.cs"), StringComparison.Ordinal);

        string sqlite = Slice(Read("ui/Nx.UI.Storage/LocalStore/SqliteLocalWorkspaceStore.cs"), "GetHighestRoomSeqAsync(");
        Assert.Contains("ORDER BY room_seq DESC LIMIT 1", sqlite, StringComparison.Ordinal);
        Assert.DoesNotContain("payload", sqlite, StringComparison.Ordinal);
        Assert.DoesNotContain("Deserialize", sqlite, StringComparison.Ordinal);
    }

    // Returns the text from the method declaration (the occurrence followed by a newline-opened body) to the next member.
    private static string Slice(string source, string signature)
    {
        int start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, signature);
        int end = source.IndexOf("\n    }\n", start, StringComparison.Ordinal);
        Assert.True(end > start, signature);
        return source[start..end];
    }

    private static string Read(string relative)
        => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative.Replace('/', Path.DirectorySeparatorChar))).ReplaceLineEndings("\n");
}

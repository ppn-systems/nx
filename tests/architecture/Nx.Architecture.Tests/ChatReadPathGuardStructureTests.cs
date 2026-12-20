// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Pins that the chat read path (room sync, history, typing, read states) resolves access only through the shared guard.</summary>
public sealed class ChatReadPathGuardStructureTests
{
    private static string ChatSource(string file)
        => File.ReadAllText(Path.Combine(RepositoryLayout.Root, "server", "Nx.Application", "Chat", file));

    [Fact]
    public void RoomSyncService_DoesNotRunTheGuardSequenceItself()
        => AssertNoInlineSequence(ChatSource("RoomSyncService.cs"));

    [Fact]
    public void RoomPresenceService_DoesNotRunTheGuardSequenceItself()
        => AssertNoInlineSequence(ChatSource("RoomPresenceService.cs"));

    [Fact]
    public void RoomPresenceService_HasNoPrivateAuthorizeMethod()
        => Assert.DoesNotContain("AuthorizeAsync(", ChatSource("RoomPresenceService.cs"), StringComparison.Ordinal);

    [Fact]
    public void ReadPathServices_ResolveAccessThroughTheSharedGuard()
    {
        string sync = ChatSource("RoomSyncService.cs");
        Assert.Contains("RequireRoomMemberAsync(", sync, StringComparison.Ordinal);
        Assert.Contains("RequireActiveCallerAsync(", sync, StringComparison.Ordinal);

        Assert.Contains("RequireRoomMemberAsync(", ChatSource("RoomPresenceService.cs"), StringComparison.Ordinal);
    }

    private static void AssertNoInlineSequence(string source)
    {
        Assert.DoesNotContain("GetRoomAsync(", source, StringComparison.Ordinal);
        Assert.DoesNotContain("GetRoomMemberAsync(", source, StringComparison.Ordinal);
        Assert.DoesNotContain("GetActiveCallerAsync(", source, StringComparison.Ordinal);
        Assert.DoesNotContain("ResolveNonMemberStatus(", source, StringComparison.Ordinal);
    }
}

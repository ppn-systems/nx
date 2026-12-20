// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Pins that the chat read path (room sync, history, typing, read states) and the membership and invitation mutation paths (join, add members, leave, send and respond to room invitation) resolve access only through the shared guard.</summary>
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

    [Fact]
    public void RoomMembershipService_DoesNotRunTheGuardSequenceItself()
    {
        string source = ChatSource("RoomMembershipService.cs");
        Assert.DoesNotContain("GetActiveCallerAsync(", source, StringComparison.Ordinal);
        Assert.DoesNotContain("GetRoomMemberAsync(", source, StringComparison.Ordinal);
        Assert.DoesNotContain("ResolveNonMemberStatus(", source, StringComparison.Ordinal);
        Assert.Equal(1, Count(source, "GetRoomAsync("));
    }

    [Fact]
    public void RoomInvitationService_DoesNotRunTheGuardSequenceItself()
    {
        string source = ChatSource("RoomInvitationService.cs");
        Assert.DoesNotContain("GetActiveCallerAsync(", source, StringComparison.Ordinal);
        Assert.DoesNotContain("GetRoomAsync(", source, StringComparison.Ordinal);
        Assert.DoesNotContain("IsActiveCallerAsync(", source, StringComparison.Ordinal);
        Assert.Equal(1, Count(source, "GetRoomMemberAsync("));
    }

    [Fact]
    public void MutationServices_ResolveAccessThroughTheSharedGuard()
    {
        string membership = ChatSource("RoomMembershipService.cs");
        Assert.Contains("RequireActiveCallerAsync(", membership, StringComparison.Ordinal);
        Assert.Contains("RequireRoomActorAsync(", membership, StringComparison.Ordinal);
        Assert.Contains("RequireRoomMemberAsync(", membership, StringComparison.Ordinal);

        string invitation = ChatSource("RoomInvitationService.cs");
        Assert.Contains("RequireRoomActorAsync(", invitation, StringComparison.Ordinal);
        Assert.Contains("RequireActiveCallerAsync(", invitation, StringComparison.Ordinal);
    }

    private static int Count(string source, string needle)
    {
        int count = 0;
        int index = 0;
        while ((index = source.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }

        return count;
    }

    private static void AssertNoInlineSequence(string source)
    {
        Assert.DoesNotContain("GetRoomAsync(", source, StringComparison.Ordinal);
        Assert.DoesNotContain("GetRoomMemberAsync(", source, StringComparison.Ordinal);
        Assert.DoesNotContain("GetActiveCallerAsync(", source, StringComparison.Ordinal);
        Assert.DoesNotContain("ResolveNonMemberStatus(", source, StringComparison.Ordinal);
    }
}

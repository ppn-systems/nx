// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Pins that room moderation resolves the caller, room, and membership only through the shared guard.</summary>
public sealed class RoomModerationGuardStructureTests
{
    private static string ChatSource(string file)
        => File.ReadAllText(Path.Combine(RepositoryLayout.Root, "server", "Nx.Application", "Chat", file));

    [Fact]
    public void RoomModerationService_DoesNotRunTheGuardSequenceItself()
    {
        string source = ChatSource("RoomModerationService.cs");

        Assert.DoesNotContain("RequireActiveCallerAsync(", source, StringComparison.Ordinal);
        Assert.DoesNotContain("GetRoomAsync(", source, StringComparison.Ordinal);
        string[] memberLookups = [.. source.Split('\n').Where(l => l.Contains("GetRoomMemberAsync(", StringComparison.Ordinal))];
        Assert.NotEmpty(memberLookups);
        Assert.All(memberLookups, l => Assert.Contains("targetMemberId", l, StringComparison.Ordinal));
    }

    [Fact]
    public void RoomModerationService_ResolvesTheActorThroughTheSharedGuard()
    {
        string source = ChatSource("RoomModerationService.cs");

        Assert.Contains("CallerRoomAccessGuard", source, StringComparison.Ordinal);
        Assert.Contains("RequireRoomActorAsync(", source, StringComparison.Ordinal);
        Assert.Contains("RequireRoomMemberAsync(", source, StringComparison.Ordinal);
    }

    [Fact]
    public void CallerRoomAccessGuard_LoadsRoomAndMembershipInOneStatementInOnePlace()
    {
        string source = ChatSource("CallerRoomAccessGuard.cs");

        Assert.Equal(1, Count(source, "GetRoomWithMembershipAsync("));
        Assert.Equal(0, Count(source, "GetRoomAsync("));
        Assert.Equal(0, Count(source, "GetRoomMemberAsync("));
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
}

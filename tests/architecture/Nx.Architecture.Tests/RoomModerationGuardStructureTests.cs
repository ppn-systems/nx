// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Pins that room moderation does not repeat the shared guard's caller and room lookups.</summary>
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
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using Nx.Contracts.Identity.Audit;
using Xunit;

namespace Nx.Contracts.Tests.Chat;

public sealed class ChatOverseeContractTests
{
    [Fact]
    public void AuditAction_OverseeValues_AreUniqueAndAfterChannelAccountTokenUpdated()
    {
        byte listed = (byte)AuditAction.ChatOverseeRoomsListed;
        byte read = (byte)AuditAction.ChatOverseeRoomRead;
        byte floor = (byte)AuditAction.ChannelAccountTokenUpdated;

        Assert.NotEqual(listed, read);
        Assert.True(listed > floor);
        Assert.True(read > floor);

        foreach (AuditAction other in Enum.GetValues<AuditAction>()
                     .Where(static a => a is not AuditAction.ChatOverseeRoomsListed and not AuditAction.ChatOverseeRoomRead))
        {
            Assert.NotEqual(listed, (byte)other);
            Assert.NotEqual(read, (byte)other);
        }

        Assert.Equal(1, Enum.GetValues<AuditTargetKind>().Count(static k => k == AuditTargetKind.Room));
    }
}

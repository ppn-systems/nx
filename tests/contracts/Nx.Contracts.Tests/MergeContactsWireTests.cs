// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Common.Wire;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Omnichannel.Contacts.C2S;
using Xunit;

namespace Nx.Contracts.Tests;

/// <summary>Wire guards for <c>MergeContacts</c> (opcode, round trip, protocol version, audit value).</summary>
public sealed class MergeContactsWireTests
{
    [Fact]
    public void RoundTrip_PreservesTargetAndSources()
    {
        Guid target = Guid.Parse("01930000-0000-7000-8000-0000000000c1");
        Guid[] sources =
        [
            Guid.Parse("01930000-0000-7000-8000-0000000000c2"),
            Guid.Parse("01930000-0000-7000-8000-0000000000c3"),
            Guid.Parse("01930000-0000-7000-8000-0000000000c4"),
        ];

        using MergeContacts packet = new() { TargetContactId = target, SourceContactIds = sources };
        using MergeContacts copy = MergeContacts.Deserialize(packet.Serialize());
        Assert.Equal(target, copy.TargetContactId);
        Assert.Equal(sources, copy.SourceContactIds);

        using MergeContacts empty = new() { TargetContactId = target };
        using MergeContacts emptyCopy = MergeContacts.Deserialize(empty.Serialize());
        Assert.Equal(target, emptyCopy.TargetContactId);
        Assert.Empty(emptyCopy.SourceContactIds);
    }

    [Fact]
    public void StaticOpCode_Is0x4058_AndProtocolVersionUnchanged()
    {
        Assert.Equal((ushort)0x4058, MergeContacts.StaticOpCode);
        Assert.Equal((ushort)1, WireProtocol.Version);
    }

    [Fact]
    public void AuditAction_ContactsMerged_Is27()
        => Assert.Equal((short)27, (short)AuditAction.ContactsMerged);
}

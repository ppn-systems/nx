// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Units.C2S;
using Xunit;

namespace Nx.Contracts.Tests;

public sealed class OrganizationUnitContractTests
{
    [Fact]
    public void AuditAction_OrganizationUnitValues_AreUniqueAndAfterChannelAccountTokenUpdated()
    {
        AuditAction[] unitActions =
        [
            AuditAction.OrganizationUnitCreated,
            AuditAction.OrganizationUnitUpdated,
            AuditAction.OrganizationUnitDeleted,
            AuditAction.OrganizationUnitMembersChanged,
        ];

        Assert.Equal(unitActions.Length, unitActions.Distinct().Count());
        foreach (AuditAction action in unitActions)
        {
            Assert.True((byte)action > (byte)AuditAction.ChannelAccountTokenUpdated);
            Assert.Equal(1, Enum.GetValues<AuditAction>().Count(a => (byte)a == (byte)action));
        }

        Assert.True((byte)AuditTargetKind.OrganizationUnit > (byte)AuditTargetKind.ChannelAccount);
    }

    [Fact]
    public void SetOrganizationUnitMembers_Validate_AcceptsExactlyMaxAndEmpty_RejectsMaxPlusOne_AndNull()
    {
        using SetOrganizationUnitMembers empty = new() { UnitId = Guid.NewGuid(), MemberIds = [] };
        using SetOrganizationUnitMembers atMax = new() { UnitId = Guid.NewGuid(), MemberIds = new Guid[SetOrganizationUnitMembers.MaxMemberIds] };
        using SetOrganizationUnitMembers over = new() { UnitId = Guid.NewGuid(), MemberIds = new Guid[SetOrganizationUnitMembers.MaxMemberIds + 1] };
        using SetOrganizationUnitMembers nullIds = new() { UnitId = Guid.NewGuid(), MemberIds = null! };

        Assert.True(empty.Validate(out string? emptyReason));
        Assert.Null(emptyReason);
        Assert.True(atMax.Validate(out string? maxReason));
        Assert.Null(maxReason);
        Assert.False(over.Validate(out string? overReason));
        Assert.False(string.IsNullOrEmpty(overReason));
        Assert.False(nullIds.Validate(out string? nullReason));
        Assert.False(string.IsNullOrEmpty(nullReason));
    }

    [Fact]
    public void SetOrganizationUnitMembers_Serialize_Deserialize_5001Ids_RoundTripsThenValidateFails()
    {
        Guid[] ids = [.. Enumerable.Range(0, SetOrganizationUnitMembers.MaxMemberIds + 1).Select(_ => Guid.NewGuid())];
        using SetOrganizationUnitMembers packet = new() { UnitId = Guid.NewGuid(), MemberIds = ids };

        byte[] bytes = packet.Serialize();
        using SetOrganizationUnitMembers copy = SetOrganizationUnitMembers.Deserialize(bytes);

        Assert.True(bytes.Length < 100_000);
        Assert.Equal(ids, copy.MemberIds);
        Assert.False(copy.Validate(out string? reason));
        Assert.False(string.IsNullOrEmpty(reason));
    }

    [Fact]
    public void RoomSummaryWire_ManagedUnitKind_DefaultsToNone()
        => Assert.Equal(OrganizationUnitKind.None, new RoomSummaryWire().ManagedUnitKind);
}

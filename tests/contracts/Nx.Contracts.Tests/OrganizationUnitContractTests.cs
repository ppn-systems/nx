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
    public void SetOrganizationUnitMembers_Validate_AcceptsExactlyMaxInBothListsTogether_RejectsOneAbove_AndNull()
    {
        const int Max = SetOrganizationUnitMembers.MaxChangedMemberIds;
        (Guid[] Add, Guid[] Remove, bool Valid)[] cases =
        [
            ([], [], true),
            (new Guid[Max], [], true),
            ([], new Guid[Max], true),
            (new Guid[Max - 1], new Guid[1], true),
            (new Guid[Max + 1], [], false),
            ([], new Guid[Max + 1], false),
            (new Guid[Max], new Guid[1], false),
            (null!, [], false),
            ([], null!, false),
        ];

        foreach ((Guid[] add, Guid[] remove, bool valid) in cases)
        {
            using SetOrganizationUnitMembers packet = new() { UnitId = Guid.NewGuid(), AddMemberIds = add, RemoveMemberIds = remove };

            Assert.Equal(valid, packet.Validate(out string? reason));
            Assert.Equal(valid, reason is null);
        }
    }

    [Fact]
    public void SetOrganizationUnitMembers_Serialize_Deserialize_5001Ids_RoundTripsThenValidateFails()
    {
        Guid[] add = [.. Enumerable.Range(0, SetOrganizationUnitMembers.MaxChangedMemberIds).Select(_ => Guid.NewGuid())];
        Guid[] remove = [Guid.NewGuid()];
        using SetOrganizationUnitMembers packet = new() { UnitId = Guid.NewGuid(), AddMemberIds = add, RemoveMemberIds = remove };

        byte[] bytes = packet.Serialize();
        using SetOrganizationUnitMembers copy = SetOrganizationUnitMembers.Deserialize(bytes);

        Assert.True(bytes.Length < 100_000);
        Assert.Equal(add, copy.AddMemberIds);
        Assert.Equal(remove, copy.RemoveMemberIds);
        Assert.False(copy.Validate(out string? reason));
        Assert.False(string.IsNullOrEmpty(reason));
    }

    [Fact]
    public void RoomSummaryWire_ManagedUnitKind_DefaultsToNone()
        => Assert.Equal(OrganizationUnitKind.None, new RoomSummaryWire().ManagedUnitKind);
}

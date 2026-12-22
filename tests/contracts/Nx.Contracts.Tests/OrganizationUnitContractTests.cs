// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Units;
using Nx.Contracts.Identity.Units.C2S;
using Nx.Contracts.Identity.Units.S2C;
using Xunit;

namespace Nx.Contracts.Tests;

public sealed class OrganizationUnitContractTests
{
    private static readonly ushort[] s_requestCodes =
    [
        IdentityOpCode.ListOrganizationUnits,
        IdentityOpCode.UpsertOrganizationUnit,
        IdentityOpCode.DeleteOrganizationUnit,
        IdentityOpCode.ListOrganizationUnitMembers,
        IdentityOpCode.SetOrganizationUnitMembers,
    ];

    private static readonly ushort[] s_replyCodes =
    [
        IdentityOpCode.ListOrganizationUnitsReply,
        IdentityOpCode.UpsertOrganizationUnitReply,
        IdentityOpCode.ListOrganizationUnitMembersReply,
        IdentityOpCode.SetOrganizationUnitMembersReply,
    ];

    [Fact]
    public void OrganizationUnitOpCodes_AreEvenRequestOddReply_InIdentityBand()
    {
        foreach (ushort code in s_requestCodes)
        {
            Assert.Equal(0, code % 2);
            Assert.InRange(code, (ushort)0x1000, (ushort)0x13FF);
        }

        foreach (ushort code in s_replyCodes)
        {
            Assert.Equal(1, code % 2);
            Assert.InRange(code, (ushort)0x1000, (ushort)0x13FF);
        }

        Assert.Equal(IdentityOpCode.ListOrganizationUnits + 1, IdentityOpCode.ListOrganizationUnitsReply);
        Assert.Equal(IdentityOpCode.UpsertOrganizationUnit + 1, IdentityOpCode.UpsertOrganizationUnitReply);
        Assert.Equal(IdentityOpCode.ListOrganizationUnitMembers + 1, IdentityOpCode.ListOrganizationUnitMembersReply);
        Assert.Equal(IdentityOpCode.SetOrganizationUnitMembers + 1, IdentityOpCode.SetOrganizationUnitMembersReply);
    }

    [Fact]
    public void OrganizationUnitOpCodes_AreUniqueAcrossAllOpCodeClasses()
    {
        List<ushort> all = [];
        foreach (Assembly assembly in ContractReflection.LoadContractAssemblies())
        {
            foreach (Type type in assembly.GetTypes().Where(static t => t.IsAbstract && t.IsSealed && t.Name.EndsWith("OpCode", StringComparison.Ordinal)))
            {
                foreach (FieldInfo field in type.GetFields(BindingFlags.Public | BindingFlags.Static))
                {
                    if (field.IsLiteral && field.FieldType == typeof(ushort))
                    {
                        all.Add((ushort)field.GetValue(null)!);
                    }
                }
            }
        }

        foreach (ushort code in s_requestCodes.Concat(s_replyCodes))
        {
            Assert.Equal(1, all.Count(c => c == code));
        }
    }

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
    public void OrganizationUnitReplies_RoundTrip()
    {
        Guid unitId = Guid.NewGuid();
        Guid roomId = Guid.NewGuid();

        using ListOrganizationUnitsReply list = new()
        {
            Status = OpStatus.Ok,
            Units = [new OrganizationUnitWire { UnitId = unitId, Kind = OrganizationUnitKind.Campus, Name = "Co so 1", RoomId = roomId, MemberCount = 7 }],
        };
        using ListOrganizationUnitsReply listCopy = ListOrganizationUnitsReply.Deserialize(list.Serialize());
        _ = Assert.Single(listCopy.Units);
        Assert.Equal(unitId, listCopy.Units[0].UnitId);
        Assert.Equal(OrganizationUnitKind.Campus, listCopy.Units[0].Kind);
        Assert.Equal("Co so 1", listCopy.Units[0].Name);
        Assert.Equal(roomId, listCopy.Units[0].RoomId);
        Assert.Equal(7, listCopy.Units[0].MemberCount);

        using UpsertOrganizationUnitReply upsert = new() { Status = OpStatus.Ok, UnitId = unitId, RoomId = roomId };
        using UpsertOrganizationUnitReply upsertCopy = UpsertOrganizationUnitReply.Deserialize(upsert.Serialize());
        Assert.Equal(unitId, upsertCopy.UnitId);
        Assert.Equal(roomId, upsertCopy.RoomId);

        using ListOrganizationUnitMembersReply members = new() { Status = OpStatus.Ok, MemberIds = [unitId, roomId] };
        using ListOrganizationUnitMembersReply membersCopy = ListOrganizationUnitMembersReply.Deserialize(members.Serialize());
        Assert.Equal([unitId, roomId], membersCopy.MemberIds);

        using SetOrganizationUnitMembersReply set = new() { Status = OpStatus.Ok, Added = 3, Removed = 1 };
        using SetOrganizationUnitMembersReply setCopy = SetOrganizationUnitMembersReply.Deserialize(set.Serialize());
        Assert.Equal(3, setCopy.Added);
        Assert.Equal(1, setCopy.Removed);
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

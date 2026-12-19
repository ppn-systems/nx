// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Nx.Contracts.Chat;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Contracts.Identity.C2S;
using Nx.Contracts.Identity.S2C;
using Xunit;

namespace Nx.Contracts.Tests;

public sealed class OrgUnitContractTests
{
    private static readonly ushort[] s_requestCodes =
    [
        IdentityOpCode.ListOrgUnits,
        IdentityOpCode.UpsertOrgUnit,
        IdentityOpCode.DeleteOrgUnit,
        IdentityOpCode.ListOrgUnitMembers,
        IdentityOpCode.SetOrgUnitMembers,
    ];

    private static readonly ushort[] s_replyCodes =
    [
        IdentityOpCode.ListOrgUnitsReply,
        IdentityOpCode.UpsertOrgUnitReply,
        IdentityOpCode.ListOrgUnitMembersReply,
        IdentityOpCode.SetOrgUnitMembersReply,
    ];

    [Fact]
    public void OrgUnitOpCodes_AreEvenRequestOddReply_InIdentityBand()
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

        Assert.Equal(IdentityOpCode.ListOrgUnits + 1, IdentityOpCode.ListOrgUnitsReply);
        Assert.Equal(IdentityOpCode.UpsertOrgUnit + 1, IdentityOpCode.UpsertOrgUnitReply);
        Assert.Equal(IdentityOpCode.ListOrgUnitMembers + 1, IdentityOpCode.ListOrgUnitMembersReply);
        Assert.Equal(IdentityOpCode.SetOrgUnitMembers + 1, IdentityOpCode.SetOrgUnitMembersReply);
    }

    [Fact]
    public void OrgUnitOpCodes_AreUniqueAcrossAllOpCodeClasses()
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
    public void AuditAction_OrgUnitValues_AreUniqueAndAfterChannelAccountTokenUpdated()
    {
        AuditAction[] unitActions =
        [
            AuditAction.OrgUnitCreated,
            AuditAction.OrgUnitUpdated,
            AuditAction.OrgUnitDeleted,
            AuditAction.OrgUnitMembersChanged,
        ];

        Assert.Equal(unitActions.Length, unitActions.Distinct().Count());
        foreach (AuditAction action in unitActions)
        {
            Assert.True((byte)action > (byte)AuditAction.ChannelAccountTokenUpdated);
            Assert.Equal(1, Enum.GetValues<AuditAction>().Count(a => (byte)a == (byte)action));
        }

        Assert.True((byte)AuditTargetKind.OrgUnit > (byte)AuditTargetKind.ChannelAccount);
    }

    [Fact]
    public void OrgUnitReplies_RoundTrip()
    {
        Guid unitId = Guid.NewGuid();
        Guid roomId = Guid.NewGuid();

        using ListOrgUnitsReply list = new()
        {
            Status = OpStatus.Ok,
            Units = [new OrgUnitWire { UnitId = unitId, Kind = OrgUnitKind.Campus, Name = "Co so 1", RoomId = roomId, MemberCount = 7 }],
        };
        using ListOrgUnitsReply listCopy = ListOrgUnitsReply.Deserialize(list.Serialize());
        _ = Assert.Single(listCopy.Units);
        Assert.Equal(unitId, listCopy.Units[0].UnitId);
        Assert.Equal(OrgUnitKind.Campus, listCopy.Units[0].Kind);
        Assert.Equal("Co so 1", listCopy.Units[0].Name);
        Assert.Equal(roomId, listCopy.Units[0].RoomId);
        Assert.Equal(7, listCopy.Units[0].MemberCount);

        using UpsertOrgUnitReply upsert = new() { Status = OpStatus.Ok, UnitId = unitId, RoomId = roomId };
        using UpsertOrgUnitReply upsertCopy = UpsertOrgUnitReply.Deserialize(upsert.Serialize());
        Assert.Equal(unitId, upsertCopy.UnitId);
        Assert.Equal(roomId, upsertCopy.RoomId);

        using ListOrgUnitMembersReply members = new() { Status = OpStatus.Ok, MemberIds = [unitId, roomId] };
        using ListOrgUnitMembersReply membersCopy = ListOrgUnitMembersReply.Deserialize(members.Serialize());
        Assert.Equal([unitId, roomId], membersCopy.MemberIds);

        using SetOrgUnitMembersReply set = new() { Status = OpStatus.Ok, Added = 3, Removed = 1 };
        using SetOrgUnitMembersReply setCopy = SetOrgUnitMembersReply.Deserialize(set.Serialize());
        Assert.Equal(3, setCopy.Added);
        Assert.Equal(1, setCopy.Removed);
    }

    [Fact]
    public void SetOrganizationUnitMembers_Validate_AcceptsExactlyMaxAndEmpty_RejectsMaxPlusOne_AndNull()
    {
        using SetOrgUnitMembers empty = new() { UnitId = Guid.NewGuid(), MemberIds = [] };
        using SetOrgUnitMembers atMax = new() { UnitId = Guid.NewGuid(), MemberIds = new Guid[SetOrgUnitMembers.MaxMemberIds] };
        using SetOrgUnitMembers over = new() { UnitId = Guid.NewGuid(), MemberIds = new Guid[SetOrgUnitMembers.MaxMemberIds + 1] };
        using SetOrgUnitMembers nullIds = new() { UnitId = Guid.NewGuid(), MemberIds = null! };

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
        Guid[] ids = [.. Enumerable.Range(0, SetOrgUnitMembers.MaxMemberIds + 1).Select(_ => Guid.NewGuid())];
        using SetOrgUnitMembers packet = new() { UnitId = Guid.NewGuid(), MemberIds = ids };

        byte[] bytes = packet.Serialize();
        using SetOrgUnitMembers copy = SetOrgUnitMembers.Deserialize(bytes);

        Assert.True(bytes.Length < 100_000);
        Assert.Equal(ids, copy.MemberIds);
        Assert.False(copy.Validate(out string? reason));
        Assert.False(string.IsNullOrEmpty(reason));
    }

    [Fact]
    public void RoomSummaryWire_ManagedUnitKind_DefaultsToNone()
        => Assert.Equal(OrgUnitKind.None, new RoomSummaryWire().ManagedUnitKind);
}

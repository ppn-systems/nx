// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Audit.C2S;
using Nx.Contracts.Identity.Audit.S2C;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Roles.C2S;
using Nx.Contracts.Identity.Members.C2S;
using Nx.Contracts.Identity.Units.C2S;
using Nx.Contracts.Identity.Members.S2C;
using Nx.Contracts.Identity.Sessions;
using Nx.Contracts.Identity.Sessions.C2S;
using Nx.Contracts.Identity.Sessions.S2C;
using Nx.Socket.Identity;
using Xunit;

namespace Nx.Socket.Tests;

public sealed class SocketSessionAdminTests
{
    [Fact]
    public void ListMembersForAdminAsync_SendsFieldsAndMapsReply()
    {
        Assert.Equal(IdentityOpCode.ListMembersForAdmin, ListMembersForAdmin.StaticOpCode);

        Guid id = Guid.CreateVersion7();
        using ListMembersForAdminReply reply = new()
        {
            Status = OpStatus.Ok,
            Members =
            [
                new AdminMemberWire
                {
                    MemberId = id,
                    DisplayName = "An",
                    Email = "an@acme.vn",
                    Status = MemberStatus.Disabled,
                    MustChangePassword = true,
                    RoleGrants = [new RoleGrantWire { Slug = "support", ExpiresAtUnixMs = 99 }],
                    LastSeenAtUnixMs = 11,
                    CreatedAtUnixMs = 7,
                    ActiveSessionCount = 2,
                },
            ],
        };
        using ListMembersForAdminReply copy = ListMembersForAdminReply.Deserialize(reply.Serialize());

        AdminMemberSnapshot[] mapped = MemberSocketClient.CopyAdminMembers(copy.Members);

        AdminMemberSnapshot row = Assert.Single(mapped);
        Assert.Equal(new AdminMemberSnapshot(id, "An", "an@acme.vn", MemberStatus.Disabled, true, row.RoleGrants, 11, 7, 2), row);
        Assert.Equal("support", Assert.Single(row.RoleSlugs));
        Assert.Equal(99, Assert.Single(row.RoleGrants).ExpiresAtUnixMs);
        Assert.Empty(MemberSocketClient.CopyAdminMembers(null));
    }

    [Fact]
    public void SetMemberRolesAsync_PacketCarriesTheEndDates_OfTheNewAndTheBaseRoles()
    {
        Guid id = Guid.CreateVersion7();
        using SetMemberRoles request = new();
        RoleSocketClient.PopulateSetMemberRoles(
            request,
            id,
            [new RoleGrantWire { Slug = "support", ExpiresAtUnixMs = 99 }, RoleGrantWire.Permanent("teacher")],
            [new RoleGrantWire { Slug = "support", ExpiresAtUnixMs = 99 }]);
        using SetMemberRoles copy = SetMemberRoles.Deserialize(request.Serialize());

        Assert.Equal(id, copy.TargetMemberId);
        Assert.Equal([("support", 99L), ("teacher", 0L)], Array.ConvertAll(copy.RoleGrants, static g => (g.Slug, g.ExpiresAtUnixMs)));
        Assert.Equal([("support", 99L)], Array.ConvertAll(copy.BaseGrants, static g => (g.Slug, g.ExpiresAtUnixMs)));
    }

    [Fact]
    public void SetMemberDisabledAsync_SendsFieldsAndMapsReply()
    {
        Guid id = Guid.CreateVersion7();
        using SetMemberDisabled request = new();
        MemberSocketClient.PopulateSetMemberDisabled(request, id, true);
        using SetMemberDisabled copy = SetMemberDisabled.Deserialize(request.Serialize());

        Assert.Equal(IdentityOpCode.SetMemberDisabled, SetMemberDisabled.StaticOpCode);
        Assert.Equal(id, copy.TargetMemberId);
        Assert.True(copy.Disabled);
    }

    [Fact]
    public void UpdateMemberByAdminAsync_SendsFieldsAndMapsReply()
    {
        Guid id = Guid.CreateVersion7();
        using UpdateMemberByAdmin request = new();
        MemberSocketClient.PopulateUpdateMemberByAdmin(request, id, "Nguyễn An", "an@acme.vn");
        using UpdateMemberByAdmin copy = UpdateMemberByAdmin.Deserialize(request.Serialize());

        Assert.Equal(IdentityOpCode.UpdateMemberByAdmin, UpdateMemberByAdmin.StaticOpCode);
        Assert.Equal(id, copy.TargetMemberId);
        Assert.Equal("Nguyễn An", copy.DisplayName);
        Assert.Equal("an@acme.vn", copy.Email);

        using UpdateMemberByAdmin empty = new();
        MemberSocketClient.PopulateUpdateMemberByAdmin(empty, id, null, null);
        Assert.Equal(string.Empty, empty.DisplayName);
        Assert.Equal(string.Empty, empty.Email);
    }

    [Fact]
    public void ChangeOrganizationUnitMembersAsync_SendsBothLists()
    {
        Guid unit = Guid.CreateVersion7();
        Guid added = Guid.CreateVersion7();
        Guid removed = Guid.CreateVersion7();
        using SetOrganizationUnitMembers request = new();
        OrganizationUnitSocketClient.PopulateSetOrganizationUnitMembers(request, unit, [added], [removed]);
        using SetOrganizationUnitMembers copy = SetOrganizationUnitMembers.Deserialize(request.Serialize());

        Assert.Equal(unit, copy.UnitId);
        Assert.Equal([added], copy.AddMemberIds);
        Assert.Equal([removed], copy.RemoveMemberIds);

        using SetOrganizationUnitMembers empty = new();
        OrganizationUnitSocketClient.PopulateSetOrganizationUnitMembers(empty, unit, null, null);
        Assert.Empty(empty.AddMemberIds);
        Assert.Empty(empty.RemoveMemberIds);
    }

    [Fact]
    public void ResetMemberPasswordAsync_SendsFieldsAndMapsReply()
    {
        Guid id = Guid.CreateVersion7();
        using ResetMemberPassword request = new();
        MemberSocketClient.PopulateResetMemberPassword(request, id, "New-Pass-123");
        using ResetMemberPassword copy = ResetMemberPassword.Deserialize(request.Serialize());

        Assert.Equal(IdentityOpCode.ResetMemberPassword, ResetMemberPassword.StaticOpCode);
        Assert.Equal(id, copy.TargetMemberId);
        Assert.Equal("New-Pass-123", copy.NewPassword);
    }

    [Fact]
    public void ListMemberDeviceSessionsAsync_SendsFieldsAndMapsReply()
    {
        Guid memberId = Guid.CreateVersion7();
        Guid sessionId = Guid.CreateVersion7();
        using ListMemberDeviceSessions request = new() { TargetMemberId = memberId };
        using ListMemberDeviceSessions requestCopy = ListMemberDeviceSessions.Deserialize(request.Serialize());
        Assert.Equal(memberId, requestCopy.TargetMemberId);
        Assert.Equal(IdentityOpCode.ListMemberDeviceSessions, ListMemberDeviceSessions.StaticOpCode);

        using ListMemberDeviceSessionsReply reply = new()
        {
            Status = OpStatus.Ok,
            Sessions = [new DeviceSessionWire { DeviceSessionId = sessionId, DeviceName = "Chrome", CreatedAtUnixMs = 5, LastSeenAtUnixMs = 9, IsCurrent = true }],
        };
        using ListMemberDeviceSessionsReply copy = ListMemberDeviceSessionsReply.Deserialize(reply.Serialize());

        DeviceSessionSnapshot[] mapped = DeviceSessionSocketClient.CopyDeviceSessions(copy.Sessions);

        Assert.Equal(new DeviceSessionSnapshot(sessionId, "Chrome", 5, 9, true), Assert.Single(mapped));
        Assert.Empty(DeviceSessionSocketClient.CopyDeviceSessions(null));
    }

    [Fact]
    public void ListAuditLogAsync_SendsFieldsAndMapsReply()
    {
        Guid actor = Guid.CreateVersion7();
        Guid target = Guid.CreateVersion7();
        Guid before = Guid.CreateVersion7();
        AuditLogFilter filter = new()
        {
            ActorMemberId = actor,
            Action = AuditAction.MemberDisabled,
            TargetMemberId = target,
            FromUnixMs = 100,
            ToUnixMs = 200,
            BeforeId = before,
            Limit = 50,
        };
        using ListAuditLog request = new();
        ComplianceSocketClient.PopulateListAuditLog(request, filter);
        using ListAuditLog requestCopy = ListAuditLog.Deserialize(request.Serialize());

        Assert.Equal(IdentityOpCode.ListAuditLog, ListAuditLog.StaticOpCode);
        Assert.Equal(actor, requestCopy.ActorMemberId);
        Assert.Equal(AuditAction.MemberDisabled, requestCopy.Action);
        Assert.Equal(target, requestCopy.TargetMemberId);
        Assert.Equal(100, requestCopy.FromUnixMs);
        Assert.Equal(200, requestCopy.ToUnixMs);
        Assert.Equal(before, requestCopy.BeforeId);
        Assert.Equal(50, requestCopy.Limit);

        Guid entryId = Guid.CreateVersion7();
        using ListAuditLogReply reply = new()
        {
            Status = OpStatus.Ok,
            HasMore = true,
            Entries =
            [
                new AuditEntryWire
                {
                    Id = entryId,
                    CreatedAtUnixMs = 42,
                    Action = AuditAction.MemberDisabled,
                    ActorMemberId = actor,
                    ActorDisplayName = "Owner",
                    TargetKind = AuditTargetKind.Member,
                    TargetId = target,
                    TargetMemberId = target,
                    TargetDisplayName = "An",
                    Detail = "{\"fields\":[\"email\"]}",
                },
            ],
        };
        using ListAuditLogReply replyCopy = ListAuditLogReply.Deserialize(reply.Serialize());

        AuditEntrySnapshot[] mapped = ComplianceSocketClient.CopyAuditEntries(replyCopy.Entries);

        AuditEntrySnapshot row = Assert.Single(mapped);
        Assert.Equal(
            new AuditEntrySnapshot(entryId, 42, AuditAction.MemberDisabled, actor, "Owner", AuditTargetKind.Member, target, target, "An", "{\"fields\":[\"email\"]}"),
            row);
        Assert.True(replyCopy.HasMore);
        Assert.Empty(ComplianceSocketClient.CopyAuditEntries(null));
    }
}

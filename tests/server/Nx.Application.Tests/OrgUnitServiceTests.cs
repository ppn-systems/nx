// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Threading;
using System;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Chat;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence.OrgUnits;
using Nx.Abstractions.Realtime;
using Nx.Application.Chat;
using Nx.Application.Identity;
using Nx.Contracts.Chat;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>Shared in-memory arrangement for the organization-unit service and managed-room tests.</summary>
internal sealed class OrgUnitHarness
{
    internal static readonly DateTimeOffset Start = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

    internal OrgUnitHarness()
    {
        this.Time = new FakeTimeProvider(Start);
        this.Identity = new InMemoryIdentityStore();
        this.Chat = new InMemoryChatStore(this.Time);
        this.Realtime = new RecordingOrgUnitRealtime();
        this.Units = new InMemoryOrgUnitStore(this.Chat, this.Identity);
        this.Service = new OrgUnitService(this.Units, this.Realtime, this.Realtime, this.Time, NullLogger.Instance);
        this.ChatService = ChatRoomServiceComposer.Create(this.Chat, this.Identity, this.Realtime, this.Time);
    }

    internal FakeTimeProvider Time { get; }

    internal InMemoryIdentityStore Identity { get; }

    internal InMemoryChatStore Chat { get; }

    internal RecordingOrgUnitRealtime Realtime { get; }

    internal InMemoryOrgUnitStore Units { get; }

    internal OrgUnitService Service { get; }

    internal ChatRoomService ChatService { get; }

    internal void SeedMember(OrganizationId orgId, MemberId memberId, string displayName, OrganizationRole role, MemberStatus status = MemberStatus.Active)
    {
        DateTimeOffset now = this.Time.GetUtcNow();
        this.Identity.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = orgId,
            Slug = $"slug-{orgId.Value:N}",
            Name = "Test Org",
            Status = OrganizationStatus.Active,
            CreatedAt = now,
        }).GetAwaiter().GetResult();
        this.Identity.EnsureSystemRolesSeededAsync(orgId, SystemRoleCatalog.CreateSystemRoles(orgId, now)).GetAwaiter().GetResult();
        string slug = SlugFor(role);
        IReadOnlyList<OrganizationRoleDefinition> roles = this.Identity.ListOrganizationRolesAsync(orgId).GetAwaiter().GetResult();
        RoleId roleId = roles.First(r => string.Equals(r.Slug, slug, StringComparison.Ordinal)).Id;
        this.Identity.CreateProvisionedMemberAsync(
            orgId,
            new MemberRecord
            {
                OrganizationId = orgId,
                Id = memberId,
                DisplayName = displayName,
                EmailNormalized = $"{memberId.Value:N}@nx.vn",
                Role = role,
                Status = status,
                PasswordHash = "test-hash",
                CreatedAt = now,
            },
            [new MemberRoleAssignment(roleId, null)],
            new AuditLogEntry
            {
                OrganizationId = orgId,
                Id = Guid.CreateVersion7(),
                ActorMemberId = memberId,
                TargetMemberId = memberId,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = now,
            }).GetAwaiter().GetResult();
    }

    internal static string SlugFor(OrganizationRole role) => role switch
    {
        OrganizationRole.Owner => SystemRoleCatalog.OwnerSlug,
        OrganizationRole.Admin => SystemRoleCatalog.AdminSlug,
        OrganizationRole.Guest => SystemRoleCatalog.GuestSlug,
        OrganizationRole.Member => SystemRoleCatalog.MemberSlug,
        _ => SystemRoleCatalog.MemberSlug,
    };

    internal static RequestContext ContextFor(OrganizationId orgId, MemberId memberId, OrganizationRole role, ulong key = 1)
        => ContextFor(orgId, memberId, role, key, [.. SystemRoleCatalog.CreateSystemRoles(orgId, Start).Where(r => string.Equals(r.Slug, SlugFor(role), StringComparison.Ordinal))]);

    internal static RequestContext ContextForSlug(OrganizationId orgId, MemberId memberId, string slug, ulong key = 1)
        => ContextFor(orgId, memberId, OrganizationRole.Member, key, [.. SystemRoleCatalog.CreateSystemRoles(orgId, Start).Where(r => string.Equals(r.Slug, slug, StringComparison.Ordinal))]);

    internal static RequestContext ContextWithPermissions(OrganizationId orgId, MemberId memberId, params string[] permissions)
        => ContextFor(
            orgId,
            memberId,
            OrganizationRole.Admin,
            1,
            [
                new OrganizationRoleDefinition
                {
                    Id = RoleId.NewVersion7(),
                    OrganizationId = orgId,
                    Slug = "custom-test",
                    DisplayName = "Custom",
                    Priority = 100,
                    AuthorityTier = PermissionLevel.GUEST,
                    Permissions = permissions,
                    CreatedAt = Start,
                },
            ]);

    private static RequestContext ContextFor(OrganizationId orgId, MemberId memberId, OrganizationRole role, ulong key, OrganizationRoleDefinition[] definitions)
        => new(
            orgId,
            memberId,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            role,
            OrganizationCapabilities.None,
            EffectivePermissionSet.FromDefinitions(definitions),
            1,
            key,
            CancellationToken.None);
}

/// <summary>Recording realtime publisher: room-list events and room-group joins/leaves.</summary>
internal sealed class RecordingOrgUnitRealtime : IRealtimePublisher
{
    private readonly Lock _gate = new();
    private readonly List<(OrganizationId Org, MemberId Member, RoomId Room, RoomListChangeKind Kind)> _events = [];
    private readonly List<(MemberId Member, RoomId Room)> _joins = [];
    private readonly List<(MemberId Member, RoomId Room)> _leaves = [];

    internal bool FailPublish { get; set; }

    internal IReadOnlyList<(OrganizationId Org, MemberId Member, RoomId Room, RoomListChangeKind Kind)> Events
    {
        get
        {
            lock (this._gate)
            {
                return [.. this._events];
            }
        }
    }

    internal IReadOnlyList<(MemberId Member, RoomId Room)> Joins
    {
        get
        {
            lock (this._gate)
            {
                return [.. this._joins];
            }
        }
    }

    internal IReadOnlyList<(MemberId Member, RoomId Room)> Leaves
    {
        get
        {
            lock (this._gate)
            {
                return [.. this._leaves];
            }
        }
    }

    public Task JoinAuthenticatedGroupsAsync(ulong connectionKey, OrganizationId organizationId, MemberId memberId, CancellationToken ct = default) => Task.CompletedTask;

    public Task JoinRoomGroupsAsync(ulong connectionKey, OrganizationId organizationId, IReadOnlyList<RoomId> roomIds, CancellationToken ct = default) => Task.CompletedTask;

    public Task AddMemberToRoomGroupAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, CancellationToken ct = default)
    {
        lock (this._gate)
        {
            this._joins.Add((memberId, roomId));
        }

        return Task.CompletedTask;
    }

    public Task RemoveMemberFromRoomGroupAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, CancellationToken ct = default)
    {
        lock (this._gate)
        {
            this._leaves.Add((memberId, roomId));
        }

        return Task.CompletedTask;
    }

    public Task PublishRoomMessageCreatedAsync(OrganizationId organizationId, MessageRecord message, ulong? excludeConnectionKey = null, CancellationToken ct = default) => Task.CompletedTask;

    /// <inheritdoc />
    public Task PublishRoomMessageChangedAsync(OrganizationId organizationId, MessageRecord message, RoomTimelineEventKind kind, ulong? excludeConnectionKey = null, CancellationToken ct = default) => Task.CompletedTask;

    public Task PublishRoomListChangedAsync(
        OrganizationId organizationId,
        MemberId memberId,
        RoomId roomId,
        RoomListChangeKind changeKind,
        long lastReadSeq = 0,
        int mentionCount = 0,
        int metadataVersion = 0,
        CancellationToken ct = default)
    {
        if (this.FailPublish)
        {
            throw new InvalidOperationException("push failed");
        }

        lock (this._gate)
        {
            this._events.Add((organizationId, memberId, roomId, changeKind));
        }

        return Task.CompletedTask;
    }

    public Task PublishConversationLabelsChangedAsync(OrganizationId organizationId, MemberId memberId, IReadOnlyList<ConversationLabelRecord> labels, ulong? excludeConnectionKey = null, CancellationToken ct = default) => Task.CompletedTask;

    public Task PublishContactsChangedAsync(OrganizationId organizationId, MemberId memberId, ContactsChangeKind changeKind, Guid subjectId, CancellationToken ct = default) => Task.CompletedTask;

    public Task DisconnectDeviceSessionAsync(OrganizationId organizationId, MemberId memberId, DeviceSessionId sessionId, SessionRevokeReason reason, CancellationToken ct = default) => Task.CompletedTask;

    public Task DisconnectMemberAsync(OrganizationId organizationId, MemberId memberId, SessionRevokeReason reason, CancellationToken ct = default) => Task.CompletedTask;

    public Task NotifyMemberPermissionsChangedAsync(OrganizationId organizationId, MemberId memberId, EffectivePermissionSet permissions, int permissionEpoch, CancellationToken ct = default) => Task.CompletedTask;
}

public sealed class OrgUnitPermissionTests
{
    [Fact]
    public void SystemRoles_OwnerAndAdminHoldUnitManage_AuditorAndMemberDoNot()
    {
        OrganizationId org = OrganizationId.NewVersion7();
        MemberId id = MemberId.NewVersion7();

        Assert.True(OrgUnitHarness.ContextForSlug(org, id, SystemRoleCatalog.OwnerSlug).Permissions.HasPermission(Permissions.OrganizationUnitManage));
        Assert.True(OrgUnitHarness.ContextForSlug(org, id, SystemRoleCatalog.AdminSlug).Permissions.HasPermission(Permissions.OrganizationUnitManage));
        Assert.False(OrgUnitHarness.ContextForSlug(org, id, SystemRoleCatalog.AuditorSlug).Permissions.HasPermission(Permissions.OrganizationUnitManage));
        Assert.False(OrgUnitHarness.ContextForSlug(org, id, SystemRoleCatalog.MemberSlug).Permissions.HasPermission(Permissions.OrganizationUnitManage));
        Assert.Contains(Permissions.OrganizationUnitManage, (IEnumerable<string>)Permissions.AllNodes);
    }

    [Fact]
    public void MemberUpdateOrDisable_DoesNotImplyUnitManage()
        => Assert.False(OrgUnitHarness
            .ContextWithPermissions(OrganizationId.NewVersion7(), MemberId.NewVersion7(), Permissions.OrganizationMemberUpdate, Permissions.OrganizationMemberDisable)
            .Permissions.HasPermission(Permissions.OrganizationUnitManage));
}

public sealed class OrgUnitServiceTests
{
    private readonly OrgUnitHarness _h = new();
    private readonly OrganizationId _orgA = OrganizationId.NewVersion7();
    private readonly OrganizationId _orgB = OrganizationId.NewVersion7();
    private readonly MemberId _admin = MemberId.NewVersion7();
    private readonly MemberId _a = MemberId.NewVersion7();
    private readonly MemberId _b = MemberId.NewVersion7();
    private readonly MemberId _c = MemberId.NewVersion7();
    private readonly MemberId _outsiderB = MemberId.NewVersion7();

    public OrgUnitServiceTests()
    {
        this._h.SeedMember(this._orgA, this._admin, "Admin", OrganizationRole.Admin);
        this._h.SeedMember(this._orgA, this._a, "A", OrganizationRole.Member);
        this._h.SeedMember(this._orgA, this._b, "B", OrganizationRole.Member);
        this._h.SeedMember(this._orgA, this._c, "C", OrganizationRole.Member);
        this._h.SeedMember(this._orgB, this._outsiderB, "Outsider B", OrganizationRole.Owner);
    }

    private RequestContext AdminCtx => OrgUnitHarness.ContextFor(this._orgA, this._admin, OrganizationRole.Admin);

    [Fact]
    public async Task AllFiveOperations_WithoutUnitManage_AreForbidden_AndWriteNoAudit()
    {
        (OpStatus _, Guid unitId, RoomId _) = await this._h.Service.UpsertUnitAsync(this.AdminCtx, Guid.Empty, OrgUnitKind.Class, "Lop 10A1").ConfigureAwait(true);
        int auditBefore = this._h.Units.AuditEntries.Count;

        RequestContext[] denied =
        [
            OrgUnitHarness.ContextFor(this._orgA, this._a, OrganizationRole.Member),
            OrgUnitHarness.ContextForSlug(this._orgA, this._a, SystemRoleCatalog.AuditorSlug),
            OrgUnitHarness.ContextWithPermissions(this._orgA, this._a, Permissions.OrganizationMemberUpdate, Permissions.OrganizationMemberDisable, Permissions.OrganizationMemberRead),
        ];

        foreach (RequestContext ctx in denied)
        {
            Assert.Equal(OpStatus.Forbidden, (await this._h.Service.ListUnitsAsync(ctx).ConfigureAwait(true)).Status);
            Assert.Equal(OpStatus.Forbidden, (await this._h.Service.UpsertUnitAsync(ctx, Guid.Empty, OrgUnitKind.Team, "Nope").ConfigureAwait(true)).Status);
            Assert.Equal(OpStatus.Forbidden, (await this._h.Service.UpsertUnitAsync(ctx, unitId, OrgUnitKind.Class, "Renamed").ConfigureAwait(true)).Status);
            Assert.Equal(OpStatus.Forbidden, await this._h.Service.DeleteUnitAsync(ctx, unitId).ConfigureAwait(true));
            Assert.Equal(OpStatus.Forbidden, (await this._h.Service.ListUnitMembersAsync(ctx, unitId).ConfigureAwait(true)).Status);
            Assert.Equal(OpStatus.Forbidden, (await this._h.Service.SetUnitMembersAsync(ctx, unitId, [this._a]).ConfigureAwait(true)).Status);
        }

        Assert.Equal(auditBefore, this._h.Units.AuditEntries.Count);
        Assert.Empty(this._h.Realtime.Events);

        // The explicit node granted through a role is what allows the call (owner holds it through the wildcard).
        RequestContext withNode = OrgUnitHarness.ContextWithPermissions(this._orgA, this._a, Permissions.OrganizationUnitManage);
        Assert.Equal(OpStatus.Ok, (await this._h.Service.ListUnitsAsync(withNode).ConfigureAwait(true)).Status);
        RequestContext owner = OrgUnitHarness.ContextFor(this._orgA, this._admin, OrganizationRole.Owner);
        Assert.Equal(OpStatus.Ok, (await this._h.Service.ListUnitsAsync(owner).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task Create_ReturnsIds_RoomIsManagedPrivateChannel_AndUnauthenticatedIsRejected()
    {
        (OpStatus status, Guid unitId, RoomId roomId) = await this._h.Service.UpsertUnitAsync(this.AdminCtx, Guid.Empty, OrgUnitKind.Class, "  Lop   10A1 ").ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.NotEqual(Guid.Empty, unitId);
        Assert.False(roomId.IsEmpty);
        RoomRecord? room = await this._h.Chat.GetRoomAsync(this._orgA, roomId).ConfigureAwait(true);
        Assert.NotNull(room);
        Assert.Equal(RoomKind.PrivateChannel, room.Kind);
        Assert.Equal("org_unit:class", room.ManagedSource);
        Assert.Equal("Lop 10A1", room.Name);
        Assert.Equal(0, room.MemberCount);

        Assert.Equal(OpStatus.Invalid, (await this._h.Service.UpsertUnitAsync(this.AdminCtx, Guid.Empty, OrgUnitKind.None, "x").ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await this._h.Service.UpsertUnitAsync(this.AdminCtx, Guid.Empty, OrgUnitKind.Team, "   ").ConfigureAwait(true)).Status);
        Assert.Equal(
            OpStatus.Unauthorized,
            (await this._h.Service.ListUnitsAsync(OrgUnitHarness.ContextFor(OrganizationId.Empty, MemberId.Empty, OrganizationRole.Admin)).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task DuplicateName_SameKind_IsConflict_DifferentKind_Allowed()
    {
        Assert.Equal(OpStatus.Ok, (await this._h.Service.UpsertUnitAsync(this.AdminCtx, Guid.Empty, OrgUnitKind.Team, "Sales").ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Conflict, (await this._h.Service.UpsertUnitAsync(this.AdminCtx, Guid.Empty, OrgUnitKind.Team, "SALES").ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, (await this._h.Service.UpsertUnitAsync(this.AdminCtx, Guid.Empty, OrgUnitKind.Campus, "Sales").ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task SetMembers_AddsThenIsIdempotentThenRemoves_WithPushesAndAuditOnlyOnChange()
    {
        (_, Guid unitId, RoomId roomId) = await this._h.Service.UpsertUnitAsync(this.AdminCtx, Guid.Empty, OrgUnitKind.Class, "10A1").ConfigureAwait(true);

        (OpStatus s1, int added1, int removed1) = await this._h.Service.SetUnitMembersAsync(this.AdminCtx, unitId, [this._a, this._b, this._c]).ConfigureAwait(true);
        Assert.Equal((OpStatus.Ok, 3, 0), (s1, added1, removed1));
        IReadOnlyList<RoomMemberRecord> roomMembers = await this._h.Chat.ListRoomMembersAsync(this._orgA, roomId).ConfigureAwait(true);
        Assert.Equal(3, roomMembers.Count);
        Assert.Equal(3, (await this._h.Chat.GetRoomAsync(this._orgA, roomId).ConfigureAwait(true))!.MemberCount);
        Assert.Equal(3, this._h.Realtime.Events.Count(e => e.Kind == RoomListChangeKind.Joined));
        Assert.Equal(3, this._h.Realtime.Joins.Count);
        int audit = this._h.Units.AuditEntries.Count(e => e.Action == AuditAction.OrgUnitMembersChanged);
        Assert.Equal(1, audit);

        int eventsBefore = this._h.Realtime.Events.Count;
        (OpStatus s2, int added2, int removed2) = await this._h.Service.SetUnitMembersAsync(this.AdminCtx, unitId, [this._c, this._b, this._a, this._a]).ConfigureAwait(true);
        Assert.Equal((OpStatus.Ok, 0, 0), (s2, added2, removed2));
        Assert.Equal(eventsBefore, this._h.Realtime.Events.Count);
        Assert.Equal(audit, this._h.Units.AuditEntries.Count(e => e.Action == AuditAction.OrgUnitMembersChanged));

        (OpStatus s3, int added3, int removed3) = await this._h.Service.SetUnitMembersAsync(this.AdminCtx, unitId, [this._a, this._b]).ConfigureAwait(true);
        Assert.Equal((OpStatus.Ok, 0, 1), (s3, added3, removed3));
        Assert.Null(await this._h.Chat.GetRoomMemberAsync(this._orgA, roomId, this._c).ConfigureAwait(true));
        Assert.Contains(this._h.Realtime.Events, e => e.Member == this._c && e.Kind == RoomListChangeKind.Left);
        Assert.Contains(this._h.Realtime.Leaves, l => l.Member == this._c && l.Room == roomId);

        (OpStatus listStatus, IReadOnlyList<MemberId> ids) = await this._h.Service.ListUnitMembersAsync(this.AdminCtx, unitId).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, listStatus);
        Assert.Equal(2, ids.Count);
    }

    [Fact]
    public async Task SetMembers_UnknownMember_AboveMax_OrOtherOrgMember_AreInvalid_AndChangeNothing()
    {
        (_, Guid unitId, RoomId roomId) = await this._h.Service.UpsertUnitAsync(this.AdminCtx, Guid.Empty, OrgUnitKind.Class, "10A1").ConfigureAwait(true);
        _ = await this._h.Service.SetUnitMembersAsync(this.AdminCtx, unitId, [this._a]).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, (await this._h.Service.SetUnitMembersAsync(this.AdminCtx, unitId, [this._a, MemberId.NewVersion7()]).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await this._h.Service.SetUnitMembersAsync(this.AdminCtx, unitId, [this._a, this._outsiderB]).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await this._h.Service.SetUnitMembersAsync(this.AdminCtx, unitId, [MemberId.Empty]).ConfigureAwait(true)).Status);

        MemberId[] tooMany = [.. Enumerable.Range(0, OrgUnitRules.MaxAssignedMembers + 1).Select(_ => MemberId.NewVersion7())];
        Assert.Equal(OpStatus.Invalid, (await this._h.Service.SetUnitMembersAsync(this.AdminCtx, unitId, tooMany).ConfigureAwait(true)).Status);

        _ = Assert.Single(await this._h.Chat.ListRoomMembersAsync(this._orgA, roomId).ConfigureAwait(true));
        Assert.Equal(1, this._h.Units.AuditEntries.Count(e => e.Action == AuditAction.OrgUnitMembersChanged));
    }

    [Fact]
    public async Task SetMembers_DisabledNotYetAssigned_IsInvalid_AlreadyAssignedDisabled_IsTolerated_InvitedIsAssignable()
    {
        MemberId disabledNew = MemberId.NewVersion7();
        MemberId invited = MemberId.NewVersion7();
        this._h.SeedMember(this._orgA, disabledNew, "Disabled New", OrganizationRole.Member);
        this._h.SeedMember(this._orgA, invited, "Invited", OrganizationRole.Member, MemberStatus.Invited);
        _ = await this._h.Identity.DisableMemberAsync(this._orgA, disabledNew, SessionRevokeReason.AccountDisabled, OrgUnitHarness.Start, new AuditLogEntry { OrganizationId = this._orgA, Id = Guid.CreateVersion7(), ActorMemberId = this._a, TargetMemberId = disabledNew, Action = AuditAction.MemberDisabled, CreatedAt = OrgUnitHarness.Start }).ConfigureAwait(true);
        (_, Guid unitId, _) = await this._h.Service.UpsertUnitAsync(this.AdminCtx, Guid.Empty, OrgUnitKind.Class, "10A2").ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, (await this._h.Service.SetUnitMembersAsync(this.AdminCtx, unitId, [this._a, disabledNew]).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, (await this._h.Service.SetUnitMembersAsync(this.AdminCtx, unitId, [this._a, invited]).ConfigureAwait(true)).Status);

        // Already assigned, then disabled later: a full-list resend still succeeds (tolerated), omitting it removes it.
        _ = await this._h.Identity.DisableMemberAsync(this._orgA, invited, SessionRevokeReason.AccountDisabled, OrgUnitHarness.Start, new AuditLogEntry { OrganizationId = this._orgA, Id = Guid.CreateVersion7(), ActorMemberId = this._a, TargetMemberId = invited, Action = AuditAction.MemberDisabled, CreatedAt = OrgUnitHarness.Start }).ConfigureAwait(true);
        (OpStatus resend, int added, int removed) = await this._h.Service.SetUnitMembersAsync(this.AdminCtx, unitId, [this._a, invited]).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, resend);
        Assert.Equal(0, added);
        Assert.Equal(0, removed);
        (OpStatus drop, _, int dropped) = await this._h.Service.SetUnitMembersAsync(this.AdminCtx, unitId, [this._a]).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, drop);
        Assert.Equal(1, dropped);
    }

    [Fact]
    public async Task RealtimeFailure_NeverFailsTheRequest()
    {
        (_, Guid unitId, _) = await this._h.Service.UpsertUnitAsync(this.AdminCtx, Guid.Empty, OrgUnitKind.Team, "Ops").ConfigureAwait(true);
        this._h.Realtime.FailPublish = true;

        (OpStatus status, int added, _) = await this._h.Service.SetUnitMembersAsync(this.AdminCtx, unitId, [this._a]).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal(1, added);
    }

    [Fact]
    public async Task Rename_UpdatesRoomName_PushesMetadataToMembers_AndSameNameIsNoOp()
    {
        (_, Guid unitId, RoomId roomId) = await this._h.Service.UpsertUnitAsync(this.AdminCtx, Guid.Empty, OrgUnitKind.Team, "Ops").ConfigureAwait(true);
        _ = await this._h.Service.SetUnitMembersAsync(this.AdminCtx, unitId, [this._a, this._b]).ConfigureAwait(true);
        int before = this._h.Realtime.Events.Count;

        (OpStatus renamed, _, _) = await this._h.Service.UpsertUnitAsync(this.AdminCtx, unitId, OrgUnitKind.Class, "Operations").ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, renamed);
        Assert.Equal("Operations", (await this._h.Chat.GetRoomAsync(this._orgA, roomId).ConfigureAwait(true))!.Name);
        Assert.Equal(2, this._h.Realtime.Events.Skip(before).Count(e => e.Kind == RoomListChangeKind.MetadataUpdated));

        int afterRename = this._h.Realtime.Events.Count;
        (OpStatus same, _, _) = await this._h.Service.UpsertUnitAsync(this.AdminCtx, unitId, OrgUnitKind.Team, "Operations").ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, same);
        Assert.Equal(afterRename, this._h.Realtime.Events.Count);
        Assert.Equal(1, this._h.Units.AuditEntries.Count(e => e.Action == AuditAction.OrgUnitUpdated));

        Assert.Equal(OpStatus.NotFound, (await this._h.Service.UpsertUnitAsync(this.AdminCtx, Guid.CreateVersion7(), OrgUnitKind.Team, "Ghost").ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task DeleteUnit_PushesRoomDeletedToEveryFormerMember_AfterCommit_AndSecondDeleteIsNotFound()
    {
        (_, Guid unitId, RoomId roomId) = await this._h.Service.UpsertUnitAsync(this.AdminCtx, Guid.Empty, OrgUnitKind.Class, "10A1").ConfigureAwait(true);
        _ = await this._h.Service.SetUnitMembersAsync(this.AdminCtx, unitId, [this._a, this._b, this._c]).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, await this._h.Service.DeleteUnitAsync(this.AdminCtx, unitId).ConfigureAwait(true));

        Assert.Equal(3, this._h.Realtime.Events.Count(e => e.Kind == RoomListChangeKind.RoomDeleted && e.Room == roomId));
        RoomRecord? room = await this._h.Chat.GetRoomAsync(this._orgA, roomId).ConfigureAwait(true);
        _ = Assert.NotNull(room?.ArchivedAt);
        Assert.Equal("org_unit:class", room.ManagedSource);
        Assert.Equal(3, (await this._h.Chat.ListRoomMembersAsync(this._orgA, roomId).ConfigureAwait(true)).Count);
        Assert.Empty((await this._h.Service.ListUnitsAsync(this.AdminCtx).ConfigureAwait(true)).Units);

        int audits = this._h.Units.AuditEntries.Count;
        Assert.Equal(OpStatus.NotFound, await this._h.Service.DeleteUnitAsync(this.AdminCtx, unitId).ConfigureAwait(true));
        Assert.Equal(audits, this._h.Units.AuditEntries.Count);
    }

    [Fact]
    public async Task DeleteUnit_WhenTheStoreTransactionFails_PublishesNothing()
    {
        OrgUnitHarness h = new();
        FailingDeleteStore failing = new(h.Units);
        OrgUnitService service = new(failing, h.Realtime, h.Realtime, h.Time, NullLogger.Instance);
        h.SeedMember(this._orgA, this._admin, "Admin", OrganizationRole.Admin);
        h.SeedMember(this._orgA, this._a, "A", OrganizationRole.Member);
        RequestContext ctx = OrgUnitHarness.ContextFor(this._orgA, this._admin, OrganizationRole.Admin);
        (_, Guid unitId, _) = await service.UpsertUnitAsync(ctx, Guid.Empty, OrgUnitKind.Class, "10A1").ConfigureAwait(true);
        _ = await service.SetUnitMembersAsync(ctx, unitId, [this._a]).ConfigureAwait(true);
        int before = h.Realtime.Events.Count;

        _ = await Assert.ThrowsAsync<InvalidOperationException>(() => service.DeleteUnitAsync(ctx, unitId)).ConfigureAwait(true);

        Assert.Equal(before, h.Realtime.Events.Count);
        Assert.DoesNotContain(h.Realtime.Events, e => e.Kind == RoomListChangeKind.RoomDeleted);
    }

    [Fact]
    public async Task RoomsOfOrgA_NeverAppearInOrgBSyncRooms()
    {
        (_, Guid unitId, RoomId roomId) = await this._h.Service.UpsertUnitAsync(this.AdminCtx, Guid.Empty, OrgUnitKind.Class, "10A1").ConfigureAwait(true);
        _ = await this._h.Service.SetUnitMembersAsync(this.AdminCtx, unitId, [this._a]).ConfigureAwait(true);

        SyncRoomsResult memberSync = await this._h.ChatService.SyncRoomsAsync(OrgUnitHarness.ContextFor(this._orgA, this._a, OrganizationRole.Member)).ConfigureAwait(true);
        Assert.Contains(memberSync.Rooms, r => r.RoomId == roomId);

        SyncRoomsResult orgBSync = await this._h.ChatService.SyncRoomsAsync(OrgUnitHarness.ContextFor(this._orgB, this._outsiderB, OrganizationRole.Owner)).ConfigureAwait(true);
        Assert.DoesNotContain(orgBSync.Rooms, r => r.RoomId == roomId);

        RequestContext orgBAdmin = OrgUnitHarness.ContextFor(this._orgB, this._outsiderB, OrganizationRole.Owner);
        Assert.Empty((await this._h.Service.ListUnitsAsync(orgBAdmin).ConfigureAwait(true)).Units);
        Assert.Equal(OpStatus.NotFound, (await this._h.Service.SetUnitMembersAsync(orgBAdmin, unitId, [this._outsiderB]).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, await this._h.Service.DeleteUnitAsync(orgBAdmin, unitId).ConfigureAwait(true));
    }

    private sealed class FailingDeleteStore : IOrgUnitStore
    {
        private readonly IOrgUnitStore _inner;

        internal FailingDeleteStore(IOrgUnitStore inner) => this._inner = inner;

        public Task<IReadOnlyList<OrgUnitRecord>> ListUnitsAsync(OrganizationId organizationId, CancellationToken ct = default) => this._inner.ListUnitsAsync(organizationId, ct);

        public Task<(OpStatus Status, IReadOnlyList<MemberId> MemberIds)> ListUnitMembersAsync(OrganizationId organizationId, Guid unitId, CancellationToken ct = default) => this._inner.ListUnitMembersAsync(organizationId, unitId, ct);

        public Task<OrgUnitMutationOutcome> CreateUnitAsync(OrganizationId organizationId, MemberId actorId, OrgUnitKind kind, string name, DateTimeOffset nowUtc, CancellationToken ct = default) => this._inner.CreateUnitAsync(organizationId, actorId, kind, name, nowUtc, ct);

        public Task<OrgUnitMutationOutcome> RenameUnitAsync(OrganizationId organizationId, MemberId actorId, Guid unitId, string name, DateTimeOffset nowUtc, CancellationToken ct = default) => this._inner.RenameUnitAsync(organizationId, actorId, unitId, name, nowUtc, ct);

        public Task<OrgUnitMutationOutcome> SetUnitMembersAsync(OrganizationId organizationId, MemberId actorId, Guid unitId, IReadOnlyList<MemberId> desiredMemberIds, DateTimeOffset nowUtc, CancellationToken ct = default) => this._inner.SetUnitMembersAsync(organizationId, actorId, unitId, desiredMemberIds, nowUtc, ct);

        public Task<OrgUnitMutationOutcome> DeleteUnitAsync(OrganizationId organizationId, MemberId actorId, Guid unitId, DateTimeOffset nowUtc, CancellationToken ct = default)
            => throw new InvalidOperationException("transaction failed");
    }
}

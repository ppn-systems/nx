// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using NSubstitute;
using Nx.Abstractions.Chat.Messages;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Abstractions.Persistence.OrganizationUnits;
using Nx.Abstractions.Realtime;
using Nx.Application.Identity.Organizations;
using Nx.Application.Tests.Chat;
using Nx.Application.Tests.Internal;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Chat.Board;
using Nx.Domain.Chat.Contacts;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Server.TestDoubles.Chat;
using Nx.Server.TestDoubles.Identity;
using Xunit;

namespace Nx.Application.Tests.Identity.Organizations;

/// <summary>Shared in-memory arrangement for the organization-unit service and managed-room tests.</summary>
internal sealed class OrganizationUnitHarness
{
    internal static readonly DateTimeOffset Start = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

    internal OrganizationUnitHarness()
    {
        this.Time = new FakeTimeProvider(Start);
        this.Identity = new InMemoryIdentityStore();
        this.Chat = new InMemoryChatStore(this.Time, this.Identity);
        this.Realtime = new RecordingOrganizationUnitRealtime();
        this.Units = new InMemoryOrganizationUnitStore(this.Chat, this.Identity);
        this.Service = new OrganizationUnitService(this.Units, this.Realtime, this.Realtime, this.Time, NullLogger.Instance, this.Chat);
        this.ChatService = ChatTestServicesFactory.Create(this.Chat, this.Identity, this.Realtime, this.Time);
    }

    internal FakeTimeProvider Time { get; }

    internal InMemoryIdentityStore Identity { get; }

    internal InMemoryChatStore Chat { get; }

    internal RecordingOrganizationUnitRealtime Realtime { get; }

    internal InMemoryOrganizationUnitStore Units { get; }

    internal OrganizationUnitService Service { get; }

    internal ChatTestServices ChatService { get; }

    internal void SeedMember(OrganizationId organizationId, MemberId memberId, string displayName, OrganizationRole role, MemberStatus status = MemberStatus.Active)
    {
        DateTimeOffset now = this.Time.GetUtcNow();
        this.Identity.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = organizationId,
            Slug = $"slug-{organizationId.Value:N}",
            Name = "Test Organization",
            Status = OrganizationStatus.Active,
            CreatedAt = now,
        }).GetAwaiter().GetResult();
        this.Identity.EnsureSystemRolesSeededAsync(organizationId, SystemRoleCatalog.CreateSystemRoles(organizationId, now)).GetAwaiter().GetResult();
        string slug = SlugFor(role);
        IReadOnlyList<OrganizationRoleDefinition> roles = this.Identity.ListOrganizationRolesAsync(organizationId).GetAwaiter().GetResult();
        RoleId roleId = roles.First(r => string.Equals(r.Slug, slug, StringComparison.Ordinal)).Id;
        this.Identity.CreateProvisionedMemberAsync(
            organizationId,
            new MemberRecord
            {
                OrganizationId = organizationId,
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
                OrganizationId = organizationId,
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

    internal static RequestContext ContextFor(OrganizationId organizationId, MemberId memberId, OrganizationRole role, ulong key = 1)
        => ContextFor(organizationId, memberId, role, key, [.. SystemRoleCatalog.CreateSystemRoles(organizationId, Start).Where(r => string.Equals(r.Slug, SlugFor(role), StringComparison.Ordinal))]);

    internal static RequestContext ContextForSlug(OrganizationId organizationId, MemberId memberId, string slug, ulong key = 1)
        => ContextFor(organizationId, memberId, OrganizationRole.Member, key, [.. SystemRoleCatalog.CreateSystemRoles(organizationId, Start).Where(r => string.Equals(r.Slug, slug, StringComparison.Ordinal))]);

    internal static RequestContext ContextWithPermissions(OrganizationId organizationId, MemberId memberId, params string[] permissions)
        => ContextFor(
            organizationId,
            memberId,
            OrganizationRole.Admin,
            1,
            [
                new OrganizationRoleDefinition
                {
                    Id = RoleId.NewVersion7(),
                    OrganizationId = organizationId,
                    Slug = "custom-test",
                    DisplayName = "Custom",
                    Priority = 100,
                    AuthorityTier = PermissionLevel.GUEST,
                    Permissions = permissions,
                    CreatedAt = Start,
                },
            ]);

    private static RequestContext ContextFor(OrganizationId organizationId, MemberId memberId, OrganizationRole role, ulong key, OrganizationRoleDefinition[] definitions)
        => new(
            organizationId,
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
internal sealed class RecordingOrganizationUnitRealtime : IRealtimePublisher
{
    public Task PublishRoomMembersChangedAsync(OrganizationId organizationId, RoomId roomId, ulong? excludeConnectionKey = null, CancellationToken ct = default)
        => Task.CompletedTask;

    public Task PublishPollChangedAsync(OrganizationId organizationId, RoomId roomId, MessageId messageId, PollRecord poll, MessageHiddenMembers hiddenFrom, CancellationToken ct = default)
        => Task.CompletedTask;

    public Task PublishOwnPollVoteAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, MessageId messageId, PollRecord poll, ulong excludeConnectionKey, CancellationToken ct = default)
        => Task.CompletedTask;

    public IRoomGroupWatch WatchMemberRooms(OrganizationId organizationId, MemberId memberId) => NoRoomGroupWatch.Instance;

    private readonly Lock _gate = new();
    private readonly List<(OrganizationId Organization, MemberId Member, RoomId Room, RoomListChangeKind Kind)> _events = [];
    private readonly List<(MemberId Member, RoomId Room)> _joins = [];
    private readonly List<(MemberId Member, RoomId Room)> _leaves = [];

    internal bool FailPublish { get; set; }

    /// <summary>Runs after each room-list event: what happens to the request while the fan-out is under way.</summary>
    internal Action? OnRoomListChanged { get; set; }

    internal IReadOnlyList<(OrganizationId Organization, MemberId Member, RoomId Room, RoomListChangeKind Kind)> Events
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

    /// <summary>Runs as a member is joined to a room group: what commits at the same moment.</summary>
    internal Func<MemberId, Task>? OnJoin { get; set; }

    public async Task AddMemberToRoomGroupAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, CancellationToken ct = default)
    {
        if (this.OnJoin is { } onJoin)
        {
            await onJoin(memberId).ConfigureAwait(false);
        }

        lock (this._gate)
        {
            this._joins.Add((memberId, roomId));
        }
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
    public Task PublishRoomMessageChangedAsync(OrganizationId organizationId, MessageRecord message, MessageHiddenMembers hiddenFrom, RoomTimelineEventKind kind, ulong? excludeConnectionKey = null, CancellationToken ct = default) => Task.CompletedTask;

    public Task PublishRoomListChangedAsync(
        OrganizationId organizationId,
        MemberId memberId,
        RoomId roomId,
        RoomListChangeKind changeKind,
        long lastReadSeq = 0,
        int mentionCount = 0,
        CancellationToken ct = default)
    {
        if (this.FailPublish)
        {
            throw new InvalidOperationException("push failed");
        }

        ct.ThrowIfCancellationRequested();

        lock (this._gate)
        {
            this._events.Add((organizationId, memberId, roomId, changeKind));
        }

        this.OnRoomListChanged?.Invoke();

        return Task.CompletedTask;
    }

    public Task PublishConversationLabelsChangedAsync(OrganizationId organizationId, MemberId memberId, IReadOnlyList<ConversationLabelRecord> labels, ulong? excludeConnectionKey = null, CancellationToken ct = default) => Task.CompletedTask;

    public Task PublishContactsChangedAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default) => Task.CompletedTask;

    public Task DisconnectDeviceSessionAsync(OrganizationId organizationId, MemberId memberId, DeviceSessionId sessionId, SessionRevokeReason reason, CancellationToken ct = default) => Task.CompletedTask;

    public Task DisconnectMemberAsync(OrganizationId organizationId, MemberId memberId, SessionRevokeReason reason, CancellationToken ct = default) => Task.CompletedTask;

    public Task NotifyMemberPermissionsChangedAsync(OrganizationId organizationId, MemberId memberId, EffectivePermissionSet permissions, int permissionEpoch, CancellationToken ct = default) => Task.CompletedTask;
}

public sealed class OrganizationUnitPermissionTests
{
    [Fact]
    public void SystemRoles_OwnerAndAdminHoldUnitManage_AuditorAndMemberDoNot()
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        MemberId id = MemberId.NewVersion7();

        Assert.True(OrganizationUnitHarness.ContextForSlug(organization, id, SystemRoleCatalog.OwnerSlug).Permissions.HasPermission(Permissions.OrganizationUnitManage));
        Assert.True(OrganizationUnitHarness.ContextForSlug(organization, id, SystemRoleCatalog.AdminSlug).Permissions.HasPermission(Permissions.OrganizationUnitManage));
        Assert.False(OrganizationUnitHarness.ContextForSlug(organization, id, SystemRoleCatalog.AuditorSlug).Permissions.HasPermission(Permissions.OrganizationUnitManage));
        Assert.False(OrganizationUnitHarness.ContextForSlug(organization, id, SystemRoleCatalog.MemberSlug).Permissions.HasPermission(Permissions.OrganizationUnitManage));
        Assert.Contains(Permissions.OrganizationUnitManage, (IEnumerable<string>)Permissions.AllNodes);
    }

    [Fact]
    public void MemberUpdateOrDisable_DoesNotImplyUnitManage()
        => Assert.False(OrganizationUnitHarness
            .ContextWithPermissions(OrganizationId.NewVersion7(), MemberId.NewVersion7(), Permissions.OrganizationMemberUpdate, Permissions.OrganizationMemberDisable)
            .Permissions.HasPermission(Permissions.OrganizationUnitManage));
}

public sealed class OrganizationUnitServiceTests
{
    private readonly OrganizationUnitHarness _h = new();
    private readonly OrganizationId _organizationA = OrganizationId.NewVersion7();
    private readonly OrganizationId _organizationB = OrganizationId.NewVersion7();
    private readonly MemberId _admin = MemberId.NewVersion7();
    private readonly MemberId _a = MemberId.NewVersion7();
    private readonly MemberId _b = MemberId.NewVersion7();
    private readonly MemberId _c = MemberId.NewVersion7();
    private readonly MemberId _outsiderB = MemberId.NewVersion7();

    public OrganizationUnitServiceTests()
    {
        this._h.SeedMember(this._organizationA, this._admin, "Admin", OrganizationRole.Admin);
        this._h.SeedMember(this._organizationA, this._a, "A", OrganizationRole.Member);
        this._h.SeedMember(this._organizationA, this._b, "B", OrganizationRole.Member);
        this._h.SeedMember(this._organizationA, this._c, "C", OrganizationRole.Member);
        this._h.SeedMember(this._organizationB, this._outsiderB, "Outsider B", OrganizationRole.Owner);
    }

    private RequestContext AdminCtx => OrganizationUnitHarness.ContextFor(this._organizationA, this._admin, OrganizationRole.Admin);

    [Fact]
    public async Task DeleteUnit_TellsTheMembers_WhenTheCallerStoppedWaitingAfterTheWrite()
    {
        (OpStatus _, Guid unitId, RoomId _) = await this._h.Service.UpsertUnitAsync(this.AdminCtx, Guid.Empty, OrganizationUnitKind.Team, "Sales").ConfigureAwait(true);
        _ = await this._h.Service.ChangeUnitMembersAsync(this.AdminCtx, unitId, [this._a], []).ConfigureAwait(true);
        using LeavingCaller caller = new();
        OrganizationUnitService service = new(
            caller.Bind<IOrganizationUnitStore>(this._h.Units, "DeleteUnitAsync"),
            caller.Bind<IChatRealtimeNotifier>(this._h.Realtime),
            caller.Bind<IConnectionGroupMembership>(this._h.Realtime),
            this._h.Time,
            NullLogger.Instance,
            caller.Bind<IRoomStore>(this._h.Chat));

        Assert.Equal(OpStatus.Ok, await service.DeleteUnitAsync(this.AdminCtx, unitId, caller.Token).ConfigureAwait(true));

        Assert.True(caller.Left);
        Assert.Contains("RemoveMemberFromRoomGroupAsync", caller.Reached);
        Assert.Contains("PublishRoomListChangedAsync", caller.Reached);
    }

    [Fact]
    public async Task AllFiveOperations_WithoutUnitManage_AreForbidden_AndWriteNoAudit()
    {
        (OpStatus _, Guid unitId, RoomId _) = await this._h.Service.UpsertUnitAsync(this.AdminCtx, Guid.Empty, OrganizationUnitKind.Class, "Lop 10A1").ConfigureAwait(true);
        int auditBefore = this._h.Units.AuditEntries.Count;

        RequestContext[] denied =
        [
            OrganizationUnitHarness.ContextFor(this._organizationA, this._a, OrganizationRole.Member),
            OrganizationUnitHarness.ContextForSlug(this._organizationA, this._a, SystemRoleCatalog.AuditorSlug),
            OrganizationUnitHarness.ContextWithPermissions(this._organizationA, this._a, Permissions.OrganizationMemberUpdate, Permissions.OrganizationMemberDisable, Permissions.OrganizationMemberRead),
        ];

        foreach (RequestContext ctx in denied)
        {
            Assert.Equal(OpStatus.Forbidden, (await this._h.Service.ListUnitsAsync(ctx).ConfigureAwait(true)).Status);
            Assert.Equal(OpStatus.Forbidden, (await this._h.Service.UpsertUnitAsync(ctx, Guid.Empty, OrganizationUnitKind.Team, "Nope").ConfigureAwait(true)).Status);
            Assert.Equal(OpStatus.Forbidden, (await this._h.Service.UpsertUnitAsync(ctx, unitId, OrganizationUnitKind.Class, "Renamed").ConfigureAwait(true)).Status);
            Assert.Equal(OpStatus.Forbidden, await this._h.Service.DeleteUnitAsync(ctx, unitId).ConfigureAwait(true));
            Assert.Equal(OpStatus.Forbidden, (await this._h.Service.ListUnitMembersAsync(ctx, unitId).ConfigureAwait(true)).Status);
            Assert.Equal(OpStatus.Forbidden, (await this._h.Service.ChangeUnitMembersAsync(ctx, unitId, [this._a], []).ConfigureAwait(true)).Status);
        }

        Assert.Equal(auditBefore, this._h.Units.AuditEntries.Count);
        Assert.Empty(this._h.Realtime.Events);

        // The explicit node granted through a role is what allows the call (owner holds it through the wildcard).
        RequestContext withNode = OrganizationUnitHarness.ContextWithPermissions(this._organizationA, this._a, Permissions.OrganizationUnitManage);
        Assert.Equal(OpStatus.Ok, (await this._h.Service.ListUnitsAsync(withNode).ConfigureAwait(true)).Status);
        RequestContext owner = OrganizationUnitHarness.ContextFor(this._organizationA, this._admin, OrganizationRole.Owner);
        Assert.Equal(OpStatus.Ok, (await this._h.Service.ListUnitsAsync(owner).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task Create_ReturnsIds_RoomIsManagedPrivateChannel_AndUnauthenticatedIsRejected()
    {
        (OpStatus status, Guid unitId, RoomId roomId) = await this._h.Service.UpsertUnitAsync(this.AdminCtx, Guid.Empty, OrganizationUnitKind.Class, "  Lop   10A1 ").ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.NotEqual(Guid.Empty, unitId);
        Assert.False(roomId.IsEmpty);
        RoomRecord? room = await this._h.Chat.GetRoomAsync(this._organizationA, roomId).ConfigureAwait(true);
        Assert.NotNull(room);
        Assert.Equal(RoomKind.PrivateChannel, room.Kind);
        Assert.Equal("organization_unit:class", room.ManagedSource);
        Assert.Equal("Lop 10A1", room.Name);
        Assert.Equal(0, room.MemberCount);

        Assert.Equal(OpStatus.Invalid, (await this._h.Service.UpsertUnitAsync(this.AdminCtx, Guid.Empty, OrganizationUnitKind.None, "x").ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await this._h.Service.UpsertUnitAsync(this.AdminCtx, Guid.Empty, OrganizationUnitKind.Team, "   ").ConfigureAwait(true)).Status);
        Assert.Equal(
            OpStatus.Unauthorized,
            (await this._h.Service.ListUnitsAsync(OrganizationUnitHarness.ContextFor(OrganizationId.Empty, MemberId.Empty, OrganizationRole.Admin)).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task DuplicateName_SameKind_IsConflict_DifferentKind_Allowed()
    {
        Assert.Equal(OpStatus.Ok, (await this._h.Service.UpsertUnitAsync(this.AdminCtx, Guid.Empty, OrganizationUnitKind.Team, "Sales").ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Conflict, (await this._h.Service.UpsertUnitAsync(this.AdminCtx, Guid.Empty, OrganizationUnitKind.Team, "SALES").ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, (await this._h.Service.UpsertUnitAsync(this.AdminCtx, Guid.Empty, OrganizationUnitKind.Campus, "Sales").ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task SetMembers_AddsThenIsIdempotentThenRemoves_WithPushesAndAuditOnlyOnChange()
    {
        (_, Guid unitId, RoomId roomId) = await this._h.Service.UpsertUnitAsync(this.AdminCtx, Guid.Empty, OrganizationUnitKind.Class, "10A1").ConfigureAwait(true);

        (OpStatus s1, int added1, int removed1) = await this._h.Service.ChangeUnitMembersAsync(this.AdminCtx, unitId, [this._a, this._b, this._c], []).ConfigureAwait(true);
        Assert.Equal((OpStatus.Ok, 3, 0), (s1, added1, removed1));
        IReadOnlyList<RoomMemberRecord> roomMembers = await this._h.Chat.ListRoomMembersAsync(this._organizationA, roomId).ConfigureAwait(true);
        Assert.Equal(3, roomMembers.Count);
        Assert.Equal(3, (await this._h.Chat.GetRoomAsync(this._organizationA, roomId).ConfigureAwait(true))!.MemberCount);
        Assert.Equal(3, this._h.Realtime.Events.Count(e => e.Kind == RoomListChangeKind.Joined));
        Assert.Equal(3, this._h.Realtime.Joins.Count);
        int audit = this._h.Units.AuditEntries.Count(e => e.Action == AuditAction.OrganizationUnitMembersChanged);
        Assert.Equal(1, audit);

        int eventsBefore = this._h.Realtime.Events.Count;
        (OpStatus s2, int added2, int removed2) = await this._h.Service.ChangeUnitMembersAsync(this.AdminCtx, unitId, [this._c, this._b, this._a, this._a], []).ConfigureAwait(true);
        Assert.Equal((OpStatus.Ok, 0, 0), (s2, added2, removed2));
        Assert.Equal(eventsBefore, this._h.Realtime.Events.Count);
        Assert.Equal(audit, this._h.Units.AuditEntries.Count(e => e.Action == AuditAction.OrganizationUnitMembersChanged));

        (OpStatus s3, int added3, int removed3) = await this._h.Service.ChangeUnitMembersAsync(this.AdminCtx, unitId, [], [this._c]).ConfigureAwait(true);
        Assert.Equal((OpStatus.Ok, 0, 1), (s3, added3, removed3));
        Assert.Null(await this._h.Chat.GetRoomMemberAsync(this._organizationA, roomId, this._c).ConfigureAwait(true));
        Assert.Contains(this._h.Realtime.Events, e => e.Member == this._c && e.Kind == RoomListChangeKind.Left);
        Assert.Contains(this._h.Realtime.Leaves, l => l.Member == this._c && l.Room == roomId);

        (OpStatus listStatus, IReadOnlyList<MemberId> ids) = await this._h.Service.ListUnitMembersAsync(this.AdminCtx, unitId).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, listStatus);
        Assert.Equal(2, ids.Count);
    }

    [Fact]
    public async Task Rename_CancelledAfterTheCommit_StillTellsEveryMember()
    {
        (_, Guid unitId, _) = await this._h.Service.UpsertUnitAsync(this.AdminCtx, Guid.Empty, OrganizationUnitKind.Class, "10A1").ConfigureAwait(true);
        _ = await this._h.Service.ChangeUnitMembersAsync(this.AdminCtx, unitId, [this._a, this._b], []).ConfigureAwait(true);

        using CancellationTokenSource request = new();
        this._h.Realtime.OnRoomListChanged = request.Cancel;
        Assert.Equal(OpStatus.Ok, (await this._h.Service.UpsertUnitAsync(this.AdminCtx, unitId, OrganizationUnitKind.Class, "10A2", request.Token).ConfigureAwait(true)).Status);

        Assert.Equivalent(
            new[] { this._a, this._b },
            this._h.Realtime.Events.Where(e => e.Kind == RoomListChangeKind.MetadataUpdated).Select(e => e.Member),
            strict: true);
    }

    [Fact]
    public async Task Rename_WhosePublishFails_StillSucceeds()
    {
        (_, Guid unitId, RoomId roomId) = await this._h.Service.UpsertUnitAsync(this.AdminCtx, Guid.Empty, OrganizationUnitKind.Class, "10A1").ConfigureAwait(true);
        _ = await this._h.Service.ChangeUnitMembersAsync(this.AdminCtx, unitId, [this._a], []).ConfigureAwait(true);

        this._h.Realtime.FailPublish = true;

        Assert.Equal(OpStatus.Ok, (await this._h.Service.UpsertUnitAsync(this.AdminCtx, unitId, OrganizationUnitKind.Class, "10A2").ConfigureAwait(true)).Status);
        Assert.Equal("10A2", (await this._h.Chat.GetRoomAsync(this._organizationA, roomId).ConfigureAwait(true))!.Name);
    }

    [Fact]
    public async Task SetMembers_UnknownMember_AboveMax_OrOtherOrganizationMember_AreInvalid_AndChangeNothing()
    {
        (_, Guid unitId, RoomId roomId) = await this._h.Service.UpsertUnitAsync(this.AdminCtx, Guid.Empty, OrganizationUnitKind.Class, "10A1").ConfigureAwait(true);
        _ = await this._h.Service.ChangeUnitMembersAsync(this.AdminCtx, unitId, [this._a], []).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, (await this._h.Service.ChangeUnitMembersAsync(this.AdminCtx, unitId, [this._a, MemberId.NewVersion7()], []).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await this._h.Service.ChangeUnitMembersAsync(this.AdminCtx, unitId, [this._a, this._outsiderB], []).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await this._h.Service.ChangeUnitMembersAsync(this.AdminCtx, unitId, [MemberId.Empty], []).ConfigureAwait(true)).Status);

        MemberId[] tooMany = [.. Enumerable.Range(0, OrganizationUnitRules.MaxAssignedMembers + 1).Select(_ => MemberId.NewVersion7())];
        Assert.Equal(OpStatus.Invalid, (await this._h.Service.ChangeUnitMembersAsync(this.AdminCtx, unitId, tooMany, []).ConfigureAwait(true)).Status);

        _ = Assert.Single(await this._h.Chat.ListRoomMembersAsync(this._organizationA, roomId).ConfigureAwait(true));
        Assert.Equal(1, this._h.Units.AuditEntries.Count(e => e.Action == AuditAction.OrganizationUnitMembersChanged));
    }

    [Fact]
    public async Task ChangeMembers_SameMemberInBothLists_IsInvalid_AndChangesNothing()
    {
        (_, Guid unitId, _) = await this._h.Service.UpsertUnitAsync(this.AdminCtx, Guid.Empty, OrganizationUnitKind.Class, "10A1").ConfigureAwait(true);
        _ = await this._h.Service.ChangeUnitMembersAsync(this.AdminCtx, unitId, [this._a], []).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, (await this._h.Service.ChangeUnitMembersAsync(this.AdminCtx, unitId, [this._a, this._b], [this._a]).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Invalid, (await this._h.Service.ChangeUnitMembersAsync(this.AdminCtx, unitId, [], [MemberId.Empty]).ConfigureAwait(true)).Status);

        Assert.Equal([this._a], (await this._h.Service.ListUnitMembersAsync(this.AdminCtx, unitId).ConfigureAwait(true)).MemberIds);
    }

    [Fact]
    public async Task ChangeMembers_TheCommandBoundIsOfBothListsTogether()
    {
        (_, Guid unitId, _) = await this._h.Service.UpsertUnitAsync(this.AdminCtx, Guid.Empty, OrganizationUnitKind.Class, "10A1").ConfigureAwait(true);
        MemberId[] absent = [.. Enumerable.Range(0, OrganizationUnitRules.MaxAssignedMembers).Select(_ => MemberId.NewVersion7())];

        Assert.Equal(OpStatus.Invalid, (await this._h.Service.ChangeUnitMembersAsync(this.AdminCtx, unitId, [this._a], absent).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, (await this._h.Service.ChangeUnitMembersAsync(this.AdminCtx, unitId, [this._a], absent[1..]).ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task ChangeMembers_AMemberTheRoomHadLost_IsJoinedAgain_ThoughTheCommandDoesNotNameThem()
    {
        (_, Guid unitId, RoomId roomId) = await this._h.Service.UpsertUnitAsync(this.AdminCtx, Guid.Empty, OrganizationUnitKind.Class, "10A1").ConfigureAwait(true);
        _ = await this._h.Service.ChangeUnitMembersAsync(this.AdminCtx, unitId, [this._a], []).ConfigureAwait(true);
        _ = await this._h.Chat.LeaveRoomAsync(this._organizationA, roomId, this._a).ConfigureAwait(true);
        int joinsBefore = this._h.Realtime.Joins.Count(j => j.Member == this._a);

        Assert.Equal(OpStatus.Ok, (await this._h.Service.ChangeUnitMembersAsync(this.AdminCtx, unitId, [this._b], []).ConfigureAwait(true)).Status);

        Assert.Equal(joinsBefore + 1, this._h.Realtime.Joins.Count(j => j.Member == this._a));
        Assert.DoesNotContain(this._h.Realtime.Leaves, l => l.Member == this._a);
    }

    [Fact]
    public async Task ChangeMembers_AHealedMemberRemovedAtTheSameMoment_DoesNotStayInTheRoomGroup()
    {
        (_, Guid unitId, RoomId roomId) = await this._h.Service.UpsertUnitAsync(this.AdminCtx, Guid.Empty, OrganizationUnitKind.Class, "10A1").ConfigureAwait(true);
        _ = await this._h.Service.ChangeUnitMembersAsync(this.AdminCtx, unitId, [this._a], []).ConfigureAwait(true);
        _ = await this._h.Chat.LeaveRoomAsync(this._organizationA, roomId, this._a).ConfigureAwait(true);
        this._h.Realtime.OnJoin = async member =>
        {
            if (member == this._a)
            {
                _ = await this._h.Chat.LeaveRoomAsync(this._organizationA, roomId, this._a).ConfigureAwait(false);
            }
        };
        int joinedPushes = this._h.Realtime.Events.Count(e => e.Member == this._a && e.Kind == RoomListChangeKind.Joined);

        Assert.Equal(OpStatus.Ok, (await this._h.Service.ChangeUnitMembersAsync(this.AdminCtx, unitId, [this._b], []).ConfigureAwait(true)).Status);

        Assert.Contains(this._h.Realtime.Leaves, l => l.Member == this._a && l.Room == roomId);
        Assert.Equal(joinedPushes, this._h.Realtime.Events.Count(e => e.Member == this._a && e.Kind == RoomListChangeKind.Joined));
    }

    [Fact]
    public async Task SetMembers_DisabledNotYetAssigned_IsInvalid_AlreadyAssignedDisabled_IsTolerated_InvitedIsAssignable()
    {
        MemberId disabledNew = MemberId.NewVersion7();
        MemberId invited = MemberId.NewVersion7();
        this._h.SeedMember(this._organizationA, disabledNew, "Disabled New", OrganizationRole.Member);
        this._h.SeedMember(this._organizationA, invited, "Invited", OrganizationRole.Member, MemberStatus.Invited);
        _ = await this._h.Identity.DisableMemberAsync(this._organizationA, disabledNew, SessionRevokeReason.AccountDisabled, OrganizationUnitHarness.Start, new AuditLogEntry { OrganizationId = this._organizationA, Id = Guid.CreateVersion7(), ActorMemberId = this._a, TargetMemberId = disabledNew, Action = AuditAction.MemberDisabled, CreatedAt = OrganizationUnitHarness.Start }).ConfigureAwait(true);
        (_, Guid unitId, _) = await this._h.Service.UpsertUnitAsync(this.AdminCtx, Guid.Empty, OrganizationUnitKind.Class, "10A2").ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, (await this._h.Service.ChangeUnitMembersAsync(this.AdminCtx, unitId, [this._a, disabledNew], []).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Ok, (await this._h.Service.ChangeUnitMembersAsync(this.AdminCtx, unitId, [this._a, invited], []).ConfigureAwait(true)).Status);

        // Already assigned, then disabled later: adding it again still succeeds (tolerated), and it can be removed.
        _ = await this._h.Identity.DisableMemberAsync(this._organizationA, invited, SessionRevokeReason.AccountDisabled, OrganizationUnitHarness.Start, new AuditLogEntry { OrganizationId = this._organizationA, Id = Guid.CreateVersion7(), ActorMemberId = this._a, TargetMemberId = invited, Action = AuditAction.MemberDisabled, CreatedAt = OrganizationUnitHarness.Start }).ConfigureAwait(true);
        (OpStatus resend, int added, int removed) = await this._h.Service.ChangeUnitMembersAsync(this.AdminCtx, unitId, [this._a, invited], []).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, resend);
        Assert.Equal(0, added);
        Assert.Equal(0, removed);
        (OpStatus drop, _, int dropped) = await this._h.Service.ChangeUnitMembersAsync(this.AdminCtx, unitId, [], [invited]).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, drop);
        Assert.Equal(1, dropped);
    }

    [Fact]
    public async Task RealtimeFailure_NeverFailsTheRequest()
    {
        (_, Guid unitId, _) = await this._h.Service.UpsertUnitAsync(this.AdminCtx, Guid.Empty, OrganizationUnitKind.Team, "Ops").ConfigureAwait(true);
        this._h.Realtime.FailPublish = true;

        (OpStatus status, int added, _) = await this._h.Service.ChangeUnitMembersAsync(this.AdminCtx, unitId, [this._a], []).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal(1, added);
    }

    [Fact]
    public async Task Rename_UpdatesRoomName_PushesMetadataToMembers_AndSameNameIsNoOp()
    {
        (_, Guid unitId, RoomId roomId) = await this._h.Service.UpsertUnitAsync(this.AdminCtx, Guid.Empty, OrganizationUnitKind.Team, "Ops").ConfigureAwait(true);
        _ = await this._h.Service.ChangeUnitMembersAsync(this.AdminCtx, unitId, [this._a, this._b], []).ConfigureAwait(true);
        int before = this._h.Realtime.Events.Count;

        (OpStatus renamed, _, _) = await this._h.Service.UpsertUnitAsync(this.AdminCtx, unitId, OrganizationUnitKind.Class, "Operations").ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, renamed);
        Assert.Equal("Operations", (await this._h.Chat.GetRoomAsync(this._organizationA, roomId).ConfigureAwait(true))!.Name);
        Assert.Equal(2, this._h.Realtime.Events.Skip(before).Count(e => e.Kind == RoomListChangeKind.MetadataUpdated));

        int afterRename = this._h.Realtime.Events.Count;
        (OpStatus same, _, _) = await this._h.Service.UpsertUnitAsync(this.AdminCtx, unitId, OrganizationUnitKind.Team, "Operations").ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, same);
        Assert.Equal(afterRename, this._h.Realtime.Events.Count);
        Assert.Equal(1, this._h.Units.AuditEntries.Count(e => e.Action == AuditAction.OrganizationUnitUpdated));

        Assert.Equal(OpStatus.NotFound, (await this._h.Service.UpsertUnitAsync(this.AdminCtx, Guid.CreateVersion7(), OrganizationUnitKind.Team, "Ghost").ConfigureAwait(true)).Status);
    }

    [Fact]
    public async Task DeleteUnit_PushesRoomDeletedToEveryFormerMember_AfterCommit_AndSecondDeleteIsNotFound()
    {
        (_, Guid unitId, RoomId roomId) = await this._h.Service.UpsertUnitAsync(this.AdminCtx, Guid.Empty, OrganizationUnitKind.Class, "10A1").ConfigureAwait(true);
        _ = await this._h.Service.ChangeUnitMembersAsync(this.AdminCtx, unitId, [this._a, this._b, this._c], []).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, await this._h.Service.DeleteUnitAsync(this.AdminCtx, unitId).ConfigureAwait(true));

        Assert.Equal(3, this._h.Realtime.Events.Count(e => e.Kind == RoomListChangeKind.RoomDeleted && e.Room == roomId));
        RoomRecord? room = await this._h.Chat.GetRoomAsync(this._organizationA, roomId).ConfigureAwait(true);
        _ = Assert.NotNull(room?.ArchivedAt);
        Assert.Equal("organization_unit:class", room.ManagedSource);
        Assert.Equal(3, (await this._h.Chat.ListRoomMembersAsync(this._organizationA, roomId).ConfigureAwait(true)).Count);
        Assert.Empty((await this._h.Service.ListUnitsAsync(this.AdminCtx).ConfigureAwait(true)).Units);

        int audits = this._h.Units.AuditEntries.Count;
        Assert.Equal(OpStatus.NotFound, await this._h.Service.DeleteUnitAsync(this.AdminCtx, unitId).ConfigureAwait(true));
        Assert.Equal(audits, this._h.Units.AuditEntries.Count);
    }

    [Fact]
    public async Task DeleteUnit_WhenTheStoreTransactionFails_PublishesNothing()
    {
        OrganizationUnitHarness h = new();
        FailingDeleteStore failing = new(h.Units);
        OrganizationUnitService service = new(failing, h.Realtime, h.Realtime, h.Time, NullLogger.Instance, Substitute.For<IRoomStore>());
        h.SeedMember(this._organizationA, this._admin, "Admin", OrganizationRole.Admin);
        h.SeedMember(this._organizationA, this._a, "A", OrganizationRole.Member);
        RequestContext ctx = OrganizationUnitHarness.ContextFor(this._organizationA, this._admin, OrganizationRole.Admin);
        (_, Guid unitId, _) = await service.UpsertUnitAsync(ctx, Guid.Empty, OrganizationUnitKind.Class, "10A1").ConfigureAwait(true);
        _ = await service.ChangeUnitMembersAsync(ctx, unitId, [this._a], []).ConfigureAwait(true);
        int before = h.Realtime.Events.Count;

        _ = await Assert.ThrowsAsync<InvalidOperationException>(() => service.DeleteUnitAsync(ctx, unitId)).ConfigureAwait(true);

        Assert.Equal(before, h.Realtime.Events.Count);
        Assert.DoesNotContain(h.Realtime.Events, e => e.Kind == RoomListChangeKind.RoomDeleted);
    }

    [Fact]
    public async Task RoomsOfOrganizationA_NeverAppearInOrganizationBSyncRooms()
    {
        (_, Guid unitId, RoomId roomId) = await this._h.Service.UpsertUnitAsync(this.AdminCtx, Guid.Empty, OrganizationUnitKind.Class, "10A1").ConfigureAwait(true);
        _ = await this._h.Service.ChangeUnitMembersAsync(this.AdminCtx, unitId, [this._a], []).ConfigureAwait(true);

        SyncRoomsResult memberSync = await this._h.ChatService.SyncRoomsAsync(OrganizationUnitHarness.ContextFor(this._organizationA, this._a, OrganizationRole.Member)).ConfigureAwait(true);
        Assert.Contains(memberSync.Rooms, r => r.RoomId == roomId);

        SyncRoomsResult organizationBSync = await this._h.ChatService.SyncRoomsAsync(OrganizationUnitHarness.ContextFor(this._organizationB, this._outsiderB, OrganizationRole.Owner)).ConfigureAwait(true);
        Assert.DoesNotContain(organizationBSync.Rooms, r => r.RoomId == roomId);

        RequestContext organizationBAdmin = OrganizationUnitHarness.ContextFor(this._organizationB, this._outsiderB, OrganizationRole.Owner);
        Assert.Empty((await this._h.Service.ListUnitsAsync(organizationBAdmin).ConfigureAwait(true)).Units);
        Assert.Equal(OpStatus.NotFound, (await this._h.Service.ChangeUnitMembersAsync(organizationBAdmin, unitId, [this._outsiderB], []).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, await this._h.Service.DeleteUnitAsync(organizationBAdmin, unitId).ConfigureAwait(true));
    }

    private sealed class FailingDeleteStore : IOrganizationUnitStore
    {
        private readonly IOrganizationUnitStore _inner;

        internal FailingDeleteStore(IOrganizationUnitStore inner) => this._inner = inner;

        public Task<IReadOnlyList<OrganizationUnitRecord>> ListUnitsAsync(OrganizationId organizationId, CancellationToken ct = default) => this._inner.ListUnitsAsync(organizationId, ct);

        public Task<(OpStatus Status, IReadOnlyList<MemberId> MemberIds)> ListUnitMembersAsync(OrganizationId organizationId, Guid unitId, CancellationToken ct = default) => this._inner.ListUnitMembersAsync(organizationId, unitId, ct);

        public Task<OrganizationUnitMutationOutcome> CreateUnitAsync(OrganizationId organizationId, MemberId actorId, OrganizationUnitKind kind, string name, DateTimeOffset nowUtc, CancellationToken ct = default) => this._inner.CreateUnitAsync(organizationId, actorId, kind, name, nowUtc, ct);

        public Task<OrganizationUnitMutationOutcome> RenameUnitAsync(OrganizationId organizationId, MemberId actorId, Guid unitId, string name, DateTimeOffset nowUtc, CancellationToken ct = default) => this._inner.RenameUnitAsync(organizationId, actorId, unitId, name, nowUtc, ct);

        public Task<OrganizationUnitMutationOutcome> ChangeUnitMembersAsync(OrganizationId organizationId, MemberId actorId, Guid unitId, IReadOnlyList<MemberId> addMemberIds, IReadOnlyList<MemberId> removeMemberIds, DateTimeOffset nowUtc, CancellationToken ct = default) => this._inner.ChangeUnitMembersAsync(organizationId, actorId, unitId, addMemberIds, removeMemberIds, nowUtc, ct);

        public Task<OrganizationUnitMutationOutcome> DeleteUnitAsync(OrganizationId organizationId, MemberId actorId, Guid unitId, DateTimeOffset nowUtc, CancellationToken ct = default)
            => throw new InvalidOperationException("transaction failed");
    }
}

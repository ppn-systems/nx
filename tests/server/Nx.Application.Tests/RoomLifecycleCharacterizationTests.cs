// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Chat;
using Nx.Abstractions.Context;
using Nx.Abstractions.Realtime;
using Nx.Application.Chat;
using Nx.Contracts.Chat.Contacts;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>
/// Pins the observable outcomes of channel creation and add-members before the member writes become set-based:
/// typed-status precedence, member rows, counters and the order of realtime calls.
/// </summary>
public sealed class RoomLifecycleCharacterizationTests
{
    private static readonly OrganizationId s_organization = new(Guid.Parse("01930000-0000-7000-8000-00000000d701"));
    private static readonly MemberId s_creator = new(Guid.Parse("01930000-0000-7000-8000-00000000d710"));
    private static readonly MemberId s_a = new(Guid.Parse("01930000-0000-7000-8000-00000000d711"));
    private static readonly MemberId s_b = new(Guid.Parse("01930000-0000-7000-8000-00000000d712"));
    private static readonly MemberId s_c = new(Guid.Parse("01930000-0000-7000-8000-00000000d713"));
    private static readonly MemberId s_inactive = new(Guid.Parse("01930000-0000-7000-8000-00000000d7fe"));
    private static readonly MemberId s_unknown = new(Guid.Parse("01930000-0000-7000-8000-00000000d7ff"));

    [Fact]
    public async Task CreateChannel_WithDuplicateAndSelfInitialIds_StoresCreatorOwnerAndDistinctMembersOnce()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);

        OpenRoomResult result = await f.CreateChannelAsync([s_b, s_b, s_creator, s_c]).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        RoomRecord room = (await f.Store.GetRoomAsync(s_organization, result.RoomId).ConfigureAwait(true))!;
        Assert.Equal(3, room.MemberCount);
        IReadOnlyList<RoomMemberRecord> members = await f.Store.ListRoomMembersAsync(s_organization, result.RoomId).ConfigureAwait(true);
        Assert.Equal(3, members.Count);
        Assert.Equal(RoomMemberRole.Owner, members.Single(m => m.MemberId == s_creator).Role);
        Assert.Equal(RoomMemberRole.Member, members.Single(m => m.MemberId == s_b).Role);
        Assert.Equal(RoomMemberRole.Member, members.Single(m => m.MemberId == s_c).Role);
        foreach (RoomMemberRecord m in members)
        {
            Assert.Equal(0, m.JoinedSeq);
            Assert.Equal(0, m.LastReadSeq);
            Assert.Equal(0, m.ClearedBeforeSeq);
            Assert.Equal(NotifyLevel.Default, m.NotifyLevel);
        }
    }

    [Fact]
    public async Task CreateChannel_UnknownThenInactive_ReturnsNotFound_AndStoresNoRoom()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);

        OpenRoomResult result = await f.CreateChannelAsync([s_unknown, s_inactive]).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, result.Status);
        f.AssertNothingHappened();
    }

    [Fact]
    public async Task CreateChannel_InactiveBeforeUnknown_ReturnsForbidden()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);

        OpenRoomResult result = await f.CreateChannelAsync([s_inactive, s_unknown]).ConfigureAwait(true);

        // Candidate order decides: the first non-resolving id wins, here the inactive one.
        Assert.Equal(OpStatus.Forbidden, result.Status);
        f.AssertNothingHappened();
    }

    [Fact]
    public async Task CreateChannel_EmptyIdAfterValidOnes_ReturnsInvalid()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);

        OpenRoomResult result = await f.CreateChannelAsync([s_a, s_b, MemberId.Empty]).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, result.Status);
        f.AssertNothingHappened();
    }

    [Fact]
    public async Task CreateChannel_PublishesJoinedOncePerMember_InMemberOrder()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);

        OpenRoomResult result = await f.CreateChannelAsync([s_b, s_c]).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        Assert.True(result.Created);
        Assert.Equal(0, result.LastSeq);
        Assert.Equal(1, result.MetadataVersion);
        string[] expected =
        [
            $"join:{s_creator.Value:N}", $"joined:{s_creator.Value:N}:1",
            $"join:{s_b.Value:N}", $"joined:{s_b.Value:N}:1",
            $"join:{s_c.Value:N}", $"joined:{s_c.Value:N}:1",
        ];
        Assert.Equal(expected, f.Realtime.Calls);
    }

    [Fact]
    public async Task AddRoomMembers_AlreadyMemberAndNewIds_JoinsOnlyTheNewOnes()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        RoomId room = f.SeedRoom(lastSeq: 4, allowHistory: true, members: [s_a]);
        f.Realtime.Calls.Clear();

        OpStatus status = await f.AddAsync(room, [s_a, s_b, s_c]).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal(4, (await f.Store.GetRoomAsync(s_organization, room).ConfigureAwait(true))!.MemberCount);
        string[] expected =
        [
            $"join:{s_b.Value:N}", $"joined:{s_b.Value:N}:3",
            $"join:{s_c.Value:N}", $"joined:{s_c.Value:N}:3",
        ];
        Assert.Equal(expected, f.Realtime.Calls);
        foreach (MemberId id in new[] { s_b, s_c })
        {
            RoomMemberRecord m = (await f.Store.GetRoomMemberAsync(s_organization, room, id).ConfigureAwait(true))!;
            Assert.Equal(4, m.JoinedSeq);
            Assert.Equal(0, m.LastReadSeq);
            Assert.Equal(RoomMemberRole.Member, m.Role);
        }
    }

    [Fact]
    public async Task AddRoomMembers_HistoryHidden_ClearsEachAddedMemberToRoomLastSeq()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        RoomId room = f.SeedRoom(lastSeq: 7, allowHistory: false, members: [s_a], clearedBefore: 2);

        OpStatus status = await f.AddAsync(room, [s_a, s_b, s_c]).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal(7, (await f.Store.GetRoomMemberAsync(s_organization, room, s_b).ConfigureAwait(true))!.ClearedBeforeSeq);
        Assert.Equal(7, (await f.Store.GetRoomMemberAsync(s_organization, room, s_c).ConfigureAwait(true))!.ClearedBeforeSeq);
        Assert.Equal(2, (await f.Store.GetRoomMemberAsync(s_organization, room, s_a).ConfigureAwait(true))!.ClearedBeforeSeq);
        Assert.StartsWith("join:", f.Realtime.Calls[0], StringComparison.Ordinal);
        Assert.Equal(4, f.Realtime.Calls.Count);
    }

    [Fact]
    public async Task AddRoomMembers_HistoryHidden_RoomWithoutMessages_DoesNotClear()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        RoomId room = f.SeedRoom(lastSeq: 0, allowHistory: false, members: []);

        Assert.Equal(OpStatus.Ok, await f.AddAsync(room, [s_b, s_c]).ConfigureAwait(true));

        Assert.Equal(0, (await f.Store.GetRoomMemberAsync(s_organization, room, s_b).ConfigureAwait(true))!.ClearedBeforeSeq);
        Assert.Equal(0, (await f.Store.GetRoomMemberAsync(s_organization, room, s_c).ConfigureAwait(true))!.ClearedBeforeSeq);
    }

    [Fact]
    public async Task AddRoomMembers_HistoryAllowed_DoesNotClear()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        RoomId room = f.SeedRoom(lastSeq: 9, allowHistory: true, members: []);

        Assert.Equal(OpStatus.Ok, await f.AddAsync(room, [s_b, s_c]).ConfigureAwait(true));

        Assert.Equal(0, (await f.Store.GetRoomMemberAsync(s_organization, room, s_b).ConfigureAwait(true))!.ClearedBeforeSeq);
        Assert.Equal(0, (await f.Store.GetRoomMemberAsync(s_organization, room, s_c).ConfigureAwait(true))!.ClearedBeforeSeq);
    }

    [Fact]
    public async Task AddRoomMembers_NoPreferenceStore_DoesNotClear()
    {
        Fixture f = await Fixture.CreateAsync(withPreferenceStore: false).ConfigureAwait(true);
        RoomId room = f.SeedRoom(lastSeq: 9, allowHistory: false, members: []);

        Assert.Equal(OpStatus.Ok, await f.AddAsync(room, [s_b, s_c]).ConfigureAwait(true));

        Assert.Equal(0, (await f.Store.GetRoomMemberAsync(s_organization, room, s_b).ConfigureAwait(true))!.ClearedBeforeSeq);
        Assert.Equal(0, (await f.Store.GetRoomMemberAsync(s_organization, room, s_c).ConfigureAwait(true))!.ClearedBeforeSeq);
    }

    [Fact]
    public async Task AddRoomMembers_ArchivedOrMissingRoom_AndNonMemberCaller_KeepTheirStatuses()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, await f.AddAsync(RoomId.NewVersion7(), [s_b]).ConfigureAwait(true));

        RoomId archived = f.SeedRoom(lastSeq: 1, allowHistory: true, members: [], archived: true);
        f.Realtime.Calls.Clear();
        Assert.Equal(OpStatus.Forbidden, await f.AddAsync(archived, [s_b]).ConfigureAwait(true));
        Assert.Null(await f.Store.GetRoomMemberAsync(s_organization, archived, s_b).ConfigureAwait(true));

        RoomId notMine = f.SeedRoom(lastSeq: 1, allowHistory: true, members: [], callerIsMember: false);
        Assert.Equal(OpStatus.NotFound, await f.AddAsync(notMine, [s_b]).ConfigureAwait(true));
        Assert.Null(await f.Store.GetRoomMemberAsync(s_organization, notMine, s_b).ConfigureAwait(true));
        Assert.Empty(f.Realtime.Calls);
    }

    [Fact]
    public async Task AddRoomMembers_TwoHundredAndOne_IsInvalid_AndCreateChannel_TwoHundredIsAccepted()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        List<MemberId> crowd = await f.SeedCrowdAsync(201).ConfigureAwait(true);
        RoomId room = f.SeedRoom(lastSeq: 0, allowHistory: true, members: []);

        Assert.Equal(OpStatus.Invalid, await f.AddAsync(room, crowd).ConfigureAwait(true));

        OpenRoomResult created = await f.CreateChannelAsync([.. crowd.Take(200)]).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, created.Status);
        Assert.Equal(201, (await f.Store.GetRoomAsync(s_organization, created.RoomId).ConfigureAwait(true))!.MemberCount);
    }

    private sealed class RecordingRealtime : IRealtimeGroupManager, IChatRealtimeNotifier
    {
        public List<string> Calls { get; } = [];

        public Task JoinAuthenticatedGroupsAsync(ulong connectionKey, OrganizationId organizationId, MemberId memberId, CancellationToken ct = default) => Task.CompletedTask;

        public Task JoinRoomGroupsAsync(ulong connectionKey, OrganizationId organizationId, IReadOnlyList<RoomId> roomIds, CancellationToken ct = default) => Task.CompletedTask;

        public Task AddMemberToRoomGroupAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, CancellationToken ct = default)
        {
            this.Calls.Add($"join:{memberId.Value:N}");
            return Task.CompletedTask;
        }

        public Task RemoveMemberFromRoomGroupAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, CancellationToken ct = default) => Task.CompletedTask;

        public Task PublishRoomMessageChangedAsync(OrganizationId organizationId, MessageRecord message, RoomTimelineEventKind kind, ulong? excludeConnectionKey = null, CancellationToken ct = default) => Task.CompletedTask;

        public Task PublishRoomMessageCreatedAsync(OrganizationId organizationId, MessageRecord message, ulong? excludeConnectionKey = null, CancellationToken ct = default) => Task.CompletedTask;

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
            this.Calls.Add($"{changeKind.ToString().ToLowerInvariant()}:{memberId.Value:N}:{metadataVersion}");
            return Task.CompletedTask;
        }

        public Task PublishConversationLabelsChangedAsync(OrganizationId organizationId, MemberId memberId, IReadOnlyList<ConversationLabelRecord> labels, ulong? excludeConnectionKey = null, CancellationToken ct = default) => Task.CompletedTask;

        public Task PublishContactsChangedAsync(OrganizationId organizationId, MemberId memberId, ContactsChangeKind changeKind, Guid subjectId, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class Fixture
    {
        private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 19, 3, 0, 0, TimeSpan.Zero));
        private readonly InMemoryIdentityStore _identity = new();
        private int _rooms;

        private Fixture() => this.Store = new InMemoryChatStore(_time, _identity);

        public InMemoryChatStore Store { get; }

        public RecordingRealtime Realtime { get; } = new();

        public RoomCreationService Creation { get; private set; } = null!;

        public RoomMembershipService Membership { get; private set; } = null!;

        public static async Task<Fixture> CreateAsync(bool withPreferenceStore = true)
        {
            Fixture f = new();
            await f.SeedMemberAsync(s_creator, MemberStatus.Active).ConfigureAwait(false);
            await f.SeedMemberAsync(s_a, MemberStatus.Active).ConfigureAwait(false);
            await f.SeedMemberAsync(s_b, MemberStatus.Active).ConfigureAwait(false);
            await f.SeedMemberAsync(s_c, MemberStatus.Active).ConfigureAwait(false);
            await f.SeedMemberAsync(s_inactive, MemberStatus.Disabled).ConfigureAwait(false);
            f.Creation = new RoomCreationService(
                f.Store,
                f._identity,
                f.Realtime,
                f.Realtime,
                f._time,
                NullLogger.Instance);
            f.Membership = new RoomMembershipService(
                f.Store,
                f.Store,
                f._identity,
                f.Realtime,
                f.Realtime,
                f._time,
                withPreferenceStore ? f.Store : null);
            return f;
        }

        public Task<OpenRoomResult> CreateChannelAsync(IReadOnlyList<MemberId> ids)
            => this.Creation.CreateChannelAsync(
                Ctx(),
                new CreateChannelCommand { Kind = RoomKind.PrivateChannel, Name = "room-" + Guid.NewGuid().ToString("N"), InitialMemberIds = ids });

        public Task<OpStatus> AddAsync(RoomId room, IReadOnlyList<MemberId> ids)
            => this.Membership.AddRoomMembersAsync(Ctx(), room, ids);

        public RoomId SeedRoom(long lastSeq, bool allowHistory, IReadOnlyList<MemberId> members, long clearedBefore = 0, bool archived = false, bool callerIsMember = true)
        {
            RoomId id = new(Guid.CreateVersion7());
            List<RoomMemberRecord> rows = [];
            if (callerIsMember)
            {
                rows.Add(Row(id, s_creator, RoomMemberRole.Owner, 0));
            }

            foreach (MemberId m in members)
            {
                rows.Add(Row(id, m, RoomMemberRole.Member, clearedBefore));
            }

            this.Store.SeedRoom(
                new RoomRecord
                {
                    OrganizationId = s_organization,
                    Id = id,
                    Kind = RoomKind.PrivateChannel,
                    Name = "seed-" + (++_rooms),
                    LastSeq = lastSeq,
                    MetadataVersion = 3,
                    MemberCount = rows.Count,
                    CreatedBy = s_creator,
                    CreatedAt = _time.GetUtcNow(),
                    AllowNewMemberHistory = allowHistory,
                    ArchivedAt = archived ? _time.GetUtcNow() : null,
                },
                [.. rows]);
            return id;
        }

        public async Task<List<MemberId>> SeedCrowdAsync(int count)
        {
            List<MemberId> ids = [];
            for (int i = 0; i < count; i++)
            {
                MemberId id = MemberId.NewVersion7();
                await this.SeedMemberAsync(id, MemberStatus.Active).ConfigureAwait(false);
                ids.Add(id);
            }

            return ids;
        }

        public void AssertNothingHappened() => Assert.Empty(this.Realtime.Calls);

        public static RequestContext Ctx()
        {
            IReadOnlyList<OrganizationRoleDefinition> roles = SystemRoleCatalog.CreateSystemRoles(s_organization, DateTimeOffset.UtcNow);
            OrganizationRoleDefinition[] member = [.. roles.Where(static r => string.Equals(r.Slug, SystemRoleCatalog.MemberSlug, StringComparison.Ordinal))];
            return new RequestContext(
                s_organization,
                s_creator,
                DeviceSessionId.NewVersion7(),
                Guid.NewGuid(),
                OrganizationRole.Member,
                OrganizationCapabilities.None,
                EffectivePermissionSet.FromDefinitions(member),
                1,
                77,
                CancellationToken.None);
        }

        private static RoomMemberRecord Row(RoomId room, MemberId member, RoomMemberRole role, long clearedBefore)
            => new()
            {
                OrganizationId = s_organization,
                RoomId = room,
                MemberId = member,
                Role = role,
                JoinedAt = DateTimeOffset.UnixEpoch,
                ClearedBeforeSeq = clearedBefore,
            };

        private Task SeedMemberAsync(MemberId member, MemberStatus status)
            => _identity.CreateProvisionedMemberAsync(
                s_organization,
                new MemberRecord
                {
                    OrganizationId = s_organization,
                    Id = member,
                    DisplayName = "Member",
                    EmailNormalized = $"{member.Value:N}@example.test",
                    PasswordHash = "unused",
                    Role = OrganizationRole.Member,
                    Status = status,
                    CreatedAt = _time.GetUtcNow(),
                },
                [],
                new AuditLogEntry
                {
                    OrganizationId = s_organization,
                    Id = Guid.CreateVersion7(),
                    ActorMemberId = member,
                    TargetMemberId = member,
                    Action = AuditAction.MemberProvisioned,
                    CreatedAt = _time.GetUtcNow(),
                });
    }
}

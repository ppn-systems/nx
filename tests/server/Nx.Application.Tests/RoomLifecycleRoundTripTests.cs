// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence.Chat;
using Nx.Application.Chat;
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

/// <summary>Counts the history-clear calls of add-members: one batched call per request, never one per added member.</summary>
public sealed class RoomLifecycleRoundTripTests
{
    private static readonly OrganizationId s_organization = new(Guid.Parse("01930000-0000-7000-8000-00000000d801"));
    private static readonly MemberId s_creator = new(Guid.Parse("01930000-0000-7000-8000-00000000d810"));

    [Fact]
    public async Task AddRoomMembers_HistoryHidden_FiftyMembers_UsesOneClearCall()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        List<MemberId> crowd = await f.SeedCrowdAsync(50).ConfigureAwait(true);
        RoomId room = f.SeedRoom(lastSeq: 7, allowHistory: false);

        Assert.Equal(OpStatus.Ok, await f.Service.AddRoomMembersAsync(Fixture.Ctx(), room, crowd).ConfigureAwait(true));

        Assert.Equal(1, f.Preferences.BatchClearCalls);
        Assert.Equal(0, f.Preferences.SingleClearCalls);
    }

    [Fact]
    public async Task AddRoomMembers_HistoryHidden_NoNewMembers_UsesNoClearCall()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        List<MemberId> crowd = await f.SeedCrowdAsync(3).ConfigureAwait(true);
        RoomId room = f.SeedRoom(lastSeq: 7, allowHistory: false, existing: crowd);

        Assert.Equal(OpStatus.Ok, await f.Service.AddRoomMembersAsync(Fixture.Ctx(), room, crowd).ConfigureAwait(true));

        Assert.Equal(0, f.Preferences.BatchClearCalls);
        Assert.Equal(0, f.Preferences.SingleClearCalls);
    }

    [Fact]
    public async Task AddRoomMembers_HistoryAllowed_UsesNoClearCall()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        List<MemberId> crowd = await f.SeedCrowdAsync(5).ConfigureAwait(true);
        RoomId room = f.SeedRoom(lastSeq: 7, allowHistory: true);

        Assert.Equal(OpStatus.Ok, await f.Service.AddRoomMembersAsync(Fixture.Ctx(), room, crowd).ConfigureAwait(true));

        Assert.Equal(0, f.Preferences.BatchClearCalls);
        Assert.Equal(0, f.Preferences.SingleClearCalls);
    }

    private sealed class CountingPreferenceStore(IRoomPreferenceStore inner) : IRoomPreferenceStore
    {
        public int BatchClearCalls { get; private set; }

        public int SingleClearCalls { get; private set; }

        public Task<bool> SetRoomPreferenceAsync(OrganizationId organizationId, RoomId roomId, MemberId memberId, bool isPinned, DateTimeOffset? pinnedAtUtc, DateTimeOffset? mutedUntilUtc, bool isHidden, CancellationToken ct = default)
            => inner.SetRoomPreferenceAsync(organizationId, roomId, memberId, isPinned, pinnedAtUtc, mutedUntilUtc, isHidden, ct);

        public Task<bool> SetRoomNotifyLevelAsync(OrganizationId organizationId, RoomId roomId, MemberId memberId, NotifyLevel level, CancellationToken ct = default)
            => inner.SetRoomNotifyLevelAsync(organizationId, roomId, memberId, level, ct);

        public Task<bool> ClearRoomHistoryAsync(OrganizationId organizationId, RoomId roomId, MemberId memberId, long upToRoomSeq, CancellationToken ct = default)
        {
            this.SingleClearCalls++;
            return inner.ClearRoomHistoryAsync(organizationId, roomId, memberId, upToRoomSeq, ct);
        }

        public Task<int> ClearRoomHistoryForMembersAsync(OrganizationId organizationId, RoomId roomId, IReadOnlyList<MemberId> memberIds, long upToRoomSeq, CancellationToken ct = default)
        {
            this.BatchClearCalls++;
            return inner.ClearRoomHistoryForMembersAsync(organizationId, roomId, memberIds, upToRoomSeq, ct);
        }

        public Task<bool> HideMessageForMemberAsync(OrganizationId organizationId, RoomId roomId, MemberId memberId, MessageId messageId, DateTimeOffset nowUtc, CancellationToken ct = default)
            => inner.HideMessageForMemberAsync(organizationId, roomId, memberId, messageId, nowUtc, ct);

        public Task<IReadOnlyList<RoomSummaryRecord>> ListMutualGroupsAsync(OrganizationId organizationId, MemberId callerId, MemberId peerId, CancellationToken ct = default)
            => inner.ListMutualGroupsAsync(organizationId, callerId, peerId, ct);
    }

    private sealed class Fixture
    {
        private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 19, 3, 0, 0, TimeSpan.Zero));
        private readonly InMemoryIdentityStore _identity = new();
        private readonly InMemoryChatStore _store;

        private Fixture() => _store = new InMemoryChatStore(_time, _identity);

        public RoomMembershipService Service { get; private set; } = null!;

        public CountingPreferenceStore Preferences { get; private set; } = null!;

        public static async Task<Fixture> CreateAsync()
        {
            Fixture f = new();
            await f.SeedMemberAsync(s_creator).ConfigureAwait(false);
            f.Preferences = new CountingPreferenceStore(f._store);
            MemberTargetValidationCharacterizationTests.RecordingRealtimePublisher realtime = new();
            f.Service = new RoomMembershipService(f._store, f._store, f._identity, realtime, realtime, f._time, f.Preferences);
            return f;
        }

        public static RequestContext Ctx()
        {
            IReadOnlyList<OrganizationRoleDefinition> roles = SystemRoleCatalog.CreateSystemRoles(s_organization, DateTimeOffset.UtcNow);
            OrganizationRoleDefinition[] member = [.. System.Linq.Enumerable.Where(roles, static r => string.Equals(r.Slug, SystemRoleCatalog.MemberSlug, StringComparison.Ordinal))];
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

        public RoomId SeedRoom(long lastSeq, bool allowHistory, IReadOnlyList<MemberId>? existing = null)
        {
            RoomId id = new(Guid.CreateVersion7());
            List<RoomMemberRecord> rows =
            [
                new RoomMemberRecord { OrganizationId = s_organization, RoomId = id, MemberId = s_creator, Role = RoomMemberRole.Owner, JoinedAt = DateTimeOffset.UnixEpoch },
            ];
            if (existing is not null)
            {
                foreach (MemberId m in existing)
                {
                    rows.Add(new RoomMemberRecord { OrganizationId = s_organization, RoomId = id, MemberId = m, JoinedAt = DateTimeOffset.UnixEpoch });
                }
            }

            _store.SeedRoom(
                new RoomRecord
                {
                    OrganizationId = s_organization,
                    Id = id,
                    Kind = RoomKind.PrivateChannel,
                    Name = "rt-" + id.Value.ToString("N"),
                    LastSeq = lastSeq,
                    MetadataVersion = 1,
                    MemberCount = rows.Count,
                    CreatedBy = s_creator,
                    CreatedAt = _time.GetUtcNow(),
                    AllowNewMemberHistory = allowHistory,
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
                await this.SeedMemberAsync(id).ConfigureAwait(false);
                ids.Add(id);
            }

            return ids;
        }

        private Task SeedMemberAsync(MemberId member)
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
                    Status = MemberStatus.Active,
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

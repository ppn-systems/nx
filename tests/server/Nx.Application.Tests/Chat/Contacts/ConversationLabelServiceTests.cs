// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Chat.Contacts;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity.Members;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Abstractions.Realtime;
using Nx.Application.Chat;
using Nx.Application.Identity.Members;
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
using Nx.Domain.Identity.Roles;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Chat;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Chat.Contacts;

public sealed class ConversationLabelServiceTests
{
    [Fact]
    public async Task Labels_CrudAndCrossOrganizationIsolation_WorkAsExpected()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 0, 15, 0, TimeSpan.Zero));
        InMemoryIdentityStore identityStore = new();
        InMemoryChatStore chatStore = new(time, identityStore);
        StubRealtimePublisher realtime = new();

        OrganizationId organizationA = new(Guid.Parse("01930000-0000-7000-8000-00000000a001"));
        OrganizationId organizationB = new(Guid.Parse("01930000-0000-7000-8000-00000000b001"));
        MemberId aliceA = new(Guid.Parse("01930000-0000-7000-8000-00000000a101"));
        MemberId bobA = new(Guid.Parse("01930000-0000-7000-8000-00000000a102"));
        MemberId carolB = new(Guid.Parse("01930000-0000-7000-8000-00000000b101"));

        await SeedActiveMemberAsync(identityStore, organizationA, aliceA, "Alice A", "alice@organizationA.vn", time).ConfigureAwait(true);
        await SeedActiveMemberAsync(identityStore, organizationA, bobA, "Bob A", "bob@organizationA.vn", time).ConfigureAwait(true);
        await SeedActiveMemberAsync(identityStore, organizationB, carolB, "Carol B", "carol@organizationB.vn", time).ConfigureAwait(true);

        RoomId roomA = new(Guid.Parse("01930000-0000-7000-8000-00000000a201"));
        RoomId roomB = new(Guid.Parse("01930000-0000-7000-8000-00000000b201"));
        chatStore.SeedRoom(
            new RoomRecord
            {
                OrganizationId = organizationA,
                Id = roomA,
                Kind = RoomKind.PublicChannel,
                Name = "general",
                CreatedBy = aliceA,
                CreatedAt = time.GetUtcNow(),
            },
            new RoomMemberRecord { OrganizationId = organizationA, RoomId = roomA, MemberId = aliceA, JoinedAt = time.GetUtcNow() });
        chatStore.SeedRoom(
            new RoomRecord
            {
                OrganizationId = organizationB,
                Id = roomB,
                Kind = RoomKind.PublicChannel,
                Name = "organizationB-room",
                CreatedBy = carolB,
                CreatedAt = time.GetUtcNow(),
            },
            new RoomMemberRecord { OrganizationId = organizationB, RoomId = roomB, MemberId = carolB, JoinedAt = time.GetUtcNow() });

        ConversationLabelService service = new(chatStore, identityStore, realtime, time);
        EffectivePermissionSet memberPermsA = CreateMemberReadPermissions(organizationA, time.GetUtcNow());
        EffectivePermissionSet memberPermsB = CreateMemberReadPermissions(organizationB, time.GetUtcNow());

        RequestContext ctxA = new()
        {
            OrganizationId = organizationA,
            MemberId = aliceA,
            Permissions = memberPermsA,
            ConnectionKey = 10,
        };
        RequestContext ctxB = new()
        {
            OrganizationId = organizationB,
            MemberId = carolB,
            Permissions = memberPermsB,
            ConnectionKey = 20,
        };

        // Creating a label ignores roomB from another organization.
        UpsertConversationLabelResult created = await service
            .UpsertLabelAsync(
                ctxA,
                new UpsertConversationLabelCommand
                {
                    LabelId = LabelId.Empty,
                    Name = "  Work  ",
                    ColorIndex = 3,
                    SortOrder = 0,
                    RoomIds = [roomA, roomB],
                })
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, created.Status);
        Assert.NotNull(created.Label);
        Assert.Equal("Work", created.Label.Name);
        Assert.Equal([roomA], created.Label.RoomIds);
        _ = Assert.Single(realtime.LabelPushes);

        // Duplicate name (case-insensitive) in the same member/organization returns Conflict.
        UpsertConversationLabelResult duplicate = await service
            .UpsertLabelAsync(
                ctxA,
                new UpsertConversationLabelCommand
                {
                    LabelId = LabelId.Empty,
                    Name = "work",
                    ColorIndex = 1,
                    SortOrder = 1,
                    RoomIds = [],
                })
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.Conflict, duplicate.Status);

        // Organization B cannot see or delete Organization A's label.
        SyncConversationLabelsResult syncB = await service.SyncLabelsAsync(ctxB).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, syncB.Status);
        Assert.Empty(syncB.Labels);

        OpStatus crossDelete = await service.DeleteLabelAsync(ctxB, created.Label.Id).ConfigureAwait(true);
        Assert.Equal(OpStatus.NotFound, crossDelete);

        // Organization A directory listing returns only Organization A active members (excludes Carol B).
        MemberAccountService accountService = new(
            identityStore,
            identityStore,
            identityStore,
            identityStore,
            realtime,
            time, new InMemoryStorageObjectStore(), new InMemoryPushDeviceRegistry(), identityStore);
        MemberSearchOutcome directory = await accountService
            .SearchOrganizationMembersAsync(ctxA, string.Empty, 50, after: null)
            .ConfigureAwait(true);
        IReadOnlyList<MemberRecord> dirMembers = directory.Members;
        Assert.Equal(OpStatus.Ok, directory.Status);
        Assert.Equal(2, dirMembers.Count);
        Assert.DoesNotContain(dirMembers, m => m.OrganizationId == organizationB);
    }

    private static EffectivePermissionSet CreateMemberReadPermissions(OrganizationId organizationId, DateTimeOffset now)
        => EffectivePermissionSet.FromDefinitions(
        [
            new OrganizationRoleDefinition
            {
                OrganizationId = organizationId,
                Id = RoleId.NewVersion7(),
                Slug = "member",
                DisplayName = "Member",
                Priority = 10,
                AuthorityTier = PermissionLevel.USER,
                IsSystem = true,
                Permissions = [Permissions.OrganizationMemberRead],
                Inherits = [],
                CreatedAt = now,
            },
        ]);

    private static Task SeedActiveMemberAsync(
        InMemoryIdentityStore store,
        OrganizationId organizationId,
        MemberId memberId,
        string displayName,
        string email,
        TimeProvider time)
        => store.CreateProvisionedMemberAsync(
            organizationId,
            new MemberRecord
            {
                OrganizationId = organizationId,
                Id = memberId,
                DisplayName = displayName,
                EmailNormalized = email,
                PasswordHash = "unused",
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                CreatedAt = time.GetUtcNow(),
            },
            [],
            new AuditLogEntry
            {
                OrganizationId = organizationId,
                Id = Guid.CreateVersion7(),
                ActorMemberId = memberId,
                TargetMemberId = memberId,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = time.GetUtcNow(),
            });

    private sealed class StubRealtimePublisher : IRealtimePublisher
    {
        public Task PublishRoomMembersChangedAsync(OrganizationId organizationId, RoomId roomId, ulong? excludeConnectionKey = null, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishPollChangedAsync(OrganizationId organizationId, RoomId roomId, MessageId messageId, PollRecord poll, MessageHiddenMembers hiddenFrom, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishOwnPollVoteAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, MessageId messageId, PollRecord poll, ulong excludeConnectionKey, CancellationToken ct = default)
            => Task.CompletedTask;

        public IRoomGroupWatch WatchMemberRooms(OrganizationId organizationId, MemberId memberId) => NoRoomGroupWatch.Instance;

        public List<(OrganizationId OrganizationId, MemberId MemberId, IReadOnlyList<ConversationLabelRecord> Labels)> LabelPushes { get; } = [];

        public Task JoinAuthenticatedGroupsAsync(ulong connectionKey, OrganizationId organizationId, MemberId memberId, CancellationToken ct = default) => Task.CompletedTask;
        public Task JoinRoomGroupsAsync(ulong connectionKey, OrganizationId organizationId, IReadOnlyList<RoomId> roomIds, CancellationToken ct = default) => Task.CompletedTask;
        public Task AddMemberToRoomGroupAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, CancellationToken ct = default) => Task.CompletedTask;
        public Task RemoveMemberFromRoomGroupAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, CancellationToken ct = default) => Task.CompletedTask;
        public Task PublishRoomMessageChangedAsync(OrganizationId organizationId, MessageRecord message, MessageHiddenMembers hiddenFrom, RoomTimelineEventKind kind, ulong? excludeConnectionKey = null, CancellationToken ct = default) => Task.CompletedTask;

        public Task PublishRoomMessageCreatedAsync(OrganizationId organizationId, MessageRecord message, ulong? excludeConnectionKey = null, CancellationToken ct = default) => Task.CompletedTask;
        public Task PublishRoomListChangedAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, RoomListChangeKind changeKind, long lastReadSeq = 0, int mentionCount = 0, CancellationToken ct = default) => Task.CompletedTask;

        public Task PublishConversationLabelsChangedAsync(
            OrganizationId organizationId,
            MemberId memberId,
            IReadOnlyList<ConversationLabelRecord> labels,
            ulong? excludeConnectionKey = null,
            CancellationToken ct = default)
        {
            _ = excludeConnectionKey;
            _ = ct;
            this.LabelPushes.Add((organizationId, memberId, labels));
            return Task.CompletedTask;
        }

        public Task DisconnectDeviceSessionAsync(OrganizationId organizationId, MemberId memberId, DeviceSessionId sessionId, SessionRevokeReason reason, CancellationToken ct = default) => Task.CompletedTask;
        public Task PublishContactsChangedAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default) => Task.CompletedTask;
        public Task DisconnectMemberAsync(OrganizationId organizationId, MemberId memberId, SessionRevokeReason reason, CancellationToken ct = default) => Task.CompletedTask;
        public Task NotifyMemberPermissionsChangedAsync(OrganizationId organizationId, MemberId memberId, EffectivePermissionSet permissions, int permissionEpoch, CancellationToken ct = default) => Task.CompletedTask;
    }
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Chat;
using Nx.Abstractions.Context;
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

public sealed class ConversationLabelServiceTests
{
    [Fact]
    public async Task Labels_CrudAndCrossOrganizationIsolation_WorkAsExpected()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 0, 15, 0, TimeSpan.Zero));
        InMemoryIdentityStore identityStore = new();
        InMemoryChatStore chatStore = new(time);
        StubRealtimePublisher realtime = new();

        OrganizationId orgA = new(Guid.Parse("01930000-0000-7000-8000-00000000a001"));
        OrganizationId orgB = new(Guid.Parse("01930000-0000-7000-8000-00000000b001"));
        MemberId aliceA = new(Guid.Parse("01930000-0000-7000-8000-00000000a101"));
        MemberId bobA = new(Guid.Parse("01930000-0000-7000-8000-00000000a102"));
        MemberId carolB = new(Guid.Parse("01930000-0000-7000-8000-00000000b101"));

        await SeedActiveMemberAsync(identityStore, orgA, aliceA, "Alice A", "alice@orga.vn", time).ConfigureAwait(true);
        await SeedActiveMemberAsync(identityStore, orgA, bobA, "Bob A", "bob@orga.vn", time).ConfigureAwait(true);
        await SeedActiveMemberAsync(identityStore, orgB, carolB, "Carol B", "carol@orgb.vn", time).ConfigureAwait(true);

        RoomId roomA = new(Guid.Parse("01930000-0000-7000-8000-00000000a201"));
        RoomId roomB = new(Guid.Parse("01930000-0000-7000-8000-00000000b201"));
        chatStore.SeedRoom(
            new RoomRecord
            {
                OrganizationId = orgA,
                Id = roomA,
                Kind = RoomKind.PublicChannel,
                Name = "general",
                CreatedBy = aliceA,
                CreatedAt = time.GetUtcNow(),
            },
            new RoomMemberRecord { OrganizationId = orgA, RoomId = roomA, MemberId = aliceA, JoinedAt = time.GetUtcNow() });
        chatStore.SeedRoom(
            new RoomRecord
            {
                OrganizationId = orgB,
                Id = roomB,
                Kind = RoomKind.PublicChannel,
                Name = "orgb-room",
                CreatedBy = carolB,
                CreatedAt = time.GetUtcNow(),
            },
            new RoomMemberRecord { OrganizationId = orgB, RoomId = roomB, MemberId = carolB, JoinedAt = time.GetUtcNow() });

        ConversationLabelService service = new(chatStore, identityStore, realtime, time);
        EffectivePermissionSet memberPermsA = CreateMemberReadPermissions(orgA, time.GetUtcNow());
        EffectivePermissionSet memberPermsB = CreateMemberReadPermissions(orgB, time.GetUtcNow());

        RequestContext ctxA = new()
        {
            OrganizationId = orgA,
            MemberId = aliceA,
            Permissions = memberPermsA,
            ConnectionKey = 10,
        };
        RequestContext ctxB = new()
        {
            OrganizationId = orgB,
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

        // Duplicate name (case-insensitive) in the same member/org returns Conflict.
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

        // Org B cannot see or delete Org A's label.
        SyncConversationLabelsResult syncB = await service.SyncLabelsAsync(ctxB).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, syncB.Status);
        Assert.Empty(syncB.Labels);

        OpStatus crossDelete = await service.DeleteLabelAsync(ctxB, created.Label.Id).ConfigureAwait(true);
        Assert.Equal(OpStatus.NotFound, crossDelete);

        // Org A directory listing returns only Org A active members (excludes Carol B).
        MemberAccountService accountService = new(
            identityStore,
            identityStore,
            identityStore,
            identityStore,
            realtime,
            time);
        (OpStatus dirStatus, IReadOnlyList<MemberRecord> dirMembers) = await accountService
            .ListOrganizationMembersAsync(ctxA)
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, dirStatus);
        Assert.Equal(2, dirMembers.Count);
        Assert.DoesNotContain(dirMembers, m => m.OrganizationId == orgB);
    }

    private static EffectivePermissionSet CreateMemberReadPermissions(OrganizationId orgId, DateTimeOffset now)
        => EffectivePermissionSet.FromDefinitions(
        [
            new OrganizationRoleDefinition
            {
                OrganizationId = orgId,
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
        OrganizationId orgId,
        MemberId memberId,
        string displayName,
        string email,
        TimeProvider time)
        => store.CreateProvisionedMemberAsync(
            orgId,
            new MemberRecord
            {
                OrganizationId = orgId,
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
                OrganizationId = orgId,
                Id = Guid.CreateVersion7(),
                ActorMemberId = memberId,
                TargetMemberId = memberId,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = time.GetUtcNow(),
            });

    private sealed class StubRealtimePublisher : IRealtimePublisher
    {
        public List<(OrganizationId OrgId, MemberId MemberId, IReadOnlyList<ConversationLabelRecord> Labels)> LabelPushes { get; } = [];

        public Task JoinAuthenticatedGroupsAsync(ulong connectionKey, OrganizationId organizationId, MemberId memberId, CancellationToken ct = default) => Task.CompletedTask;
        public Task JoinRoomGroupsAsync(ulong connectionKey, OrganizationId organizationId, IReadOnlyList<RoomId> roomIds, CancellationToken ct = default) => Task.CompletedTask;
        public Task AddMemberToRoomGroupAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, CancellationToken ct = default) => Task.CompletedTask;
        public Task RemoveMemberFromRoomGroupAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, CancellationToken ct = default) => Task.CompletedTask;
        public Task PublishRoomMessageChangedAsync(OrganizationId organizationId, MessageRecord message, RoomTimelineEventKind kind, ulong? excludeConnectionKey = null, CancellationToken ct = default) => Task.CompletedTask;

        public Task PublishRoomMessageCreatedAsync(OrganizationId organizationId, MessageRecord message, ulong? excludeConnectionKey = null, CancellationToken ct = default) => Task.CompletedTask;
        public Task PublishRoomListChangedAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, RoomListChangeKind changeKind, long lastReadSeq = 0, int mentionCount = 0, int metadataVersion = 0, CancellationToken ct = default) => Task.CompletedTask;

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
        public Task PublishContactsChangedAsync(OrganizationId organizationId, MemberId memberId, ContactsChangeKind changeKind, Guid subjectId, CancellationToken ct = default) => Task.CompletedTask;
        public Task DisconnectMemberAsync(OrganizationId organizationId, MemberId memberId, SessionRevokeReason reason, CancellationToken ct = default) => Task.CompletedTask;
        public Task NotifyMemberPermissionsChangedAsync(OrganizationId organizationId, MemberId memberId, EffectivePermissionSet permissions, int permissionEpoch, CancellationToken ct = default) => Task.CompletedTask;
    }
}

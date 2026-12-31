// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence.Chat;
using Nx.Abstractions.Realtime;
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

/// <summary>Who hears of a saved room change when the request that made it is cancelled.</summary>
public sealed class RoomModerationNoticeTests
{
    [Fact]
    public async Task RequestCancelledAfterTheSave_EveryMemberStillHearsOfTheChange()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 31, 9, 0, 0, TimeSpan.Zero));
        InMemoryIdentityStore identity = new();
        InMemoryChatStore chat = new(time, identity);
        OrganizationId organization = OrganizationId.NewVersion7();
        MemberId owner = MemberId.NewVersion7();
        MemberId member = MemberId.NewVersion7();
        RoomRecord room = new()
        {
            OrganizationId = organization,
            Id = RoomId.NewVersion7(),
            Kind = RoomKind.PrivateChannel,
            Name = "room",
            CreatedBy = owner,
            CreatedAt = time.GetUtcNow(),
        };
        RoomMemberRecord[] members =
        [
            new() { OrganizationId = organization, RoomId = room.Id, MemberId = owner, Role = RoomMemberRole.Owner },
            new() { OrganizationId = organization, RoomId = room.Id, MemberId = member, Role = RoomMemberRole.Member },
        ];
        await identity.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = organization,
            Slug = "notice",
            Name = "Test Organization",
            Status = OrganizationStatus.Active,
            CreatedAt = time.GetUtcNow(),
        }).ConfigureAwait(true);
        await identity.CreateProvisionedMemberAsync(
            organization,
            new MemberRecord
            {
                OrganizationId = organization,
                Id = owner,
                DisplayName = "Owner",
                EmailNormalized = "owner@nx.vn",
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                PasswordHash = "test-hash",
                CreatedAt = time.GetUtcNow(),
            },
            Array.Empty<MemberRoleAssignment>(),
            new AuditLogEntry
            {
                OrganizationId = organization,
                Id = Guid.CreateVersion7(),
                ActorMemberId = owner,
                TargetMemberId = owner,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = time.GetUtcNow(),
            }).ConfigureAwait(true);
        chat.SeedRoom(room, members);

        using CancellationTokenSource request = new();
        IRoomModerationStore moderation = Substitute.For<IRoomModerationStore>();
        _ = moderation.SetRoomSharingBlockedAsync(organization, room.Id, true, Arg.Any<CancellationToken>())
            .Returns(async Task<RoomRecord?> (_) =>
            {
                await request.CancelAsync().ConfigureAwait(false);
                return room;
            });
        IRoomStore rooms = Substitute.For<IRoomStore>();
        _ = rooms.ListRoomMembersAsync(organization, room.Id, Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<CancellationToken>().IsCancellationRequested
                ? Task.FromCanceled<IReadOnlyList<RoomMemberRecord>>(call.Arg<CancellationToken>())
                : Task.FromResult<IReadOnlyList<RoomMemberRecord>>(members));
        IChatRealtimeNotifier notifier = Substitute.For<IChatRealtimeNotifier>();
        RoomModerationService service = new(
            rooms, chat, moderation, Substitute.For<IRealtimeGroupManager>(), notifier, time, new InMemoryStorageObjectStore());
        RequestContext context = new(
            organization,
            owner,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            OrganizationRole.Member,
            OrganizationCapabilities.None,
            EffectivePermissionSet.FromDefinitions(SystemRoleCatalog.CreateSystemRoles(organization, time.GetUtcNow())),
            1,
            42,
            CancellationToken.None);

        Assert.Equal(OpStatus.Ok, await service.SetRoomSharingBlockedAsync(context, room.Id, true, request.Token).ConfigureAwait(true));

        foreach (MemberId id in new[] { owner, member })
        {
            await notifier.Received(1).PublishRoomListChangedAsync(
                organization, id, room.Id, RoomListChangeKind.MetadataUpdated, ct: CancellationToken.None).ConfigureAwait(true);
        }
    }
}

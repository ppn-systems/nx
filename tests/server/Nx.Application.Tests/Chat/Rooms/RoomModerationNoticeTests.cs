// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Abstractions.Realtime;
using Nx.Application.Chat.Rooms;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Server.TestDoubles.Chat;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Chat.Rooms;

/// <summary>Who hears of a saved room or member change when the request that made it is cancelled.</summary>
public sealed class RoomModerationNoticeTests : IDisposable
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 31, 9, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryChatStore _chat;
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly MemberId _owner = MemberId.NewVersion7();
    private readonly MemberId _member = MemberId.NewVersion7();
    private readonly RoomId _room = RoomId.NewVersion7();
    private readonly CancellationTokenSource _request = new();
    private readonly IRoomStore _rooms = Substitute.For<IRoomStore>();
    private readonly IRoomModerationStore _moderation = Substitute.For<IRoomModerationStore>();
    private readonly IConnectionGroupMembership _groups = Substitute.For<IConnectionGroupMembership>();
    private readonly IChatRealtimeNotifier _notifier = Substitute.For<IChatRealtimeNotifier>();

    public RoomModerationNoticeTests() => _chat = new InMemoryChatStore(_time, _identity);

    public void Dispose() => _request.Dispose();

    [Fact]
    public async Task SettingSaved_RequestCancelled_EveryMemberStillHearsOfTheChange()
    {
        (RoomRecord room, RoomMemberRecord[] members) = await this.SeedAsync().ConfigureAwait(true);
        _ = _moderation.SetRoomSharingBlockedAsync(_organization, _room, true, Arg.Any<CancellationToken>())
            .Returns(async Task<RoomRecord?> (_) =>
            {
                await _request.CancelAsync().ConfigureAwait(false);
                return room;
            });
        _ = _rooms.ListRoomMembersAsync(_organization, _room, Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<CancellationToken>().IsCancellationRequested
                ? Task.FromCanceled<IReadOnlyList<RoomMemberRecord>>(call.Arg<CancellationToken>())
                : Task.FromResult<IReadOnlyList<RoomMemberRecord>>(members));

        OpStatus status = await this.Service()
            .SetRoomSharingBlockedAsync(this.Owner(), _room, true, _request.Token)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        foreach (MemberId id in new[] { _owner, _member })
        {
            await _notifier.Received(1).PublishRoomListChangedAsync(
                _organization, id, _room, RoomListChangeKind.MetadataUpdated, ct: CancellationToken.None).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task MemberRemoved_RequestCancelled_EveryNoticeStillGoesOut()
    {
        (_, RoomMemberRecord[] members) = await this.SeedAsync().ConfigureAwait(true);
        _ = _rooms.GetRoomMemberAsync(_organization, _room, _member, Arg.Any<CancellationToken>()).Returns(members[1]);
        _ = _moderation.RemoveRoomMemberAsync(_organization, _room, _member, Arg.Any<CancellationToken>())
            .Returns(async Task<(bool, RoomInvitationId)> (_) =>
            {
                await _request.CancelAsync().ConfigureAwait(false);
                return (true, RoomInvitationId.NewVersion7());
            });
        RequestContext context = this.Owner();

        OpStatus status = await this.Service()
            .RemoveRoomMemberAsync(context, _room, _member, _request.Token)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        await _groups.Received(1).RemoveMemberFromRoomGroupAsync(_organization, _member, _room, CancellationToken.None).ConfigureAwait(true);
        await _notifier.Received(1).PublishRoomListChangedAsync(
            _organization, _member, _room, RoomListChangeKind.Left, ct: CancellationToken.None).ConfigureAwait(true);
        await _notifier.Received(1).PublishRoomMembersChangedAsync(_organization, _room, context.ConnectionKey, CancellationToken.None).ConfigureAwait(true);
        await _notifier.Received(1).PublishContactsChangedAsync(_organization, _member, CancellationToken.None).ConfigureAwait(true);
    }

    [Fact]
    public async Task RoleSaved_RequestCancelled_EveryNoticeStillGoesOut()
    {
        (_, RoomMemberRecord[] members) = await this.SeedAsync().ConfigureAwait(true);
        _ = _rooms.GetRoomMemberAsync(_organization, _room, _member, Arg.Any<CancellationToken>()).Returns(members[1]);
        _ = _moderation.SetRoomMemberRoleAsync(_organization, _room, _member, RoomMemberRole.Moderator, Arg.Any<CancellationToken>())
            .Returns(async Task<bool> (_) =>
            {
                await _request.CancelAsync().ConfigureAwait(false);
                return true;
            });
        RequestContext context = this.Owner();

        OpStatus status = await this.Service()
            .SetRoomMemberRoleAsync(context, _room, _member, RoomMemberRole.Moderator, _request.Token)
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        await _notifier.Received(1).PublishRoomListChangedAsync(
            _organization, _member, _room, RoomListChangeKind.MetadataUpdated, ct: CancellationToken.None).ConfigureAwait(true);
        await _notifier.Received(1).PublishRoomMembersChangedAsync(_organization, _room, context.ConnectionKey, CancellationToken.None).ConfigureAwait(true);
    }

    private RoomModerationService Service()
        => new(_rooms, _chat, _moderation, _groups, _notifier, _time, new InMemoryStorageObjectStore());

    private async Task<(RoomRecord Room, RoomMemberRecord[] Members)> SeedAsync()
    {
        RoomRecord room = new()
        {
            OrganizationId = _organization,
            Id = _room,
            Kind = RoomKind.PrivateChannel,
            Name = "room",
            CreatedBy = _owner,
            CreatedAt = _time.GetUtcNow(),
        };
        RoomMemberRecord[] members =
        [
            new() { OrganizationId = _organization, RoomId = _room, MemberId = _owner, Role = RoomMemberRole.Owner },
            new() { OrganizationId = _organization, RoomId = _room, MemberId = _member, Role = RoomMemberRole.Member },
        ];
        await _identity.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = _organization,
            Slug = "notice",
            Name = "Test Organization",
            Status = OrganizationStatus.Active,
            CreatedAt = _time.GetUtcNow(),
        }).ConfigureAwait(true);
        await _identity.CreateProvisionedMemberAsync(
            _organization,
            new MemberRecord
            {
                OrganizationId = _organization,
                Id = _owner,
                DisplayName = "Owner",
                EmailNormalized = "owner@nx.vn",
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                PasswordHash = "test-hash",
                CreatedAt = _time.GetUtcNow(),
            },
            Array.Empty<MemberRoleAssignment>(),
            new AuditLogEntry
            {
                OrganizationId = _organization,
                Id = Guid.CreateVersion7(),
                ActorMemberId = _owner,
                TargetMemberId = _owner,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = _time.GetUtcNow(),
            }).ConfigureAwait(true);
        _chat.SeedRoom(room, members);
        return (room, members);
    }

    private RequestContext Owner()
        => new(
            _organization,
            _owner,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            OrganizationRole.Member,
            OrganizationCapabilities.None,
            EffectivePermissionSet.FromDefinitions(SystemRoleCatalog.CreateSystemRoles(_organization, _time.GetUtcNow())),
            1,
            42,
            CancellationToken.None);
}

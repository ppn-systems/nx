// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Context;
using Nx.Abstractions.Realtime;
using Nx.Application.Chat.Rooms;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Chat.Messages;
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

namespace Nx.Application.Tests.Chat.Messages;

/// <summary>Who may clear a room's history for everybody, and who hears of it.</summary>
public sealed class ClearForEveryoneServiceTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 25, 9, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryChatStore _chat;
    private readonly IChatRealtimeNotifier _notifier = Substitute.For<IChatRealtimeNotifier>();
    private readonly RoomModerationService _service;
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();

    public ClearForEveryoneServiceTests()
    {
        _chat = new InMemoryChatStore(_time, _identity);
        _service = new RoomModerationService(
            _chat, _chat, _chat, Substitute.For<IConnectionGroupMembership>(), _notifier, _time, new InMemoryStorageObjectStore());
    }

    [Theory]
    [InlineData(RoomKind.PublicChannel, RoomMemberRole.Owner, OrganizationRole.Member, false, OpStatus.Ok)]
    [InlineData(RoomKind.PrivateChannel, RoomMemberRole.Owner, OrganizationRole.Member, false, OpStatus.Ok)]
    [InlineData(RoomKind.PrivateChannel, RoomMemberRole.Member, OrganizationRole.Admin, false, OpStatus.Ok)]
    [InlineData(RoomKind.PrivateChannel, RoomMemberRole.Member, OrganizationRole.Owner, false, OpStatus.Ok)]
    [InlineData(RoomKind.PrivateChannel, null, OrganizationRole.Admin, false, OpStatus.Ok)]
    [InlineData(RoomKind.PrivateChannel, RoomMemberRole.Member, OrganizationRole.Member, false, OpStatus.Forbidden)]
    [InlineData(RoomKind.PrivateChannel, RoomMemberRole.Moderator, OrganizationRole.Member, false, OpStatus.Forbidden)]
    [InlineData(RoomKind.PrivateChannel, null, OrganizationRole.Member, false, OpStatus.NotFound)]
    [InlineData(RoomKind.PublicChannel, null, OrganizationRole.Member, false, OpStatus.Forbidden)]
    [InlineData(RoomKind.Direct, RoomMemberRole.Member, OrganizationRole.Member, false, OpStatus.Ok)]
    [InlineData(RoomKind.Direct, RoomMemberRole.Member, OrganizationRole.Owner, false, OpStatus.Ok)]
    [InlineData(RoomKind.Direct, null, OrganizationRole.Owner, false, OpStatus.NotFound)]
    [InlineData(RoomKind.Direct, null, OrganizationRole.Admin, false, OpStatus.NotFound)]
    [InlineData(RoomKind.Direct, null, OrganizationRole.Member, false, OpStatus.NotFound)]
    [InlineData(RoomKind.Direct, RoomMemberRole.Member, OrganizationRole.Member, true, OpStatus.Forbidden)]
    [InlineData(RoomKind.PublicChannel, RoomMemberRole.Owner, OrganizationRole.Owner, true, OpStatus.Forbidden)]
    public void Rule_ByRoomKindAndRole(RoomKind kind, RoomMemberRole? roomRole, OrganizationRole organizationRole, bool closed, OpStatus expected)
    {
        RoomRecord room = new()
        {
            OrganizationId = _organization,
            Id = RoomId.NewVersion7(),
            Kind = kind,
            CreatedBy = MemberId.NewVersion7(),
            LastSeq = 5,
            ClosedAt = closed ? _time.GetUtcNow() : null,
        };
        RoomMemberRecord? membership = roomRole is { } role
            ? new RoomMemberRecord { OrganizationId = _organization, RoomId = room.Id, MemberId = MemberId.NewVersion7(), Role = role }
            : null;

        Assert.Equal(expected, RoomAuthorizer.ResolveClearHistoryForEveryone(organizationRole, room, membership, 5));
    }

    [Fact]
    public async Task Clear_TellsEveryMember_LeavingOutTheAskingConnection_AndPostsTheSystemLine()
    {
        (RoomId room, MemberId owner, MemberId member) = this.Seed();
        RequestContext context = this.Context(owner, OrganizationRole.Member);

        Assert.Equal(OpStatus.Ok, await _service.ClearHistoryForEveryoneAsync(context, room, 3).ConfigureAwait(true));

        foreach (MemberId id in new[] { owner, member })
        {
            await _notifier.Received(1).PublishRoomHistoryHiddenAsync(_organization, id, room, context.ConnectionKey, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }

        await _notifier.Received(1).PublishRoomMessageCreatedAsync(
            _organization,
            Arg.Is<MessageRecord>(m => m.Body == RoomSystemEventCodes.HistoryCleared && m.SenderId == owner && m.RoomSeq == 4),
            null,
            Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Clear_ThatChangesNothing_AndARefusedOne_TellNobody()
    {
        (RoomId room, MemberId owner, MemberId member) = this.Seed();

        Assert.Equal(OpStatus.Ok, await _service.ClearHistoryForEveryoneAsync(this.Context(owner, OrganizationRole.Member), room, 0).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, await _service.ClearHistoryForEveryoneAsync(this.Context(member, OrganizationRole.Member), room, 3).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await _service.ClearHistoryForEveryoneAsync(this.Context(owner, OrganizationRole.Member), room, 4).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await _service.ClearHistoryForEveryoneAsync(this.Context(owner, OrganizationRole.Member), room, -1).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await _service.ClearHistoryForEveryoneAsync(this.Context(owner, OrganizationRole.Member), RoomId.Empty, 1).ConfigureAwait(true));

        Assert.Empty(_notifier.ReceivedCalls());
    }

    private (RoomId Room, MemberId Owner, MemberId Member) Seed()
    {
        DateTimeOffset now = _time.GetUtcNow();
        _identity.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = _organization,
            Slug = "clear",
            Name = "Test Organization",
            Status = OrganizationStatus.Active,
            CreatedAt = now,
        }).GetAwaiter().GetResult();
        MemberId owner = this.SeedMember();
        MemberId member = this.SeedMember();
        RoomId room = RoomId.NewVersion7();
        _chat.SeedRoom(
            new RoomRecord
            {
                OrganizationId = _organization,
                Id = room,
                Kind = RoomKind.PrivateChannel,
                Name = "room",
                CreatedBy = owner,
                CreatedAt = now,
                LastSeq = 3,
                MemberCount = 2,
            },
            new RoomMemberRecord { OrganizationId = _organization, RoomId = room, MemberId = owner, Role = RoomMemberRole.Owner, JoinedAt = now },
            new RoomMemberRecord { OrganizationId = _organization, RoomId = room, MemberId = member, Role = RoomMemberRole.Member, JoinedAt = now });
        return (room, owner, member);
    }

    private MemberId SeedMember()
    {
        MemberId memberId = MemberId.NewVersion7();
        _identity.CreateProvisionedMemberAsync(
            _organization,
            new MemberRecord
            {
                OrganizationId = _organization,
                Id = memberId,
                DisplayName = "Member",
                EmailNormalized = $"{memberId.Value:N}@nx.vn",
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
                ActorMemberId = memberId,
                TargetMemberId = memberId,
                Action = Contracts.Identity.Audit.AuditAction.MemberProvisioned,
                CreatedAt = _time.GetUtcNow(),
            }).GetAwaiter().GetResult();
        return memberId;
    }

    private RequestContext Context(MemberId member, OrganizationRole role)
        => new(
            _organization,
            member,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            role,
            OrganizationCapabilities.None,
            EffectivePermissionSet.FromDefinitions(SystemRoleCatalog.CreateSystemRoles(_organization, _time.GetUtcNow())),
            1,
            42,
            CancellationToken.None);
}

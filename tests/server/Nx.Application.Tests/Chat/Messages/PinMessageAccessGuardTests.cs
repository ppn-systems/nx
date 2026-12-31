// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Abstractions.Realtime;
using Nx.Application.Chat.Rooms;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Chat.Messages;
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

namespace Nx.Application.Tests.Chat.Messages;

/// <summary>Pins that pinning a message uses the shared room-access guard (one lookup) and that removed members lose pin and typing access at once.</summary>
public sealed class PinMessageAccessGuardTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryChatStore _chat;
    private readonly IRoomAccessStore _access;
    private readonly IMessagePinStore _pins;
    private readonly IRoomPresenceNotifier _presenceNotifier;
    private readonly IChatRealtimeNotifier _notifier = Substitute.For<IChatRealtimeNotifier>();
    private readonly MessageHiddenMembers _hidden = new([MemberId.NewVersion7()]);
    private readonly RoomPreferenceService _preferences;
    private readonly RoomPresenceService _presence;
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private bool _organizationSeeded;

    public PinMessageAccessGuardTests()
    {
        _chat = new InMemoryChatStore(_time, _identity);
        _access = RoomAccessSubstitute.Create(_identity);
        _ = _access.GetRoomWithMembershipAsync(Arg.Any<OrganizationId>(), Arg.Any<RoomId>(), Arg.Any<MemberId>(), Arg.Any<CancellationToken>())
            .Returns(call => _chat.GetRoomWithMembershipAsync(call.ArgAt<OrganizationId>(0), call.ArgAt<RoomId>(1), call.ArgAt<MemberId>(2), call.ArgAt<CancellationToken>(3)));
        _pins = Substitute.For<IMessagePinStore>();
        _ = _pins.SetMessagePinnedAsync(Arg.Any<OrganizationId>(), Arg.Any<RoomId>(), Arg.Any<MessageId>(), Arg.Any<MemberId>(), Arg.Any<bool>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<MessagePinResult?>(new MessagePinResult(
                new MessageRecord
                {
                    OrganizationId = call.ArgAt<OrganizationId>(0),
                    RoomId = call.ArgAt<RoomId>(1),
                    Id = call.ArgAt<MessageId>(2),
                    SenderId = call.ArgAt<MemberId>(3),
                },
                _hidden)));
        _presenceNotifier = Substitute.For<IRoomPresenceNotifier>();
        _preferences = new RoomPreferenceService(_access, _chat, _pins, _chat, _identity, _notifier, _time);
        _presence = new RoomPresenceService(_chat, _access, _presenceNotifier);
    }

    [Fact]
    public async Task PinMessage_Member_UsesOneRoomWithMembershipLookup_AndNeverReadsRoomOrMembershipSeparately()
    {
        (RoomId room, MemberId owner, MemberId _) = this.SeedRoom(RoomKind.PublicChannel);

        OpStatus status = await this.PinAsync(this.Context(owner), room).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        _ = await _access.Received(1).GetRoomWithMembershipAsync(_organization, room, owner, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.DoesNotContain(typeof(RoomPreferenceService).GetConstructors().Single().GetParameters(), p => p.ParameterType == typeof(IRoomStore));
    }

    [Fact]
    public async Task PinMessage_PublishesAChangeThatCarriesWhoMayNotSeeTheMessage_NeverANewMessage()
    {
        (RoomId room, MemberId owner, MemberId _) = this.SeedRoom(RoomKind.PublicChannel);

        Assert.Equal(OpStatus.Ok, await this.PinAsync(this.Context(owner), room).ConfigureAwait(true));

        // The kind on the wire is what a pin has always carried.
        await _notifier.Received(1).PublishRoomMessageChangedAsync(_organization, Arg.Any<MessageRecord>(), _hidden, RoomTimelineEventKind.MessageCreated, null, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        await _notifier.DidNotReceive().PublishRoomMessageCreatedAsync(Arg.Any<OrganizationId>(), Arg.Any<MessageRecord>(), Arg.Any<ulong?>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task PinMessage_NonMemberPublicRoom_ReturnsForbiddenAndNeverCallsPinStore()
    {
        (RoomId room, MemberId _, MemberId _) = this.SeedRoom(RoomKind.PublicChannel);
        MemberId outsider = this.SeedMember("Outsider");

        Assert.Equal(OpStatus.Forbidden, await this.PinAsync(this.Context(outsider), room).ConfigureAwait(true));
        await this.AssertPinStoreNotCalledAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task PinMessage_UnknownRoom_ReturnsNotFound()
    {
        (RoomId _, MemberId owner, MemberId _) = this.SeedRoom(RoomKind.PublicChannel);

        Assert.Equal(OpStatus.NotFound, await this.PinAsync(this.Context(owner), RoomId.NewVersion7()).ConfigureAwait(true));
        await this.AssertPinStoreNotCalledAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task PinMessage_InactiveCaller_ReturnsForbiddenWithoutAccessLookup()
    {
        (RoomId room, MemberId _, MemberId _) = this.SeedRoom(RoomKind.PublicChannel);
        MemberId inactive = this.SeedMember("Inactive", MemberStatus.Disabled);

        Assert.Equal(OpStatus.Forbidden, await this.PinAsync(this.Context(inactive), room).ConfigureAwait(true));
        _ = await _access.DidNotReceive().GetRoomWithMembershipAsync(Arg.Any<OrganizationId>(), Arg.Any<RoomId>(), Arg.Any<MemberId>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        await this.AssertPinStoreNotCalledAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task PinMessage_CrossOrganizationRoom_ReturnsNotFound()
    {
        (RoomId room, MemberId _, MemberId _) = this.SeedRoom(RoomKind.PublicChannel);
        OrganizationId other = OrganizationId.NewVersion7();
        MemberId foreign = this.SeedMember("Foreign", MemberStatus.Active, other);

        Assert.Equal(OpStatus.NotFound, await this.PinAsync(this.Context(other, foreign), room).ConfigureAwait(true));
        _ = await _access.Received(1).GetRoomWithMembershipAsync(other, room, foreign, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await _access.DidNotReceive().GetRoomWithMembershipAsync(_organization, Arg.Any<RoomId>(), Arg.Any<MemberId>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        await this.AssertPinStoreNotCalledAsync().ConfigureAwait(true);
    }

    [Theory]
    [InlineData(RoomKind.PrivateChannel, OpStatus.NotFound)]
    [InlineData(RoomKind.PublicChannel, OpStatus.Forbidden)]
    public async Task PinMessage_AfterLeavingRoom_IsNotAllowed(RoomKind kind, OpStatus expected)
    {
        (RoomId room, MemberId _, MemberId peer) = this.SeedRoom(kind);
        Assert.True((await _chat.LeaveRoomAsync(_organization, room, peer).ConfigureAwait(true)).Removed);

        Assert.Equal(expected, await this.PinAsync(this.Context(peer), room).ConfigureAwait(true));
        await this.AssertPinStoreNotCalledAsync().ConfigureAwait(true);
    }

    [Theory]
    [InlineData(RoomKind.PrivateChannel, OpStatus.NotFound)]
    [InlineData(RoomKind.PublicChannel, OpStatus.Forbidden)]
    public async Task SetTyping_AfterLeavingRoom_IsNotAllowedAndPublishesNothing(RoomKind kind, OpStatus expected)
    {
        (RoomId room, MemberId _, MemberId peer) = this.SeedRoom(kind);
        Assert.Equal(OpStatus.Ok, await _presence.SetTypingAsync(this.Context(peer), room, true, null).ConfigureAwait(true));
        _presenceNotifier.ClearReceivedCalls();
        Assert.True((await _chat.LeaveRoomAsync(_organization, room, peer).ConfigureAwait(true)).Removed);

        Assert.Equal(expected, await _presence.SetTypingAsync(this.Context(peer), room, true, null).ConfigureAwait(true));
        await _presenceNotifier.DidNotReceive().PublishTypingAsync(Arg.Any<OrganizationId>(), Arg.Any<RoomId>(), Arg.Any<MemberId>(), Arg.Any<bool>(), Arg.Any<ulong?>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    private Task<OpStatus> PinAsync(RequestContext context, RoomId room)
        => _preferences.SetMessagePinnedAsync(context, room, MessageId.NewVersion7(), true);

    private async Task AssertPinStoreNotCalledAsync()
        => _ = await _pins.DidNotReceive().SetMessagePinnedAsync(Arg.Any<OrganizationId>(), Arg.Any<RoomId>(), Arg.Any<MessageId>(), Arg.Any<MemberId>(), Arg.Any<bool>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);

    private (RoomId Room, MemberId Owner, MemberId Peer) SeedRoom(RoomKind kind)
    {
        DateTimeOffset now = _time.GetUtcNow();
        RoomId room = RoomId.NewVersion7();
        MemberId owner = this.SeedMember("Owner");
        MemberId peer = this.SeedMember("Peer");
        _chat.SeedRoom(
            new RoomRecord
            {
                OrganizationId = _organization,
                Id = room,
                Kind = kind,
                Name = "room",
                CreatedBy = owner,
                CreatedAt = now,
                MemberCount = 2,
            },
            [
                new RoomMemberRecord { OrganizationId = _organization, RoomId = room, MemberId = owner, Role = RoomMemberRole.Owner, JoinedAt = now },
                new RoomMemberRecord { OrganizationId = _organization, RoomId = room, MemberId = peer, Role = RoomMemberRole.Member, JoinedAt = now },
            ]);
        return (room, owner, peer);
    }

    private MemberId SeedMember(string displayName, MemberStatus status = MemberStatus.Active, OrganizationId? organization = null)
    {
        OrganizationId tenant = organization ?? _organization;
        MemberId memberId = MemberId.NewVersion7();
        DateTimeOffset now = _time.GetUtcNow();
        bool seeded = tenant == _organization && _organizationSeeded;
        if (!seeded)
        {
            _identity.UpsertOrganizationAsync(new OrganizationRecord
            {
                Id = tenant,
                Slug = $"slug-{tenant.Value:N}",
                Name = "Test Organization",
                Status = OrganizationStatus.Active,
                CreatedAt = now,
                ChatReceiptsEnabled = true,
            }).GetAwaiter().GetResult();
            _identity.EnsureSystemRolesSeededAsync(tenant, SystemRoleCatalog.CreateSystemRoles(tenant, now)).GetAwaiter().GetResult();
            if (tenant == _organization)
            {
                _organizationSeeded = true;
            }
        }

        IReadOnlyList<OrganizationRoleDefinition> roles = _identity.ListOrganizationRolesAsync(tenant).GetAwaiter().GetResult();
        RoleId roleId = roles.First(r => string.Equals(r.Slug, SystemRoleCatalog.MemberSlug, StringComparison.Ordinal)).Id;
        _identity.CreateProvisionedMemberAsync(
            tenant,
            new MemberRecord
            {
                OrganizationId = tenant,
                Id = memberId,
                DisplayName = displayName,
                EmailNormalized = $"{memberId.Value:N}@nx.vn",
                Role = OrganizationRole.Member,
                Status = status,
                PasswordHash = "test-hash",
                CreatedAt = now,
            },
            [new MemberRoleAssignment(roleId, null)],
            new AuditLogEntry
            {
                OrganizationId = tenant,
                Id = Guid.CreateVersion7(),
                ActorMemberId = memberId,
                TargetMemberId = memberId,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = now,
            }).GetAwaiter().GetResult();
        return memberId;
    }

    private RequestContext Context(MemberId memberId, OrganizationId? organization = null)
        => this.Context(organization ?? _organization, memberId);

    private RequestContext Context(OrganizationId organization, MemberId memberId, OrganizationRole role = OrganizationRole.Member)
    {
        IReadOnlyList<OrganizationRoleDefinition> systemRoles = SystemRoleCatalog.CreateSystemRoles(organization, _time.GetUtcNow());
        OrganizationRoleDefinition[] assigned = [.. systemRoles.Where(r => string.Equals(r.Slug, SystemRoleCatalog.MemberSlug, StringComparison.Ordinal))];
        return new RequestContext(
            organization,
            memberId,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            role,
            OrganizationCapabilities.None,
            EffectivePermissionSet.FromDefinitions(assigned),
            1,
            1UL,
            CancellationToken.None);
    }
}

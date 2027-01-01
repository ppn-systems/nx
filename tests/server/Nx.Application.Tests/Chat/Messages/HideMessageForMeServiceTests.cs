// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Context;
using NSubstitute;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Abstractions.Realtime;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Server.TestDoubles.Chat;
using Nx.Server.TestDoubles.Identity;
using Xunit;

namespace Nx.Application.Tests.Chat.Messages;

/// <summary>DB-free evidence for <c>IRoomPreferenceService.HideMessageForMeAsync</c> outcomes.</summary>
public sealed class HideMessageForMeServiceTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryChatStore _chat;
    private readonly ChatTestServices _service;
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();

    public HideMessageForMeServiceTests()
    {
        _chat = new InMemoryChatStore(_time, _identity);
        _service = ChatTestServicesFactory.Create(_chat, _identity, Substitute.For<IRealtimePublisher>(), _time);
    }

    [Fact]
    public async Task Hide_ExistingMessage_ReturnsOk_AndIsIdempotent()
    {
        (RoomId room, MemberId member, MessageId message) = await this.SeedAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, await _service.HideMessageForMeAsync(this.Context(member), room, message).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await _service.HideMessageForMeAsync(this.Context(member), room, message).ConfigureAwait(true));
    }

    [Fact]
    public async Task Hide_NonMember_ReturnsNotFound()
    {
        (RoomId room, _, MessageId message) = await this.SeedAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, await _service.HideMessageForMeAsync(this.Context(MemberId.NewVersion7()), room, message).ConfigureAwait(true));
    }

    [Fact]
    public async Task Hide_UnknownMessage_ReturnsNotFound()
    {
        (RoomId room, MemberId member, _) = await this.SeedAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, await _service.HideMessageForMeAsync(this.Context(member), room, MessageId.NewVersion7()).ConfigureAwait(true));
    }

    [Fact]
    public async Task Hide_EmptyIds_ReturnInvalid()
    {
        (RoomId room, MemberId member, MessageId message) = await this.SeedAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, await _service.HideMessageForMeAsync(this.Context(member), default, message).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await _service.HideMessageForMeAsync(this.Context(member), room, default).ConfigureAwait(true));
    }

    private async Task<(RoomId Room, MemberId Member, MessageId Message)> SeedAsync()
    {
        DateTimeOffset now = _time.GetUtcNow();
        RoomId room = RoomId.NewVersion7();
        MemberId member = MemberId.NewVersion7();
        _chat.SeedRoom(
            new RoomRecord { OrganizationId = _organization, Id = room, Kind = RoomKind.PublicChannel, CreatedBy = member, CreatedAt = now, MemberCount = 1 },
            new RoomMemberRecord { OrganizationId = _organization, RoomId = room, MemberId = member, Role = RoomMemberRole.Owner, JoinedAt = now });
        ChatStoreAppendResult sent = await _chat.AppendMessageAsync(
            _organization,
            new ChatStoreAppendRequest
            {
                RoomId = room,
                CandidateMessageId = MessageId.NewVersion7(),
                SenderId = member,
                ClientMessageId = Guid.CreateVersion7(),
                Kind = MessageKind.User,
                Body = "hello",
                MentionIds = [],
                NowUtc = now,
            }).ConfigureAwait(true);
        Assert.Equal(ChatStoreAppendStatus.Appended, sent.Status);
        return (room, member, sent.Message!.Id);
    }

    private RequestContext Context(MemberId memberId)
    {
        IReadOnlyList<OrganizationRoleDefinition> systemRoles = SystemRoleCatalog.CreateSystemRoles(_organization, _time.GetUtcNow());
        OrganizationRoleDefinition[] assigned = [.. systemRoles.Where(static r => string.Equals(r.Slug, SystemRoleCatalog.MemberSlug, StringComparison.Ordinal))];
        return new RequestContext(
            _organization,
            memberId,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            OrganizationRole.Member,
            OrganizationCapabilities.None,
            EffectivePermissionSet.FromDefinitions(assigned),
            1,
            1UL,
            CancellationToken.None);
    }
}

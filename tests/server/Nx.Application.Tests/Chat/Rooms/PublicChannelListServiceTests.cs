// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using NSubstitute;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Abstractions.Realtime;
using Nx.Application.Chat.Rooms;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Server.TestDoubles.Chat;
using Nx.Server.TestDoubles.Identity;
using Xunit;

namespace Nx.Application.Tests.Chat.Rooms;

/// <summary>Who may read the list of public channels, and how much of it one request gives.</summary>
public sealed class PublicChannelListServiceTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero));
    private readonly InMemoryChatStore _chat;
    private readonly IMemberDirectoryReader _directory = Substitute.For<IMemberDirectoryReader>();
    private readonly RoomMembershipService _service;
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly MemberId _caller = MemberId.NewVersion7();

    public PublicChannelListServiceTests()
    {
        _chat = new InMemoryChatStore(_time, new InMemoryIdentityStore());
        _service = new RoomMembershipService(
            _chat,
            _chat,
            _directory,
            Substitute.For<IConnectionGroupMembership>(),
            Substitute.For<IChatRealtimeNotifier>(),
            _time);
    }

    [Fact]
    public async Task List_WithoutThePermission_IsForbidden()
    {
        this.SeedCaller(MemberStatus.Active);
        await this.SeedChannelsAsync(1).ConfigureAwait(true);

        (OpStatus status, IReadOnlyList<PublicChannelRecord> channels, bool hasMore) =
            await _service.ListPublicChannelsAsync(this.Context(Permissions.ChatMessagePost), string.Empty, RoomId.Empty, 50).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, status);
        Assert.Empty(channels);
        Assert.False(hasMore);
    }

    [Fact]
    public async Task List_ForADisabledCaller_IsForbidden()
    {
        this.SeedCaller(MemberStatus.Disabled);
        await this.SeedChannelsAsync(1).ConfigureAwait(true);

        (OpStatus status, IReadOnlyList<PublicChannelRecord> channels, _) =
            await _service.ListPublicChannelsAsync(this.Context(Permissions.ChatChannelJoinPublic), string.Empty, RoomId.Empty, 50).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, status);
        Assert.Empty(channels);
    }

    [Theory]
    [InlineData(500)]
    [InlineData(0)]
    public async Task List_GivesAtMostFiftyChannels_AndSaysThatMoreFollow(int limit)
    {
        this.SeedCaller(MemberStatus.Active);
        await this.SeedChannelsAsync(51).ConfigureAwait(true);
        RequestContext context = this.Context(Permissions.ChatChannelJoinPublic);

        (OpStatus status, IReadOnlyList<PublicChannelRecord> first, bool hasMore) =
            await _service.ListPublicChannelsAsync(context, string.Empty, RoomId.Empty, limit).ConfigureAwait(true);
        (_, IReadOnlyList<PublicChannelRecord> rest, bool more) =
            await _service.ListPublicChannelsAsync(context, string.Empty, first[^1].RoomId, limit).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal(50, first.Count);
        Assert.True(hasMore);
        Assert.Equal("group 50", Assert.Single(rest).Name);
        Assert.False(more);
    }

    private void SeedCaller(MemberStatus status)
        => _ = _directory.GetMemberAsync(_organization, _caller, Arg.Any<CancellationToken>()).Returns(new MemberRecord
        {
            OrganizationId = _organization,
            Id = _caller,
            DisplayName = "Caller",
            EmailNormalized = "caller@nx.vn",
            Role = OrganizationRole.Member,
            Status = status,
            PasswordHash = "test-hash",
            CreatedAt = _time.GetUtcNow(),
        });

    private async Task SeedChannelsAsync(int count)
    {
        for (int i = 0; i < count; i++)
        {
            RoomId roomId = RoomId.NewVersion7();
            _ = await _chat.CreateChannelAsync(
                _organization,
                new RoomRecord
                {
                    OrganizationId = _organization,
                    Id = roomId,
                    Kind = RoomKind.PublicChannel,
                    Name = $"group {i:D2}",
                    CreatedBy = _caller,
                    CreatedAt = _time.GetUtcNow(),
                },
                []).ConfigureAwait(false);
        }
    }

    private RequestContext Context(string permission)
    {
        OrganizationRoleDefinition role = new()
        {
            Id = RoleId.NewVersion7(),
            OrganizationId = _organization,
            Slug = "custom",
            DisplayName = "Custom",
            Priority = 10,
            AuthorityTier = PermissionLevel.GUEST,
            Permissions = [permission],
        };
        return new RequestContext(
            _organization,
            _caller,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            OrganizationRole.Member,
            OrganizationCapabilities.None,
            EffectivePermissionSet.FromDefinitions([role]),
            1,
            1UL,
            CancellationToken.None);
    }
}

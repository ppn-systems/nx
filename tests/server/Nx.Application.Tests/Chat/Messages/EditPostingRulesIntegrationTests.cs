// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Abstractions.Realtime;
using Nx.Application.Chat.Messages;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Infrastructure.Persistence.Chat.Messages;
using Xunit;

namespace Nx.Application.Tests.Chat.Messages;

/// <summary>An edit follows the posting rules of a send, including when they change between the service check and the store write.</summary>
[Trait("Category", "Integration")]
public sealed class EditPostingRulesIntegrationTests : IAsyncLifetime
{
    private const string Body = "original text";

    private readonly IChatRealtimeNotifier _notifier = Substitute.For<IChatRealtimeNotifier>();

    private SendPathHarness _db = null!;
    private PostgresMessageMutationStore _store = null!;
    private OrganizationId _organization;
    private MemberId _owner;
    private MemberId _author;
    private RoomId _channel;

    public enum Change
    {
        ModeratorsOnly,
        SendPermissionRemoved,
        MemberRemoved,
        RoomArchived,
        DirectStranger,
    }

    public async Task InitializeAsync()
    {
        _db = await SendPathHarness.StartAsync().ConfigureAwait(false);
        _store = new PostgresMessageMutationStore(_db.Runtime);
        (_organization, List<MemberId> members) = await _db.SeedOrganizationAsync("editrules", 2).ConfigureAwait(false);
        _owner = members[0];
        _author = members[1];
        _channel = await _db.CreateChannelAsync(_organization, RoomKind.PrivateChannel, _owner, members).ConfigureAwait(false);
    }

    public async Task DisposeAsync() => await _db.DisposeAsync().ConfigureAwait(false);

    [Theory]
    [InlineData(Change.ModeratorsOnly)]
    [InlineData(Change.SendPermissionRemoved)]
    [InlineData(Change.MemberRemoved)]
    [InlineData(Change.RoomArchived)]
    [InlineData(Change.DirectStranger)]
    public async Task EditMessage_RuleChangedAfterTheServiceCheck_IsRefusedUnderTheLock(Change change)
    {
        RoomId room = await this.RoomForAsync(change).ConfigureAwait(true);
        MessageId id = await this.AppendAsync(room, _author).ConfigureAwait(true);

        // The service reads the room first; the rule changes before the store takes the lock.
        IMessageMutationStore racing = Substitute.For<IMessageMutationStore>();
        _ = racing.EditMessageAsync(default, default, default, default, default!, default, default).ReturnsForAnyArgs(async call =>
        {
            await this.ApplyAsync(change, room).ConfigureAwait(false);
            return await _store.EditMessageAsync(
                call.ArgAt<OrganizationId>(0),
                call.ArgAt<RoomId>(1),
                call.ArgAt<MessageId>(2),
                call.ArgAt<MemberId>(3),
                call.ArgAt<string>(4),
                call.ArgAt<DateTimeOffset>(5),
                call.ArgAt<CancellationToken>(6)).ConfigureAwait(false);
        });

        OpStatus status = await this.EditAsync(racing, room, _author).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, status);
        await this.AssertUntouchedAsync(room, id).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(Change.ModeratorsOnly)]
    [InlineData(Change.SendPermissionRemoved)]
    [InlineData(Change.DirectStranger)]
    public async Task EditMessage_AlreadyBlocked_IsRefusedWithoutAHole(Change change)
    {
        RoomId room = await this.RoomForAsync(change).ConfigureAwait(true);
        MessageId id = await this.AppendAsync(room, _author).ConfigureAwait(true);
        await this.ApplyAsync(change, room).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, await this.EditAsync(_store, room, _author).ConfigureAwait(true));
        await this.AssertUntouchedAsync(room, id).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(Change.ModeratorsOnly)]
    [InlineData(Change.SendPermissionRemoved)]
    public async Task EditMessage_ByTheOwnerOfARestrictedRoom_Succeeds(Change change)
    {
        _ = await this.AppendAsync(_channel, _owner).ConfigureAwait(true);
        await this.ApplyAsync(change, _channel).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, await this.EditAsync(_store, _channel, _owner).ConfigureAwait(true));
    }

    [Fact]
    public async Task EditMessage_ByAFriendInADirectRoom_Succeeds()
    {
        RoomId room = await this.RoomForAsync(Change.DirectStranger).ConfigureAwait(true);
        _ = await this.AppendAsync(room, _author).ConfigureAwait(true);
        await this.ApplyAsync(Change.DirectStranger, room).ConfigureAwait(true);
        (MemberId low, MemberId high) = ChatDomainPolicy.OrderDirectPairCanonical(_owner, _author);
        await this.ExecAsync("INSERT INTO friendship (organization_id, member_low_id, member_high_id, created_at) VALUES ($1, $2, $3, now())", _organization.Value, low.Value, high.Value).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, await this.EditAsync(_store, room, _author).ConfigureAwait(true));
    }

    private async Task<RoomId> RoomForAsync(Change change)
        => change == Change.DirectStranger
            ? await _db.OpenDirectAsync(_organization, _author, _owner).ConfigureAwait(false)
            : _channel;

    private async Task<MessageId> AppendAsync(RoomId room, MemberId sender)
        => (await _db.Timeline.AppendMessageAsync(_organization, _db.Request(room, sender, Body)).ConfigureAwait(false)).Message!.Id;

    private Task ApplyAsync(Change change, RoomId room) => change switch
    {
        Change.ModeratorsOnly => this.ExecAsync("UPDATE room SET post_policy = $2 WHERE id = $1", room.Value, (short)RoomPostPolicy.ModeratorsOnly),
        Change.SendPermissionRemoved => this.ExecAsync("UPDATE room SET member_permissions = $2 WHERE id = $1", room.Value, (int)(RoomMemberPermissions.All & ~RoomMemberPermissions.SendMessages)),
        Change.MemberRemoved => this.ExecAsync("DELETE FROM room_member WHERE room_id = $1 AND member_id = $2", room.Value, _author.Value),
        Change.RoomArchived => this.ExecAsync("UPDATE room SET archived_at = now() WHERE id = $1", room.Value),
        Change.DirectStranger => this.ExecAsync("UPDATE member SET allow_stranger_messages = false WHERE id = $1", _owner.Value),
        _ => throw new ArgumentOutOfRangeException(nameof(change)),
    };

    private async Task ExecAsync(string sql, params object[] args) => _ = await _db.AdminRowsAsync(sql, args).ConfigureAwait(false);

    private async Task<OpStatus> EditAsync(IMessageMutationStore store, RoomId room, MemberId actor)
    {
        RoomMessageActionService service = new(_db.RoomAccess, store, _notifier, _db.Time, NullLogger.Instance);
        MessageId id = new(Guid.Parse(await _db.AdminScalarAsync<string>("SELECT id::text FROM message WHERE room_id = $1", room.Value).ConfigureAwait(false)));
        OrganizationRoleDefinition member = SystemRoleCatalog.CreateSystemRoles(_organization, _db.Now).First(static r => string.Equals(r.Slug, SystemRoleCatalog.MemberSlug, StringComparison.Ordinal));
        RequestContext context = new(
            _organization,
            actor,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            OrganizationRole.Member,
            OrganizationCapabilities.None,
            EffectivePermissionSet.FromDefinitions([member]),
            1,
            101,
            CancellationToken.None);
        return await service.EditMessageAsync(context, room, id, "new text").ConfigureAwait(false);
    }

    private async Task AssertUntouchedAsync(RoomId room, MessageId id)
    {
        Assert.Equal(Body, await _db.AdminScalarAsync<string>("SELECT body FROM message WHERE id = $1", id.Value).ConfigureAwait(true));
        Assert.Equal(1L, await _db.AdminScalarAsync<long>("SELECT mod_seq FROM message WHERE id = $1", id.Value).ConfigureAwait(true));
        Assert.Equal(1L, await _db.AdminScalarAsync<long>("SELECT last_seq FROM room WHERE id = $1", room.Value).ConfigureAwait(true));
        Assert.Empty(_notifier.ReceivedCalls());
    }
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Nx.Abstractions.Chat.Messages;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Abstractions.Realtime;
using Nx.Application.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Persistence.Chat.Messages;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Chat.Messages.Sending;

/// <summary>Who the announcement of a quoting send names as the writer of the quoted message, read from PostgreSQL.</summary>
[Trait("Category", "Integration")]
public sealed class QuotedSenderAnnouncementIntegrationTests : IAsyncLifetime
{
    private SendPathHarness _db = null!;

    public async Task InitializeAsync() => _db = await SendPathHarness.StartAsync().ConfigureAwait(false);

    public async Task DisposeAsync() => await _db.DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task Send_NamesTheWriterOfTheQuotedMessage_UnlessThatWriterWasErased()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("quo", 3).ConfigureAwait(true);
        (MemberId sender, MemberId other, MemberId erased) = (members[0], members[1], members[2]);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, sender, members).ConfigureAwait(true);

        MessageId own = await this.SeedAsync(organization, room, sender).ConfigureAwait(true);
        MessageId theirs = await this.SeedAsync(organization, room, other).ConfigureAwait(true);
        MessageId gone = await this.SeedAsync(organization, room, erased).ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE member SET erased_at = now() WHERE id = '{erased.Value}';").ConfigureAwait(true);

        Assert.Equal(other, (await this.AnnouncedAsync(organization, room, sender, theirs).ConfigureAwait(true)).QuotedSenderId);
        Assert.Equal(sender, (await this.AnnouncedAsync(organization, room, sender, own).ConfigureAwait(true)).QuotedSenderId);
        Assert.Null((await this.AnnouncedAsync(organization, room, sender, gone).ConfigureAwait(true)).QuotedSenderId);
        Assert.Null((await this.AnnouncedAsync(organization, room, sender, replyTo: null).ConfigureAwait(true)).QuotedSenderId);
    }

    [Fact]
    public async Task EditAndReadsOfAQuotingMessage_NameNobody()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("que", 2).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, members[0], members).ConfigureAwait(true);
        MessageId theirs = await this.SeedAsync(organization, room, members[1]).ConfigureAwait(true);
        MessageRecord reply = await this.AnnouncedAsync(organization, room, members[0], theirs).ConfigureAwait(true);

        MessageMutationResult edit = await new PostgresMessageMutationStore(_db.Runtime)
            .EditMessageAsync(organization, room, reply.Id, members[0], "edited", _db.Now)
            .ConfigureAwait(true);

        Assert.Equal(theirs, edit.Message!.ReplyToMessageId);
        Assert.Null(edit.Message.QuotedSenderId);
        RoomDelta delta = await _db.Timeline.SyncRoomDeltaAsync(organization, room, members[0], 0, 10).ConfigureAwait(true);
        Assert.Contains(delta.Messages, message => message.Id == reply.Id);
        Assert.All(delta.Messages, static message => Assert.Null(message.QuotedSenderId));
    }

    private async Task<MessageId> SeedAsync(OrganizationId organization, RoomId room, MemberId writer)
        => (await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, writer)).ConfigureAwait(false)).Message!.Id;

    // The record the send hands to the notifier, which fills the event from it.
    private async Task<MessageRecord> AnnouncedAsync(OrganizationId organization, RoomId room, MemberId sender, MessageId? replyTo)
    {
        IChatRealtimeNotifier notifier = Substitute.For<IChatRealtimeNotifier>();
        RoomMessagingService service = new(
            _db.RoomAccess, _db.Timeline, notifier, _db.Time, NullLogger.Instance, new InMemoryStorageObjectStore(), _db.Precheck, Substitute.For<IRoomPresenceNotifier>());

        SendMessageResult result = await service.SendMessageAsync(
            _db.Context(organization, sender),
            new SendMessageCommand { RoomId = room, ClientMessageId = System.Guid.CreateVersion7(), Body = "vâng", ReplyToMessageId = replyTo })
            .ConfigureAwait(false);

        Assert.Equal(OpStatus.Ok, result.Status);
        return (MessageRecord)notifier.ReceivedCalls().Single().GetArguments()[1]!;
    }
}

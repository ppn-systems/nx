// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Chat.Contacts.S2C;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Members.S2C;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Conversations.C2S;
using Nx.Contracts.Omnichannel.Conversations.S2C;
using Nx.Contracts.Storage.S2C;
using Nx.Socket.Chat.Contacts;
using Nx.Socket.Connection;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Members;
using Nx.Socket.Omnichannel.Conversations;
using Nx.Socket.Storage;
using Xunit;

namespace Nx.Socket.Tests.Connection;

/// <summary>What the socket clients copy out of a reply or a push, field by field.</summary>
public sealed class SocketReplyMappingTests
{
    [Fact]
    public async Task ObjectDownloadTicket_KeepsTheAddressAndTheTicketApart()
    {
        using RequestObjectDownloadReply reply = new() { Status = OpStatus.Ok, SidecarBaseUrl = "https://files.test", PresignTicket = "ticket-1" };
        using CannedChannel channel = new(reply);

        ObjectDownloadTicketOutcome ticket = await new StorageSocketClient(channel).RequestObjectDownloadAsync(Guid.CreateVersion7()).ConfigureAwait(true);

        Assert.Equal(new ObjectDownloadTicketOutcome(OpStatus.Ok, "https://files.test", "ticket-1"), ticket);
    }

    [Fact]
    public async Task MemberSearch_KeepsTheNameAndTheEmailApart()
    {
        Guid member = Guid.CreateVersion7();
        using SearchOrganizationMembersReply reply = new()
        {
            Status = OpStatus.Ok,
            Members = [new OrganizationMemberWire { MemberId = member, DisplayName = "Mai", Email = "mai@example.test" }],
        };
        using CannedChannel channel = new(reply);

        MemberSearchSnapshot found = await new MemberSocketClient(channel).SearchOrganizationMembersAsync("m", 10).ConfigureAwait(true);

        Assert.Equal([new OrganizationMemberSnapshot(member, "Mai", "mai@example.test")], found.Members);
    }

    [Fact]
    public void ContactsChangedPush_ReachesTheSubscriber()
    {
        using CannedChannel channel = new(reply: null);
        int calls = 0;
        using IDisposable subscription = new ContactSocketClient(channel).SubscribeContactsChanged(() => calls++);
        using ContactsChangedEvent pushed = new();

        ((Action<ContactsChangedEvent>)channel.Subscriber!)(pushed);

        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task OneConversation_AsksByItsId_AndCopiesItOnlyWhenOk()
    {
        Guid conversation = Guid.CreateVersion7();
        using GetConversationReply ok = new() { Status = OpStatus.Ok, Conversation = new ConversationWire { ConversationId = conversation, LastReadSeq = 4 } };
        using GetConversationReply refused = new() { Status = OpStatus.NotFound };
        using CannedChannel okChannel = new(ok);
        using CannedChannel refusedChannel = new(refused);

        GetConversationOutcome found = await new ConversationSocketClient(okChannel).GetConversationAsync(conversation).ConfigureAwait(true);
        GetConversationOutcome gone = await new ConversationSocketClient(refusedChannel).GetConversationAsync(conversation).ConfigureAwait(true);

        Assert.Equal((OpStatus.Ok, conversation, 4L), (found.Status, found.Conversation!.ConversationId, found.Conversation.LastReadSeq));
        Assert.Equal(new GetConversationOutcome(OpStatus.NotFound, null), gone);
        Assert.Equal(conversation, Assert.IsType<GetConversation>(okChannel.Request).ConversationId);
    }

    // Answers every request with one prepared reply and keeps the last push subscriber.
    private sealed class CannedChannel(IPacket? reply) : ISocketRequestChannel, IDisposable
    {
        public object? Subscriber { get; private set; }

        public IPacket? Request { get; private set; }

        public ValueTask<TResponse> RequestAsync<TResponse>(IPacket request, int timeoutMs, CancellationToken ct)
            where TResponse : class, IPacket, IPacketStaticOpcode
            => ValueTask.FromResult((TResponse)reply!);

        public ValueTask<TResponse> RequestIdempotentAsync<TResponse>(IPacket request, int timeoutMs, CancellationToken ct)
            where TResponse : class, IPacket, IPacketStaticOpcode
            => ValueTask.FromResult((TResponse)reply!);

        public Task<OpStatus> SendMutationAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TRequest>(
            Action<TRequest> populate,
            CancellationToken ct,
            int timeoutMs = 0)
            where TRequest : PacketBase<TRequest>, IPacketStaticOpcode, new()
            => throw new NotSupportedException();

        public Task<TResult> RequestPooledAsync<
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TRequest,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TReply,
            TResult>(
            Action<TRequest> populate,
            Func<TReply, TResult> map,
            CancellationToken ct,
            RequestRetryMode retry = RequestRetryMode.None)
            where TRequest : PacketBase<TRequest>, IPacketStaticOpcode, new()
            where TReply : class, IPacket, IPacketStaticOpcode, IDisposable
        {
            TRequest request = new();
            populate(request);
            this.Request = request;
            return Task.FromResult(map((TReply)reply!));
        }

        public IDisposable Subscribe<TPacket>(Action<TPacket> callback)
            where TPacket : class, IPacket, IPacketStaticOpcode
        {
            this.Subscriber = callback;
            return this;
        }

        public void ThrowIfDisposed()
        {
        }

        public void MarkAuthenticated() => throw new NotSupportedException();

        public void Dispose()
        {
        }
    }
}

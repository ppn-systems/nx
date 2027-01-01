// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Codec.Pooling;
using Nx.Contracts.Chat.Polls;
using Nx.Contracts.Chat.Polls.C2S;
using Nx.Contracts.Chat.Polls.S2C;
using Nx.Contracts.Common;
using Nx.Socket.Chat.Abstractions;
using Nx.Socket.Chat.Messages;
using Nx.Socket.Connection;
using Nx.Socket.Connection.Abstractions;

namespace Nx.Socket.Chat.Polls;

/// <summary>Polls: create, vote, close, read and the change push.</summary>
internal sealed class PollSocketClient : IPollSocketClient
{
    private readonly ISocketRequestChannel _channel;

    public PollSocketClient(ISocketRequestChannel channel) => _channel = channel;

    /// <inheritdoc />
    public async Task<(OpStatus Status, ChatMessageSnapshot? Message)> CreatePollAsync(
        Guid roomId,
        Guid clientMessageId,
        string question,
        string[] options,
        bool multiple,
        bool anonymous,
        long closesAtUnixMs,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(question);
        ArgumentNullException.ThrowIfNull(options);
        _channel.ThrowIfDisposed();

        using PacketScope<CreatePoll> lease = PacketFactory<CreatePoll>.Acquire();
        CreatePoll packet = lease.Value;
        packet.RoomId = roomId;
        packet.ClientMessageId = clientMessageId;
        packet.Question = question;
        packet.Options = options;
        packet.Multiple = multiple;
        packet.Anonymous = anonymous;
        packet.ClosesAtUnixMs = closesAtUnixMs;

        using CreatePollReply reply = await _channel
            .RequestIdempotentAsync<CreatePollReply>(packet, RequestTimeouts.Default, ct)
            .ConfigureAwait(false);

        return (reply.Status, reply.Messages is [var message, ..] ? ChatMessageMapper.CopyMessage(message) : null);
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, ChatPollSnapshot? Poll)> VoteAsync(Guid roomId, Guid messageId, int optionMask, CancellationToken ct = default)
    {
        _channel.ThrowIfDisposed();

        using PacketScope<VotePoll> lease = PacketFactory<VotePoll>.Acquire();
        lease.Value.RoomId = roomId;
        lease.Value.MessageId = messageId;
        lease.Value.OptionMask = optionMask;

        using VotePollReply reply = await _channel
            .RequestAsync<VotePollReply>(lease.Value, RequestTimeouts.Default, ct)
            .ConfigureAwait(false);

        return (reply.Status, reply.Polls is [var poll, ..] ? ChatMessageMapper.CopyPoll(poll) : null);
    }

    /// <inheritdoc />
    public Task<OpStatus> CloseAsync(Guid roomId, Guid messageId, CancellationToken ct = default)
        => _channel.SendMutationAsync<ClosePoll>(
            packet =>
            {
                packet.RoomId = roomId;
                packet.MessageId = messageId;
            },
            ct);

    /// <inheritdoc />
    public async Task<(OpStatus Status, IReadOnlyList<(Guid MessageId, ChatPollSnapshot Poll)> Polls)> GetPollsAsync(
        Guid roomId,
        Guid[] messageIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(messageIds);
        _channel.ThrowIfDisposed();

        using PacketScope<GetPolls> lease = PacketFactory<GetPolls>.Acquire();
        lease.Value.RoomId = roomId;
        lease.Value.MessageIds = messageIds;

        using GetPollsReply reply = await _channel
            .RequestIdempotentAsync<GetPollsReply>(lease.Value, RequestTimeouts.Default, ct)
            .ConfigureAwait(false);

        int count = Math.Min(reply.MessageIds.Length, reply.Polls.Length);
        (Guid MessageId, ChatPollSnapshot Poll)[] polls = new (Guid, ChatPollSnapshot)[count];
        for (int i = 0; i < count; i++)
        {
            polls[i] = (reply.MessageIds[i], ChatMessageMapper.CopyPoll(reply.Polls[i]));
        }

        return (reply.Status, polls);
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, IReadOnlyList<ChatPollVoterSnapshot> Voters, bool HasMore)> ListVotersAsync(
        Guid roomId,
        Guid messageId,
        int optionIndex,
        Guid afterMemberId,
        int limit = 50,
        CancellationToken ct = default)
    {
        _channel.ThrowIfDisposed();

        using PacketScope<ListPollVoters> lease = PacketFactory<ListPollVoters>.Acquire();
        lease.Value.RoomId = roomId;
        lease.Value.MessageId = messageId;
        lease.Value.Option = optionIndex;
        lease.Value.AfterMemberId = afterMemberId;
        lease.Value.Limit = limit;

        using ListPollVotersReply reply = await _channel
            .RequestIdempotentAsync<ListPollVotersReply>(lease.Value, RequestTimeouts.Default, ct)
            .ConfigureAwait(false);

        ChatPollVoterSnapshot[] voters = new ChatPollVoterSnapshot[reply.Voters.Length];
        for (int i = 0; i < voters.Length; i++)
        {
            PollVoterWire voter = reply.Voters[i];
            voters[i] = new ChatPollVoterSnapshot(voter.MemberId, voter.DisplayName ?? string.Empty, voter.Erased);
        }

        return (reply.Status, voters, reply.HasMore);
    }

    /// <inheritdoc />
    public IDisposable SubscribePollChanges(Action<ChatPollPush> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);

        return _channel.Subscribe<PollChangedEvent>(pkt =>
        {
            if (pkt.Polls is [var poll, ..])
            {
                callback(new ChatPollPush(pkt.RoomId, pkt.MessageId, ChatMessageMapper.CopyPoll(poll)));
            }
        });
    }
}

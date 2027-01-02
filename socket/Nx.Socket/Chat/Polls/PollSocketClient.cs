// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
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
        return await _channel.RequestPooledAsync<CreatePoll, CreatePollReply, (OpStatus, ChatMessageSnapshot?)>(
            packet =>
            {
                packet.RoomId = roomId;
                packet.ClientMessageId = clientMessageId;
                packet.Question = question;
                packet.Options = options;
                packet.Multiple = multiple;
                packet.Anonymous = anonymous;
                packet.ClosesAtUnixMs = closesAtUnixMs;
            },
            static reply => (reply.Status, reply.Messages is [var message, ..] ? ChatMessageMapper.CopyMessage(message) : null),
            ct,
            RequestRetryMode.Idempotent).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<(OpStatus Status, ChatPollSnapshot? Poll)> VoteAsync(Guid roomId, Guid messageId, int optionMask, CancellationToken ct = default)
        => _channel.RequestPooledAsync<VotePoll, VotePollReply, (OpStatus, ChatPollSnapshot?)>(
            packet =>
            {
                packet.RoomId = roomId;
                packet.MessageId = messageId;
                packet.OptionMask = optionMask;
            },
            static reply => (reply.Status, reply.Polls is [var poll, ..] ? ChatMessageMapper.CopyPoll(poll) : null),
            ct,
            RequestRetryMode.None);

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
        return await _channel.RequestPooledAsync<GetPolls, GetPollsReply, (OpStatus, IReadOnlyList<(Guid, ChatPollSnapshot)>)>(
            packet =>
            {
                packet.RoomId = roomId;
                packet.MessageIds = messageIds;
            },
            static reply => (reply.Status, [.. reply.MessageIds.Zip(reply.Polls, static (id, poll) => (id, ChatMessageMapper.CopyPoll(poll)))]),
            ct,
            RequestRetryMode.Idempotent).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<(OpStatus Status, IReadOnlyList<ChatPollVoterSnapshot> Voters, bool HasMore)> ListVotersAsync(
        Guid roomId,
        Guid messageId,
        int optionIndex,
        Guid afterMemberId,
        int limit = 50,
        CancellationToken ct = default)
        => _channel.RequestPooledAsync<ListPollVoters, ListPollVotersReply, (OpStatus, IReadOnlyList<ChatPollVoterSnapshot>, bool)>(
            packet =>
            {
                packet.RoomId = roomId;
                packet.MessageId = messageId;
                packet.Option = optionIndex;
                packet.AfterMemberId = afterMemberId;
                packet.Limit = limit;
            },
            static reply => (
                reply.Status,
                [.. reply.Voters.Select(static voter => new ChatPollVoterSnapshot(voter.MemberId, voter.DisplayName ?? string.Empty, voter.Erased))],
                reply.HasMore),
            ct,
            RequestRetryMode.Idempotent);

    /// <inheritdoc />
    public IDisposable SubscribePollChanged(Action<ChatPollPush> callback)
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

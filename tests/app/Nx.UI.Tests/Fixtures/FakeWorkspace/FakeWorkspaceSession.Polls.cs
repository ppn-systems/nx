// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;

namespace Nx.UI.Tests.Fixtures.FakeWorkspace;

public sealed partial class FakeWorkspaceSession
{
    private readonly Dictionary<Guid, Guid> _createdPolls = [];

    /// <inheritdoc />
    public event Action<Guid, Guid, PollItem>? PollChanged;

    /// <inheritdoc />
    public Task<OpStatus> CreatePollAsync(Guid roomId, Guid clientMessageId, NewPoll poll, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(poll);
        _ = ct;
        if (!_rooms.TryGetValue(roomId, out ConversationRoomItem? room))
        {
            return Task.FromResult(OpStatus.NotFound);
        }

        if (_createdPolls.ContainsKey(clientMessageId))
        {
            return Task.FromResult(OpStatus.Ok);
        }

        ChatMessageItem appended = this.AppendOutgoingMessage(room, clientMessageId, poll.Question, isInternalNote: false, quoteReply: null, attachment: null, poll.Question);
        ChatMessageItem message = appended with
        {
            Poll = new PollItem
            {
                Options = [.. poll.Options],
                Counts = new int[poll.Options.Count],
                Multiple = poll.Multiple,
                Anonymous = poll.Anonymous,
                ClosesAtUtc = poll.ClosesAtUtc,
                Version = 1,
                ViewerMask = 0,
            },
        };
        _messages[roomId][^1] = message;
        _createdPolls[clientMessageId] = message.MessageId;
        this.MessageReceived?.Invoke(message);
        return Task.FromResult(OpStatus.Ok);
    }

    /// <inheritdoc />
    public Task<OpStatus> VotePollAsync(Guid roomId, Guid messageId, int optionMask, CancellationToken ct = default)
        => throw new NotSupportedException();

    /// <inheritdoc />
    public Task<OpStatus> ClosePollAsync(Guid roomId, Guid messageId, CancellationToken ct = default)
        => throw new NotSupportedException();

    /// <inheritdoc />
    public Task RefreshPollsAsync(Guid roomId, IReadOnlyList<Guid> messageIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(messageIds);
        _ = ct;
        foreach (Guid messageId in messageIds)
        {
            if (this.TryFindPoll(roomId, messageId, out _, out PollItem poll))
            {
                this.PollChanged?.Invoke(roomId, messageId, poll);
            }
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<(OpStatus Status, IReadOnlyList<PollVoterItem> Voters, bool HasMore)> ListPollVotersAsync(
        Guid roomId,
        Guid messageId,
        int optionIndex,
        Guid afterMemberId,
        CancellationToken ct = default)
        => throw new NotSupportedException();

    private bool TryFindPoll(Guid roomId, Guid messageId, out int index, out PollItem poll)
    {
        index = _messages.TryGetValue(roomId, out List<ChatMessageItem>? list) ? list.FindIndex(m => m.MessageId == messageId) : -1;
        poll = (index >= 0 ? list![index].Poll : null)!;
        return poll is not null;
    }
}

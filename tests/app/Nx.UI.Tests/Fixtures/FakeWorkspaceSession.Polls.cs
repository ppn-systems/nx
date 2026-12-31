// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Models;

namespace Nx.UI.Tests.Fixtures;

public sealed partial class FakeWorkspaceSession
{
    private const int VoterPage = 20;

    private static readonly string[] s_voterNames =
    [
        "Lan Anh", "Hoàng Minh", "Thu Trang", "Đức Huy", "Mai Phương", "Quang Vinh", "Bích Ngọc", "Tuấn Kiệt",
    ];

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
    {
        _ = ct;
        if (!this.TryFindPoll(roomId, messageId, out int index, out PollItem poll))
        {
            return Task.FromResult(OpStatus.NotFound);
        }

        if (poll.IsClosedAt(_time.GetUtcNow()))
        {
            return Task.FromResult(OpStatus.Conflict);
        }

        int before = poll.ViewerMask ?? 0;
        if (before != optionMask)
        {
            int[] counts = [.. poll.Counts.Select((count, option) => count - ((before >> option) & 1) + ((optionMask >> option) & 1))];
            this.ShowPoll(roomId, index, poll with
            {
                Counts = counts,
                VoterCount = poll.VoterCount - (before == 0 ? 0 : 1) + (optionMask == 0 ? 0 : 1),
                Version = poll.Version + 1,
                ViewerMask = optionMask,
            });
        }

        return Task.FromResult(OpStatus.Ok);
    }

    /// <inheritdoc />
    public Task<OpStatus> ClosePollAsync(Guid roomId, Guid messageId, CancellationToken ct = default)
    {
        _ = ct;
        if (!this.TryFindPoll(roomId, messageId, out int index, out PollItem poll))
        {
            return Task.FromResult(OpStatus.NotFound);
        }

        if (!poll.IsClosedAt(_time.GetUtcNow()))
        {
            this.ShowPoll(roomId, index, poll with { ClosedAtUtc = _time.GetUtcNow(), Version = poll.Version + 1 });
        }

        return Task.FromResult(OpStatus.Ok);
    }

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
    {
        _ = ct;
        if (!this.TryFindPoll(roomId, messageId, out _, out PollItem poll))
        {
            return Task.FromResult<(OpStatus, IReadOnlyList<PollVoterItem>, bool)>((OpStatus.NotFound, [], false));
        }

        if (poll.Anonymous)
        {
            return Task.FromResult<(OpStatus, IReadOnlyList<PollVoterItem>, bool)>((OpStatus.Forbidden, [], false));
        }

        // The signed-in member's own choice first, then invented colleagues up to the option's count.
        List<PollVoterItem> voters = [];
        if (((poll.ViewerMask ?? 0) & (1 << optionIndex)) != 0)
        {
            voters.Add(new PollVoterItem(_meId, this.Account.DisplayName));
        }

        int count = optionIndex >= 0 && optionIndex < poll.Counts.Count ? poll.Counts[optionIndex] : 0;
        for (int i = 0; voters.Count < count; i++)
        {
            voters.Add(new PollVoterItem(VoterId(optionIndex, i), s_voterNames[(i + (optionIndex * 3)) % s_voterNames.Length]));
        }

        int from = afterMemberId == Guid.Empty ? 0 : voters.FindIndex(v => v.MemberId == afterMemberId) + 1;
        IReadOnlyList<PollVoterItem> page = [.. voters.Skip(from).Take(VoterPage)];
        return Task.FromResult<(OpStatus, IReadOnlyList<PollVoterItem>, bool)>((OpStatus.Ok, page, from + page.Count < voters.Count));
    }

    private static Guid VoterId(int option, int index)
        => new(0x01930000, 0, 0x7000, 0x80, 0, 0, 0, 0x0b, (byte)option, (byte)(index >> 8), (byte)index);

    private bool TryFindPoll(Guid roomId, Guid messageId, out int index, out PollItem poll)
    {
        index = _messages.TryGetValue(roomId, out List<ChatMessageItem>? list) ? list.FindIndex(m => m.MessageId == messageId) : -1;
        poll = (index >= 0 ? list![index].Poll : null)!;
        return poll is not null;
    }

    private void ShowPoll(Guid roomId, int index, PollItem poll)
    {
        ChatMessageItem message = _messages[roomId][index] with { Poll = poll };
        _messages[roomId][index] = message;
        this.PollChanged?.Invoke(roomId, message.MessageId, poll);
    }
}

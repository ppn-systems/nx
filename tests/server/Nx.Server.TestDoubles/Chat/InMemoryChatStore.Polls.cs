// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Chat.Board;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Chat.Board;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Members;

namespace Nx.Server.TestDoubles.Chat;

public sealed partial class InMemoryChatStore : IPollStore
{
    private readonly Dictionary<(OrganizationId OrganizationId, MessageId MessageId), StoredPoll> _polls = [];
    private int _pollSnapshotReads;

    /// <summary>How often the counts of a poll were read for a push, so tests can assert that pushes are coalesced.</summary>
    public int PollSnapshotReads => Volatile.Read(ref _pollSnapshotReads);

    /// <summary>Whether a poll row of the message still exists.</summary>
    public bool HasPollRow(OrganizationId organizationId, MessageId messageId)
    {
        lock (_gate)
        {
            return _polls.ContainsKey((organizationId, messageId));
        }
    }

    /// <inheritdoc />
    public Task<PollVoteResult> VoteAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MessageId messageId,
        MemberId memberId,
        int optionMask,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            if (this.PollSeenBy(organizationId, roomId, messageId, memberId, nowUtc) is not { } poll)
            {
                return Task.FromResult(new PollVoteResult(PollStoreStatus.NotFound, null));
            }

            RoomRecord room = _rooms[(organizationId, roomId)];
            if (room.ArchivedAt is not null)
            {
                return Task.FromResult(new PollVoteResult(PollStoreStatus.NotFound, null));
            }

            if (room.ClosedAt is not null || PollPolicy.IsClosed(poll.ClosedAt, poll.ClosesAt, nowUtc))
            {
                return Task.FromResult(new PollVoteResult(PollStoreStatus.Closed, null));
            }

            if (!PollPolicy.IsValidMask(optionMask, poll.Options.Count, poll.Multiple))
            {
                return Task.FromResult(new PollVoteResult(PollStoreStatus.Invalid, null));
            }

            bool changed = poll.Votes.GetValueOrDefault(memberId) != optionMask;
            if (changed)
            {
                if (optionMask == 0)
                {
                    _ = poll.Votes.Remove(memberId);
                }
                else
                {
                    poll.Votes[memberId] = optionMask;
                }

                poll.Version++;
            }

            return Task.FromResult(new PollVoteResult(changed ? PollStoreStatus.Updated : PollStoreStatus.NoOp, poll.ToRecord(memberId)));
        }
    }

    /// <inheritdoc />
    public Task<PollCloseResult> CloseAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MessageId messageId,
        MemberId actorId,
        OrganizationRole actorRole,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            if (this.PollSeenBy(organizationId, roomId, messageId, actorId, nowUtc) is not { } poll
                || !this.TryFindForMutation(organizationId, roomId, messageId, out RoomRecord? room, out List<MessageRecord>? msgs, out int idx)
                || room!.ArchivedAt is not null)
            {
                return Task.FromResult(new PollCloseResult(PollStoreStatus.NotFound, null, MessageHiddenMembers.Nobody));
            }

            if (room.ClosedAt is not null)
            {
                return Task.FromResult(new PollCloseResult(PollStoreStatus.Closed, null, MessageHiddenMembers.Nobody));
            }

            MessageRecord current = msgs![idx];
            RoomMemberRecord member = _members[(organizationId, roomId, actorId)];
            if (!RoomAuthorizer.CanClosePoll(room.Kind, member.Role, actorRole, current.SenderId == actorId))
            {
                return Task.FromResult(new PollCloseResult(PollStoreStatus.Forbidden, null, MessageHiddenMembers.Nobody));
            }

            if (PollPolicy.IsClosed(poll.ClosedAt, poll.ClosesAt, nowUtc))
            {
                return Task.FromResult(new PollCloseResult(PollStoreStatus.NoOp, null, MessageHiddenMembers.Nobody));
            }

            poll.ClosedAt = nowUtc;
            poll.Version++;
            long modSeq = room.LastSeq + 1;
            _rooms[(organizationId, roomId)] = room with { LastSeq = modSeq };
            MessageRecord updated = current with { ModSeq = modSeq };
            msgs[idx] = updated;
            return Task.FromResult(new PollCloseResult(
                PollStoreStatus.Updated,
                this.WithPoll(this.AttachReactions(organizationId, viewer: null, [updated])[0], viewer: null),
                this.HiddenFrom(updated)));
        }
    }

    /// <inheritdoc />
    public Task<PollSnapshot?> ReadForPushAsync(OrganizationId organizationId, RoomId roomId, MessageId messageId, CancellationToken ct = default)
    {
        _ = ct;
        _ = Interlocked.Increment(ref _pollSnapshotReads);
        lock (_gate)
        {
            return Task.FromResult(
                _polls.TryGetValue((organizationId, messageId), out StoredPoll? poll)
                && poll.RoomId == roomId
                && this.TryFindForMutation(organizationId, roomId, messageId, out RoomRecord? room, out List<MessageRecord>? msgs, out int idx)
                && room!.ArchivedAt is null
                    ? new PollSnapshot(poll.ToRecord(viewer: null), this.HiddenFrom(msgs![idx]))
                    : null);
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<(MessageId MessageId, PollRecord Poll)>> GetPollsAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId viewer,
        IReadOnlyList<MessageId> messageIds,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(messageIds);
        _ = ct;
        lock (_gate)
        {
            List<(MessageId, PollRecord)> result = [];
            foreach (MessageId messageId in messageIds.Distinct())
            {
                if (this.PollSeenBy(organizationId, roomId, messageId, viewer, nowUtc) is { } poll)
                {
                    result.Add((messageId, poll.ToRecord(viewer)));
                }
            }

            return Task.FromResult<IReadOnlyList<(MessageId MessageId, PollRecord Poll)>>(result);
        }
    }

    /// <inheritdoc />
    public async Task<PollVoterPage> ListVotersAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId viewer,
        MessageId messageId,
        int optionIndex,
        Guid afterMemberId,
        int limit,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        List<MemberId> page;
        lock (_gate)
        {
            if (this.PollSeenBy(organizationId, roomId, messageId, viewer, nowUtc) is not { } poll)
            {
                return new PollVoterPage(PollStoreStatus.NotFound, [], false);
            }

            if (poll.Anonymous)
            {
                return new PollVoterPage(PollStoreStatus.Forbidden, [], false);
            }

            if (optionIndex < 0 || optionIndex >= poll.Options.Count)
            {
                return new PollVoterPage(PollStoreStatus.Invalid, [], false);
            }

            // PostgreSQL orders uuid by its bytes, which is the order of the hexadecimal text.
            string after = afterMemberId.ToString("N");
            page =
            [
                .. poll.Votes
                    .Where(v => (v.Value & (1 << optionIndex)) != 0 && string.CompareOrdinal(v.Key.Value.ToString("N"), after) > 0)
                    .Select(static v => v.Key)
                    .OrderBy(static id => id.Value.ToString("N"), StringComparer.Ordinal)
                    .Take(limit + 1),
            ];
        }

        bool hasMore = page.Count > limit;
        if (hasMore)
        {
            page.RemoveAt(page.Count - 1);
        }

        List<PollVoterRecord> voters = [];
        foreach (MemberId id in page)
        {
            MemberRecord? member = await _memberDirectory.GetMemberAsync(organizationId, id, ct).ConfigureAwait(false);
            voters.Add(new PollVoterRecord(id, member?.DisplayName ?? string.Empty, false));
        }

        return new PollVoterPage(PollStoreStatus.Updated, voters, hasMore);
    }

    // The member sees the poll exactly when they see its message. The caller holds the gate.
    private StoredPoll? PollSeenBy(OrganizationId organizationId, RoomId roomId, MessageId messageId, MemberId memberId, DateTimeOffset nowUtc)
        => _polls.TryGetValue((organizationId, messageId), out StoredPoll? poll)
            && poll.RoomId == roomId
            && _members.TryGetValue((organizationId, roomId, memberId), out RoomMemberRecord? member)
            && _messages.TryGetValue((organizationId, roomId), out List<MessageRecord>? msgs)
            && msgs.Find(m => m.Id == messageId) is { RecalledAt: null } message
            && IsVisible(message, member.ClearedBeforeSeq, nowUtc)
            && !_hiddenMessages.Contains((organizationId, memberId, messageId))
                ? poll
                : null;

    // Without a viewer the state carries no choice, as a push does. The caller holds the gate.
    private MessageRecord WithPoll(MessageRecord row, MemberId? viewer)
        => row.RecalledAt is null && _polls.TryGetValue((row.OrganizationId, row.Id), out StoredPoll? poll)
            ? row with { Poll = poll.ToRecord(viewer) }
            : row;

    private sealed class StoredPoll
    {
        public required RoomId RoomId { get; init; }

        public required IReadOnlyList<string> Options { get; init; }

        public bool Multiple { get; init; }

        public bool Anonymous { get; init; }

        public DateTimeOffset? ClosesAt { get; init; }

        public DateTimeOffset? ClosedAt { get; set; }

        public long Version { get; set; } = 1;

        public Dictionary<MemberId, int> Votes { get; } = [];

        public PollRecord ToRecord(MemberId? viewer)
            => new()
            {
                Options = this.Options,
                Counts = [.. Enumerable.Range(0, this.Options.Count).Select(option => this.Votes.Values.Count(mask => (mask & (1 << option)) != 0))],
                VoterCount = this.Votes.Count,
                Multiple = this.Multiple,
                Anonymous = this.Anonymous,
                ClosesAt = this.ClosesAt,
                ClosedAt = this.ClosedAt,
                Version = this.Version,
                ViewerMask = viewer is { } member ? this.Votes.GetValueOrDefault(member) : 0,
                HasViewerMask = viewer is not null,
            };
    }
}

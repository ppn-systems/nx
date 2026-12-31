// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Contracts.Chat.Messages;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;

namespace Nx.Server.TestDoubles.Chat;

public sealed partial class InMemoryChatStore
{
    private readonly Dictionary<(OrganizationId OrganizationId, RoomId RoomId, MessageId MessageId), List<StoredReaction>> _reactions = [];

    /// <summary>Returns the number of stored reaction rows of a message, so tests can assert the one-row-per-member rule.</summary>
    public int CountReactionRows(OrganizationId organizationId, RoomId roomId, MessageId messageId)
    {
        lock (_gate)
        {
            return _reactions.TryGetValue((organizationId, roomId, messageId), out List<StoredReaction>? rows) ? rows.Count : 0;
        }
    }

    /// <inheritdoc />
    public Task<MessageReactionResult> SetReactionAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MessageId messageId,
        MemberId actorId,
        string canonicalEmoji,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        _ = ct;
        return Task.FromResult(this.Apply(organizationId, roomId, messageId, actorId, canonicalEmoji, nowUtc));
    }

    /// <inheritdoc />
    public Task<MessageReactionResult> RemoveReactionAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MessageId messageId,
        MemberId actorId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        _ = ct;
        return Task.FromResult(this.Apply(organizationId, roomId, messageId, actorId, null, nowUtc));
    }

    private static IReadOnlyList<MessageReactionSummary> Aggregate(IReadOnlyList<StoredReaction> rows, MemberId? viewer)
    {
        List<MessageReactionSummary> chips = [];
        foreach (IGrouping<string, StoredReaction> group in rows
                     .GroupBy(static r => r.Emoji, StringComparer.Ordinal)
                     .OrderBy(static g => g.Min(r => r.CreatedAt))
                     .ThenBy(static g => g.Key, StringComparer.Ordinal))
        {
            List<MemberId> reactors =
            [
                .. group.OrderBy(static r => r.CreatedAt).ThenBy(static r => r.MemberId.Value).Take(ReactionEmoji.MaxReactorIds).Select(static r => r.MemberId),
            ];
            chips.Add(new MessageReactionSummary(group.Key, group.Count(), viewer is { } v && group.Any(r => r.MemberId == v), reactors));
        }

        return chips;
    }

    private MessageReactionResult Apply(
        OrganizationId organizationId,
        RoomId roomId,
        MessageId messageId,
        MemberId actorId,
        string? emoji,
        DateTimeOffset nowUtc)
    {
        lock (_gate)
        {
            if (!this.TryFindForMutation(organizationId, roomId, messageId, out RoomRecord? room, out List<MessageRecord>? msgs, out int idx)
                || !_members.TryGetValue((organizationId, roomId, actorId), out RoomMemberRecord? membership))
            {
                return new MessageReactionResult(MessageReactionStatus.NotFound, null, MessageHiddenMembers.Nobody);
            }

            MessageRecord current = msgs![idx];
            if (emoji is not null
                && (room!.ClosedAt is not null
                    || current.Kind != MessageKind.User
                    || current.RecalledAt is not null
                    || (current.ExpiresAt is { } expires && expires <= nowUtc)
                    || membership.ClearedBeforeSeq >= current.RoomSeq))
            {
                return new MessageReactionResult(MessageReactionStatus.NotReactable, null, MessageHiddenMembers.Nobody);
            }

            (OrganizationId, RoomId, MessageId) key = (organizationId, roomId, messageId);
            if (!_reactions.TryGetValue(key, out List<StoredReaction>? rows))
            {
                rows = [];
                _reactions[key] = rows;
            }

            int existing = rows.FindIndex(r => r.MemberId == actorId);
            string? previous = existing >= 0 ? rows[existing].Emoji : null;
            if (emoji is null ? previous is null : string.Equals(previous, emoji, StringComparison.Ordinal))
            {
                return new MessageReactionResult(MessageReactionStatus.NoOp, null, MessageHiddenMembers.Nobody);
            }

            if (existing >= 0)
            {
                rows.RemoveAt(existing);
            }

            if (emoji is not null)
            {
                rows.Add(new StoredReaction(actorId, emoji, nowUtc));
            }

            long modSeq = room!.LastSeq + 1;
            _rooms[(organizationId, roomId)] = room with { LastSeq = modSeq };
            MessageRecord updated = current with { ModSeq = modSeq };
            msgs[idx] = updated;
            return new MessageReactionResult(
                MessageReactionStatus.Updated,
                this.WithPoll(updated with { Reactions = Aggregate(rows, viewer: null) }, viewer: null),
                this.HiddenFrom(updated));
        }
    }

    private IReadOnlyList<MessageRecord> AttachReactions(OrganizationId organizationId, RoomId roomId, MemberId viewer, IReadOnlyList<MessageRecord> page)
    {
        _ = roomId;
        return this.AttachReactions(organizationId, viewer, page);
    }

    private IReadOnlyList<MessageRecord> AttachReactions(OrganizationId organizationId, MemberId? viewer, IReadOnlyList<MessageRecord> page)
    {
        if (_reactions.Count == 0 && _polls.Count == 0)
        {
            return page;
        }

        MessageRecord[] result = new MessageRecord[page.Count];
        for (int i = 0; i < result.Length; i++)
        {
            MessageRecord row = page[i];
            MessageRecord reacted = row.RecalledAt is null && _reactions.TryGetValue((organizationId, row.RoomId, row.Id), out List<StoredReaction>? rows) && rows.Count > 0
                ? row with { Reactions = Aggregate(rows, viewer) }
                : row;
            result[i] = this.WithPoll(reacted, viewer);
        }

        return result;
    }

    private sealed record StoredReaction(MemberId MemberId, string Emoji, DateTimeOffset CreatedAt);
}

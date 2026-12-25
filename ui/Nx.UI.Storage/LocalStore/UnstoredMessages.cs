// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;

namespace Nx.UI.Storage.LocalStore;

/// <summary>
/// What the server answered about the messages of one room, to be read over the stored rows while the store has not
/// taken it (a full disk, for one). Immutable: every answer added gives a new value.
/// </summary>
public sealed class UnstoredMessages
{
    private readonly ImmutableDictionary<Guid, StoredMessage> _rows;

    // What the member no longer sees, for good: hidden ids and a cleared history.
    private readonly ImmutableHashSet<Guid> _hidden;
    private readonly long _clearedUpTo;

    // What the answer alone takes out of the stored rows: a page that replaces them.
    private readonly ImmutableHashSet<Guid> _dropped;
    private readonly long _replacedUpToChange;
    private readonly bool _skipOlderThanStored;

    /// <summary>Nothing answered.</summary>
    public static UnstoredMessages None { get; } = new(
        ImmutableDictionary<Guid, StoredMessage>.Empty, [], 0, [], 0, false);

    private UnstoredMessages(
        ImmutableDictionary<Guid, StoredMessage> rows,
        ImmutableHashSet<Guid> hidden,
        long clearedUpTo,
        ImmutableHashSet<Guid> dropped,
        long replacedUpToChange,
        bool skipOlderThanStored)
    {
        _rows = rows;
        _hidden = hidden;
        _clearedUpTo = clearedUpTo;
        _dropped = dropped;
        _replacedUpToChange = replacedUpToChange;
        _skipOlderThanStored = skipOlderThanStored;
    }

    /// <summary>Adds one answer of an internal room.</summary>
    /// <param name="rows">The messages the server sent.</param>
    /// <param name="removals">What the member no longer sees.</param>
    /// <param name="replaced">Stored ids that the answer replaces, as a newest page does.</param>
    public UnstoredMessages WithRoomAnswer(IReadOnlyList<StoredMessage> rows, RoomRemovals removals, IReadOnlyList<Guid> replaced)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(removals);
        ArgumentNullException.ThrowIfNull(replaced);
        return new UnstoredMessages(
            Newest(_rows, rows),
            _hidden.Union(removals.HiddenMessageIds),
            Math.Max(_clearedUpTo, removals.ClearedUpToSeq),
            _dropped.Union(replaced),
            _replacedUpToChange,
            false);
    }

    /// <summary>Adds one page of a customer conversation, under the rule the store applies it with.</summary>
    /// <param name="rows">The messages of the page.</param>
    /// <param name="replacedUpToChange">The cursor of a newest page, which replaces what is stored up to it; else 0.</param>
    public UnstoredMessages WithConversationPage(IReadOnlyList<StoredMessage> rows, long replacedUpToChange)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ImmutableDictionary<Guid, StoredMessage> held = replacedUpToChange > 0
            ? _rows.RemoveRange(_rows.Where(r => r.Value.ModSeq <= replacedUpToChange).Select(static r => r.Key))
            : _rows;
        long replaced = Math.Max(_replacedUpToChange, replacedUpToChange);
        return new UnstoredMessages(Newest(held, rows), _hidden, _clearedUpTo, _dropped, replaced, replaced == 0);
    }

    /// <summary>
    /// The stored rows of the room as this answer leaves them. A failed read of the store leaves the server's rows
    /// alone when <paramref name="answered"/> is true, and is thrown otherwise.
    /// </summary>
    /// <param name="store">The store that did not take the answer.</param>
    /// <param name="roomId">The room.</param>
    /// <param name="answered">
    /// Whether this load got the answer itself. A later load without one only takes out and brings up to date what is
    /// stored; it adds nothing.
    /// </param>
    /// <param name="limit">The limit of a normal load.</param>
    /// <param name="now">The clock expiry is measured by.</param>
    /// <param name="ct">Cancellation token.</param>
    public async Task<IReadOnlyList<ChatMessageItem>> LoadOverAsync(
        ILocalWorkspaceStore store, Guid roomId, bool answered, int limit, DateTimeOffset now, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(store);
        IReadOnlyList<ChatMessageItem> stored;
        try
        {
            // Rows taken out of the newest ones must not leave the list short of older ones that are stored.
            stored = await store.LoadMessagesAsync(roomId, limit + _hidden.Count + _dropped.Count, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (answered && ex is not OperationCanceledException)
        {
            stored = [];
        }

        return this.Over(stored, answered, limit, now);
    }

    /// <summary>As <see cref="LoadOverAsync"/>, over rows already read.</summary>
    public IReadOnlyList<ChatMessageItem> Over(IReadOnlyList<ChatMessageItem> stored, bool answered, int limit, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(stored);
        long nowMs = now.ToUnixTimeMilliseconds();
        Dictionary<Guid, ChatMessageItem> shown = [];
        foreach (ChatMessageItem item in stored)
        {
            bool replaced = answered
                && (_dropped.Contains(item.MessageId) || (item.ChangeSeq > 0 && item.ChangeSeq <= _replacedUpToChange));
            if (!replaced || _rows.ContainsKey(item.MessageId))
            {
                shown[item.MessageId] = item;
            }
        }

        long floor = _skipOlderThanStored
            ? shown.Values.Where(static m => m.RoomSeq != 0).Select(static m => m.RoomSeq).DefaultIfEmpty(0).Min()
            : 0;
        foreach (StoredMessage row in _rows.Values)
        {
            Guid id = row.Message.MessageId;
            ChatMessageItem? held = shown.GetValueOrDefault(id);
            if (held is null)
            {
                if (!answered || row.Message.RoomSeq < floor)
                {
                    continue;
                }
            }
            else if (Math.Max(held.ModSeq, held.ChangeSeq) > row.ModSeq)
            {
                // A later change was stored since.
                continue;
            }

            if (row.ExpiresAtUnixMs > 0 && row.ExpiresAtUnixMs <= nowMs)
            {
                _ = shown.Remove(id);
                continue;
            }

            shown[id] = row.Message.KeepingPoll(held);
        }

        foreach (ChatMessageItem item in shown.Values.ToList())
        {
            if (_hidden.Contains(item.MessageId) || (item.RoomSeq > 0 && item.RoomSeq <= _clearedUpTo))
            {
                _ = shown.Remove(item.MessageId);
            }
        }

        // As the store does: a reply to a message that is gone loses the quoted text.
        foreach (ChatMessageItem item in shown.Values.ToList())
        {
            if (item.QuoteReply is { Snippet.Length: > 0 } quote
                && (_hidden.Contains(quote.TargetMessageId) || (_clearedUpTo > 0 && !shown.ContainsKey(quote.TargetMessageId))))
            {
                shown[item.MessageId] = item with { QuoteReply = quote with { Snippet = string.Empty } };
            }
        }

        return [.. shown.Values.OrderBy(static m => m.RoomSeq).TakeLast(limit)];
    }

    private static ImmutableDictionary<Guid, StoredMessage> Newest(
        ImmutableDictionary<Guid, StoredMessage> held, IReadOnlyList<StoredMessage> rows)
    {
        ImmutableDictionary<Guid, StoredMessage>.Builder next = held.ToBuilder();
        foreach (StoredMessage row in rows)
        {
            Guid id = row.Message.MessageId;
            if (!next.TryGetValue(id, out StoredMessage? before) || before.ModSeq <= row.ModSeq)
            {
                next[id] = row;
            }
        }

        return next.ToImmutable();
    }
}

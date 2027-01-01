// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Shell.Services.Abstractions;
using Nx.Shell.Services.Session;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Conversations;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Rooms;

namespace Nx.Shell.Services.Omnichannel;

/// <summary>
/// Adapts the filtered inbox calls to <see cref="IInboxClient"/>. What the server answers is only mapped: it is not put
/// into the conversation list of the session or its store.
/// </summary>
internal sealed class InboxSessionService(
    IConversationSocketClient conversations,
    IWorkspaceSessionState state,
    Func<bool> isWithheld,
    Func<IReadOnlyList<Guid>, CancellationToken, Task<IReadOnlyDictionary<Guid, string>>> memberNames,
    Func<Guid, bool> isSendUnavailable,
    LocalizationService loc) : IInboxClient
{
    private const int PageSize = 50;

    // The rows answered, in memory only: a marker can be set on one the session does not hold.
    private readonly Lock _gate = new();
    private readonly Dictionary<Guid, ConversationRoomItem> _listed = [];

    // What a page asked for before a removal, or before everything was forgotten, must not put back.
    private readonly Dictionary<Guid, long> _removed = [];
    private long _removals;
    private long _forgottenAt;

    /// <inheritdoc />
    public event Action<ConversationRoomItem>? RowChanged;

    /// <inheritdoc />
    public async Task<InboxPage> LoadAsync(InboxFilter filter, InboxKey? after, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if (!this.MayRead)
        {
            return new InboxPage(OpStatus.Forbidden, [], null);
        }

        InboxListQuery query = new()
        {
            NotAnswered = filter.NotAnswered,
            Unread = filter.Unread,
            Phone = filter.Phone,
            AssigneeMemberId = filter.AssigneeMemberId,
            Unassigned = filter.Unassigned,
            TagIds = filter.TagIds,
            LastMessageFromUnixMs = filter.FromUnixMs,
            LastMessageToUnixMs = filter.ToUnixMs,
            Limit = PageSize,
        };
        InboxPageKey? key = after is null ? null : new InboxPageKey(after.ConversationId, after.Position);
        long askedAt = Interlocked.Read(ref _removals);
        InboxListOutcome outcome = await SocketCallGuard.AnsweredAsync(
            () => conversations.ListInboxAsync(query, key, ct),
            static status => new InboxListOutcome(status, [], null),
            ct).ConfigureAwait(false);
        if (!outcome.IsOk)
        {
            return new InboxPage(outcome.Status, [], null);
        }

        Guid[] assignees = [.. outcome.Conversations.SelectMany(static c => c.AssigneeMemberIds).Distinct()];
        IReadOnlyDictionary<Guid, string> names = await memberNames(assignees, ct).ConfigureAwait(false);

        // The right may have gone while the names were read.
        if (!this.MayRead)
        {
            return new InboxPage(OpStatus.Forbidden, [], null);
        }

        ConversationRoomItem[] rows =
            [.. outcome.Conversations.Select(c => OmnichannelModelMapper.MapConversation(c, names, loc, isSendUnavailable(c.ChannelAccountId)))];
        this.Keep(rows, askedAt);

        return new InboxPage(
            OpStatus.Ok,
            rows,
            outcome.Next is null ? null : new InboxKey(outcome.Next.ConversationId, outcome.Next.Position));
    }

    /// <inheritdoc />
    public async Task<InboxTotals> LoadTotalsAsync(CancellationToken ct = default)
    {
        if (!this.MayRead)
        {
            return new InboxTotals(OpStatus.Forbidden, 0, 0, 0);
        }

        InboxCountsOutcome outcome = await SocketCallGuard.AnsweredAsync(
            () => conversations.GetInboxCountsAsync([], ct),
            static status => new InboxCountsOutcome(status, 0, 0, 0),
            ct).ConfigureAwait(false);
        return new InboxTotals(outcome.Status, outcome.NotAnswered, outcome.Unread, outcome.Unassigned);
    }

    /// <summary>A conversation a page of this session listed, while the member may still read it.</summary>
    internal bool TryGetListed(Guid roomId, [NotNullWhen(true)] out ConversationRoomItem? room)
    {
        room = null;
        if (!this.MayRead)
        {
            return false;
        }

        lock (_gate)
        {
            return _listed.TryGetValue(roomId, out room);
        }
    }

    /// <summary>The conversation is gone: nothing of it stays here. Returns whether it was listed.</summary>
    internal bool Forget(Guid roomId)
    {
        lock (_gate)
        {
            _removed[roomId] = Interlocked.Increment(ref _removals);
            return _listed.Remove(roomId);
        }
    }

    /// <summary>Customer conversations are withheld, or the session ends: nothing stays here.</summary>
    internal void ForgetAll()
    {
        lock (_gate)
        {
            _forgottenAt = Interlocked.Increment(ref _removals);
            _listed.Clear();
        }
    }

    /// <summary>
    /// Changes a listed row. It is announced only when the session does not hold the conversation: a held one is
    /// announced by the session itself.
    /// </summary>
    internal void Change(Guid roomId, Func<ConversationRoomItem, ConversationRoomItem> update, bool announce)
    {
        if (!this.TryGetListed(roomId, out ConversationRoomItem? room))
        {
            return;
        }

        ConversationRoomItem changed = update(room);
        lock (_gate)
        {
            if (!_listed.ContainsKey(roomId))
            {
                return;
            }

            _listed[roomId] = changed;
        }

        if (announce)
        {
            this.RowChanged?.Invoke(changed);
        }
    }

    private void Keep(IReadOnlyList<ConversationRoomItem> rows, long askedAt)
    {
        lock (_gate)
        {
            if (_forgottenAt > askedAt)
            {
                return;
            }

            foreach (ConversationRoomItem row in rows)
            {
                if (!_removed.TryGetValue(row.RoomId, out long removedAt) || removedAt <= askedAt)
                {
                    _listed[row.RoomId] = row;
                }
            }
        }
    }

    private bool MayRead => !isWithheld() && state.OmnichannelPermissions.CanRead;
}

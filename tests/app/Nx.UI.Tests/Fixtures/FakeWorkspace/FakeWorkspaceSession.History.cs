// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Messages.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Rooms.Abstractions;
using Nx.UI.Core.Text.Search;

namespace Nx.UI.Tests.Fixtures.FakeWorkspace;

/// <summary>What another device of the member hid or cleared, played on the in-memory rooms.</summary>
public sealed partial class FakeWorkspaceSession
{
    /// <inheritdoc />
    public event Action<RoomHistoryRemoval>? HistoryRemoved;

    /// <summary>Number of message loads so far.</summary>
    public int MessageLoadCount { get; private set; }

    /// <summary>Removes the messages as a sync would, then raises <see cref="HistoryRemoved"/>.</summary>
    public void RemoveHistoryElsewhere(RoomHistoryRemoval removal)
    {
        ArgumentNullException.ThrowIfNull(removal);
        if (_messages.TryGetValue(removal.RoomId, out List<ChatMessageItem>? list))
        {
            HashSet<Guid> gone = [.. removal.MessageIds];
            _ = list.RemoveAll(m => gone.Contains(m.MessageId) || (m.RoomSeq > 0 && m.RoomSeq <= removal.UpToSeq));
        }

        this.HistoryRemoved?.Invoke(removal);
    }

    private FakeSearch? _searchCalls;

    /// <inheritdoc />
    public IMessageSearchWorkspaceSession Search => _searchCalls ??= new FakeSearch(this);

    private sealed class FakeSearch(FakeWorkspaceSession session) : IMessageSearchWorkspaceSession
    {
        /// <inheritdoc />
        public Task<MessageSearchPage> SearchRoomMessagesAsync(
            Guid roomId,
            string query,
            Guid? senderMemberId = null,
            DateTimeOffset? fromUtc = null,
            DateTimeOffset? toUtc = null,
            int limit = 30,
            MessageSearchCursor? before = null,
            CancellationToken ct = default)
        {
            _ = ct;
            List<ChatMessageItem> source = [];
            if (roomId == Guid.Empty)
            {
                foreach (List<ChatMessageItem> roomMessages in session._messages.Values)
                {
                    source.AddRange(roomMessages);
                }
            }
            else if (session._messages.TryGetValue(roomId, out List<ChatMessageItem>? list))
            {
                source.AddRange(list);
            }

            List<ChatMessageItem> matches = [];
            foreach (ChatMessageItem msg in source.OrderByDescending(static m => m.CreatedAtUtc).ThenByDescending(static m => m.MessageId))
            {
                if (msg.IsSystem || msg.IsRecalled)
                {
                    continue;
                }

                if (before is { } cursor
                    && (msg.CreatedAtUtc > cursor.CreatedAtUtc
                        || (msg.CreatedAtUtc == cursor.CreatedAtUtc && msg.MessageId.CompareTo(cursor.MessageId) >= 0)))
                {
                    continue;
                }

                if (senderMemberId is { } s && s != Guid.Empty && msg.SenderId != s)
                {
                    continue;
                }

                if (fromUtc is { } from && msg.CreatedAtUtc < from)
                {
                    continue;
                }

                if (toUtc is { } to && msg.CreatedAtUtc > to)
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(query)
                    && !VietnameseTextFolder.ContainsFolded(msg.Body, query)
                    && (roomId == Guid.Empty || !VietnameseTextFolder.ContainsFolded(msg.Attachment?.FileName ?? string.Empty, query)))
                {
                    continue;
                }

                matches.Add(msg);
                if (matches.Count >= Math.Clamp(limit, 1, 100))
                {
                    break;
                }
            }

            return Task.FromResult(new MessageSearchPage(OpStatus.Ok, matches));
        }

        /// <inheritdoc />
        public Task<RoomHistoryPage> LoadRoomHistoryAsync(Guid roomId, long beforeRoomSeq, int limit, CancellationToken ct = default)
            => throw new NotSupportedException();

        /// <inheritdoc />
        public Task<RoomHistoryPage> LoadRoomHistoryAroundAsync(Guid roomId, Guid messageId, int limit, CancellationToken ct = default)
            => throw new NotSupportedException();
    }
}

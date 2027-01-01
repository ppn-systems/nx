// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;

namespace Nx.UI.Tests.Fixtures.FakeWorkspace;

/// <summary>The filtered inbox of the fake workspace, answered from its own conversations.</summary>
internal sealed class FakeWorkspaceInboxClient(
    IReadOnlyDictionary<Guid, ConversationRoomItem> rooms,
    IReadOnlyDictionary<Guid, List<ChatMessageItem>> messages,
    IReadOnlyList<ConversationLabelItem> labels) : IInboxClient
{
    /// <inheritdoc />
    // The fake session holds every conversation, so its own events say what changed.
    public event Action<ConversationRoomItem>? RowChanged
    {
        add { }
        remove { }
    }

    /// <inheritdoc />
    public Task<InboxPage> LoadAsync(InboxFilter filter, InboxKey? after, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        IEnumerable<ConversationRoomItem> matching = this.Customers().Where(room => this.Matches(room, filter));
        List<ConversationRoomItem> ordered = filter.NotAnswered
            ? [.. matching.OrderBy(static r => r.LastActivityAtUtc)]
            : [.. matching.OrderByDescending(static r => r.LastActivityAtUtc)];

        // The offline data is small: one page holds everything, so there is never a next one.
        return Task.FromResult(new InboxPage(OpStatus.Ok, after is null ? ordered : [], null));
    }

    /// <inheritdoc />
    public Task<InboxTotals> LoadTotalsAsync(CancellationToken ct = default)
    {
        List<ConversationRoomItem> all = [.. this.Customers()];
        return Task.FromResult(new InboxTotals(
            OpStatus.Ok,
            all.Count(this.IsNotAnswered),
            all.Count(static r => r.UnreadCount > 0 || r.IsMarkedUnread),
            all.Count(static r => r.AssigneeMemberIds.Count == 0)));
    }

    private IEnumerable<ConversationRoomItem> Customers()
        => rooms.Values
            .Where(static r => r.Section == WorkspaceSection.Omnichannel)
            .Select(r => r with { ChannelTagIds = [.. labels.Where(l => l.RoomIds.Contains(r.RoomId)).Select(static l => l.LabelId)] });

    private bool IsNotAnswered(ConversationRoomItem room)
        => !room.IsGroup
            && messages.TryGetValue(room.RoomId, out List<ChatMessageItem>? list)
            && list.LastOrDefault(static m => !m.IsInternalNote) is { IsFromCustomer: true };

    private bool Matches(ConversationRoomItem room, InboxFilter filter)
    {
        bool hasNumber = room.CustomerHandle.Any(char.IsAsciiDigit);
        long at = room.LastActivityAtUtc.ToUnixTimeMilliseconds();
        return (!filter.NotAnswered || this.IsNotAnswered(room))
            && (!filter.Unread || room.UnreadCount > 0 || room.IsMarkedUnread)
            && (filter.Phone == InboxPhoneFilter.Any || (!room.IsGroup && hasNumber == (filter.Phone == InboxPhoneFilter.WithPhone)))
            && (filter.AssigneeMemberId == Guid.Empty || room.AssigneeMemberIds.Contains(filter.AssigneeMemberId))
            && (!filter.Unassigned || room.AssigneeMemberIds.Count == 0)
            && (filter.TagIds.Count == 0 || room.ChannelTagIds.Any(filter.TagIds.Contains))
            && (filter.FromUnixMs == 0 || at >= filter.FromUnixMs)
            && (filter.ToUnixMs == 0 || at < filter.ToUnixMs);
    }
}

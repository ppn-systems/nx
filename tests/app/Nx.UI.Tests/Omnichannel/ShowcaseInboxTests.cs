// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

/// <summary>The offline Showcase answers every filter from its own conversations.</summary>
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The showcase session holds nothing unmanaged in these tests.")]
public sealed class ShowcaseInboxTests
{
    [Fact]
    public async Task EachFilter_NarrowsToTheConversationsItNames()
    {
        FakeWorkspaceSession session = new(new FakeTimeProvider(new DateTimeOffset(2026, 12, 29, 10, 0, 0, TimeSpan.Zero)));
        IInboxClient client = session.InboxClient!;
        IReadOnlyList<ConversationRoomItem> all = await LoadAsync(client, new InboxFilter()).ConfigureAwait(true);
        InboxTotals totals = await client.LoadTotalsAsync().ConfigureAwait(true);
        Assert.True(all.Count > 1);
        Assert.Equal(all.OrderByDescending(static r => r.LastActivityAtUtc).Select(static r => r.RoomId), all.Select(static r => r.RoomId));

        IReadOnlyList<ConversationRoomItem> waiting = await LoadAsync(client, new InboxFilter { NotAnswered = true }).ConfigureAwait(true);
        Assert.Equal(totals.NotAnswered, waiting.Count);
        Assert.InRange(waiting.Count, 1, all.Count - 1);
        Assert.Equal(waiting.OrderBy(static r => r.LastActivityAtUtc).Select(static r => r.RoomId), waiting.Select(static r => r.RoomId));

        IReadOnlyList<ConversationRoomItem> unread = await LoadAsync(client, new InboxFilter { Unread = true }).ConfigureAwait(true);
        Assert.Equal(totals.Unread, unread.Count);
        Assert.All(unread, static r => Assert.True(r.UnreadCount > 0 || r.IsMarkedUnread));

        IReadOnlyList<ConversationRoomItem> with = await LoadAsync(client, new InboxFilter { Phone = InboxPhoneFilter.WithPhone }).ConfigureAwait(true);
        IReadOnlyList<ConversationRoomItem> without = await LoadAsync(client, new InboxFilter { Phone = InboxPhoneFilter.WithoutPhone }).ConfigureAwait(true);
        Assert.All(with, static r => Assert.Contains(r.CustomerHandle, char.IsAsciiDigit));
        Assert.All(without, static r => Assert.DoesNotContain(r.CustomerHandle, char.IsAsciiDigit));
        Assert.NotEmpty(with);
        Assert.Equal(all.Count(static r => !r.IsGroup), with.Count + without.Count);

        Guid member = all.SelectMany(static r => r.AssigneeMemberIds).First();
        IReadOnlyList<ConversationRoomItem> theirs = await LoadAsync(client, new InboxFilter { AssigneeMemberId = member }).ConfigureAwait(true);
        Assert.Equal(all.Count(r => r.AssigneeMemberIds.Contains(member)), theirs.Count);
        IReadOnlyList<ConversationRoomItem> nobodys = await LoadAsync(client, new InboxFilter { Unassigned = true }).ConfigureAwait(true);
        Assert.Equal(totals.Unassigned, nobodys.Count);
        Assert.All(nobodys, static r => Assert.Empty(r.AssigneeMemberIds));

        Guid tag = all.SelectMany(static r => r.ChannelTagIds).First();
        IReadOnlyList<ConversationRoomItem> tagged = await LoadAsync(client, new InboxFilter { TagIds = [tag] }).ConfigureAwait(true);
        Assert.Equal(all.Count(r => r.ChannelTagIds.Contains(tag)), tagged.Count);
        Assert.InRange(tagged.Count, 1, all.Count - 1);

        long newest = all[0].LastActivityAtUtc.ToUnixTimeMilliseconds();
        IReadOnlyList<ConversationRoomItem> from = await LoadAsync(client, new InboxFilter { FromUnixMs = newest }).ConfigureAwait(true);
        IReadOnlyList<ConversationRoomItem> before = await LoadAsync(client, new InboxFilter { ToUnixMs = newest }).ConfigureAwait(true);
        Assert.Equal(all[0].RoomId, from[0].RoomId);
        Assert.DoesNotContain(before, r => r.RoomId == all[0].RoomId);
        Assert.Equal(all.Count, from.Count + before.Count);

        InboxPage next = await client.LoadAsync(new InboxFilter(), new InboxKey(all[0].RoomId, 1)).ConfigureAwait(true);
        Assert.Empty(next.Conversations);
    }

    private static async Task<IReadOnlyList<ConversationRoomItem>> LoadAsync(IInboxClient client, InboxFilter filter)
        => (await client.LoadAsync(filter, null).ConfigureAwait(true)).Conversations;
}

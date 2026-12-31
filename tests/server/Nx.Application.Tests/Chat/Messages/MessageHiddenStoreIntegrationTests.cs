// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Persistence.Chat.Messages;
using Nx.Infrastructure.Persistence.Chat.Rooms;
using Xunit;

namespace Nx.Application.Tests.Chat.Messages;

/// <summary>Testcontainers evidence for the per-member message hide: read filtering, isolation, idempotence and cascade.</summary>
[Trait("Category", "Integration")]
public sealed class MessageHiddenStoreIntegrationTests : IAsyncLifetime
{
    private SendPathHarness _db = null!;
    private PostgresRoomPreferenceStore _preferences = null!;
    private PostgresMessageSearchStore _search = null!;

    public async Task InitializeAsync()
    {
        _db = await SendPathHarness.StartAsync().ConfigureAwait(false);
        _preferences = new PostgresRoomPreferenceStore(_db.Runtime);
        _search = new PostgresMessageSearchStore(_db.Runtime);
    }

    public async Task DisposeAsync() => await _db.DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task Hide_ExcludesMessageForCallerOnly_AcrossAllReads()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("hide", 2).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], members).ConfigureAwait(true);
        ChatStoreAppendResult other = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[0], "needle beta")).ConfigureAwait(true);
        _ = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[0], "needle gamma")).ConfigureAwait(true);
        ChatStoreAppendResult target = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[0], "needle alpha")).ConfigureAwait(true);
        MessageId hidden = target.Message!.Id;

        Assert.Equal(HistoryHideOutcome.Changed, await _preferences.HideMessageForMemberAsync(organization, room, members[1], hidden, _db.Now).ConfigureAwait(true));

        foreach ((MemberId member, bool sees) in new[] { (members[1], false), (members[0], true) })
        {
            // A delta limit smaller than the visible backlog makes the store fall back to the newest-messages statement.
            (bool limited, IReadOnlyList<MessageRecord> newest) = await _db.Timeline.SyncRoomDeltaAsync(organization, room, member, 0, 1).ConfigureAwait(true);
            Assert.True(limited);
            Assert.Equal(sees, newest.Any(m => m.Id == hidden));
            (_, IReadOnlyList<MessageRecord> history) = await _db.Timeline.GetRoomHistoryBeforeAsync(organization, room, member, long.MaxValue, 50).ConfigureAwait(true);
            (_, IReadOnlyList<MessageRecord> delta) = await _db.Timeline.SyncRoomDeltaAsync(organization, room, member, 0, 50).ConfigureAwait(true);
            IReadOnlyList<MessageRecord> inRoom = await _search.SearchRoomMessagesAsync(organization, room, member, "needle", null, null, null, 50).ConfigureAwait(true);
            IReadOnlyList<MessageRecord> allRooms = await _search.SearchMessagesAllRoomsAsync(organization, member, "needle", null, null, null, 50).ConfigureAwait(true);

            foreach (IReadOnlyList<MessageRecord> page in new[] { history, delta, inRoom, allRooms })
            {
                Assert.Equal(sees, page.Any(m => m.Id == hidden));
                Assert.Contains(page, m => m.Id == other.Message!.Id);
            }
        }
    }

    [Fact]
    public async Task Hide_IsIdempotent_AndNonMemberOrOtherOrganizationGetsNotFound()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("hidei", 2).ConfigureAwait(true);
        (OrganizationId otherOrganization, List<MemberId> others) = await _db.SeedOrganizationAsync("hideo", 1).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], [members[0]]).ConfigureAwait(true);
        ChatStoreAppendResult sent = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[0])).ConfigureAwait(true);
        MessageId message = sent.Message!.Id;

        Assert.Equal(HistoryHideOutcome.Changed, await _preferences.HideMessageForMemberAsync(organization, room, members[0], message, _db.Now).ConfigureAwait(true));
        Assert.Equal(HistoryHideOutcome.Unchanged, await _preferences.HideMessageForMemberAsync(organization, room, members[0], message, _db.Now).ConfigureAwait(true));
        Assert.Equal(1L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM message_hidden WHERE message_id = $1", message.Value).ConfigureAwait(true));

        Assert.Equal(HistoryHideOutcome.NotFound, await _preferences.HideMessageForMemberAsync(organization, room, members[1], message, _db.Now).ConfigureAwait(true));
        Assert.Equal(HistoryHideOutcome.NotFound, await _preferences.HideMessageForMemberAsync(otherOrganization, room, others[0], message, _db.Now).ConfigureAwait(true));
        Assert.Equal(1L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM message_hidden WHERE message_id = $1", message.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task DeletingMessage_CascadesHiddenRow()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("hidec", 1).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], members).ConfigureAwait(true);
        ChatStoreAppendResult sent = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[0])).ConfigureAwait(true);
        Assert.Equal(HistoryHideOutcome.Changed, await _preferences.HideMessageForMemberAsync(organization, room, members[0], sent.Message!.Id, _db.Now).ConfigureAwait(true));

        await _db.ExecAdminAsync($"DELETE FROM message WHERE id = '{sent.Message.Id.Value}'").ConfigureAwait(true);

        Assert.Equal(0L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM message_hidden").ConfigureAwait(true));
    }
}

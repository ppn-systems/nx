// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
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

/// <summary>
/// Testcontainers evidence for what a changed message carries to its publication: who may not see it, exactly, and the mentions
/// it was sent with.
/// </summary>
[Trait("Category", "Integration")]
public sealed class MessageChangeAudienceStoreIntegrationTests : IAsyncLifetime
{
    private const string ThumbsUp = "\U0001F44D";

    private SendPathHarness _db = null!;
    private PostgresRoomPreferenceStore _preferences = null!;
    private PostgresMessageMutationStore _mutations = null!;
    private PostgresMessagePinStore _pins = null!;
    private PostgresMessageReactionStore _reactions = null!;

    public async Task InitializeAsync()
    {
        _db = await SendPathHarness.StartAsync().ConfigureAwait(false);
        _preferences = new PostgresRoomPreferenceStore(_db.Runtime);
        _mutations = new PostgresMessageMutationStore(_db.Runtime);
        _pins = new PostgresMessagePinStore(_db.Runtime);
        _reactions = new PostgresMessageReactionStore(_db.Runtime);
    }

    public async Task DisposeAsync() => await _db.DisposeAsync().ConfigureAwait(false);

    public static TheoryData<string> Changes => ["edit", "pin", "unpin", "react", "unreact"];

    [Theory]
    [MemberData(nameof(Changes))]
    public async Task Change_NamesExactlyTheMembersWhoMayNotSeeTheMessage_AndKeepsItsMentions(string change)
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("aud", 6).ConfigureAwait(true);
        (OrganizationId foreignOrganization, List<MemberId> foreign) = await _db.SeedOrganizationAsync("audf", 2).ConfigureAwait(true);
        MemberId author = members[0];
        MemberId cleared = members[1];
        MemberId hid = members[2];
        MemberId clearedBelow = members[3];
        MemberId elsewhere = members[4];
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, author, [author, cleared, hid, clearedBelow]).ConfigureAwait(true);
        RoomId otherRoom = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, author, [author, elsewhere]).ConfigureAwait(true);
        RoomId foreignRoom = await _db.CreateChannelAsync(foreignOrganization, RoomKind.PrivateChannel, foreign[0], foreign).ConfigureAwait(true);

        MessageRecord earlier = await this.SendAsync(organization, room, author).ConfigureAwait(true);
        MessageRecord target = await this.SendAsync(organization, room, author, cleared, clearedBelow).ConfigureAwait(true);
        MessageRecord inOtherRoom = await this.SendAsync(organization, otherRoom, author).ConfigureAwait(true);
        MessageRecord inForeignRoom = await this.SendAsync(foreignOrganization, foreignRoom, foreign[0]).ConfigureAwait(true);

        await this.PrepareAsync(organization, room, target, author, change).ConfigureAwait(true);
        Assert.Equal(HistoryHideOutcome.Changed, await _preferences.ClearRoomHistoryAsync(organization, room, cleared, target.RoomSeq).ConfigureAwait(true));
        Assert.Equal(HistoryHideOutcome.Changed, await _preferences.ClearRoomHistoryAsync(organization, room, clearedBelow, target.RoomSeq - 1).ConfigureAwait(true));
        Assert.Equal(HistoryHideOutcome.Changed, await _preferences.HideMessageForMemberAsync(organization, room, hid, target.Id, _db.Now).ConfigureAwait(true));
        Assert.Equal(HistoryHideOutcome.Changed, await _preferences.HideMessageForMemberAsync(organization, room, clearedBelow, earlier.Id, _db.Now).ConfigureAwait(true));
        Assert.Equal(HistoryHideOutcome.Changed, await _preferences.ClearRoomHistoryAsync(organization, otherRoom, elsewhere, 1000).ConfigureAwait(true));
        Assert.Equal(HistoryHideOutcome.Changed, await _preferences.HideMessageForMemberAsync(organization, otherRoom, elsewhere, inOtherRoom.Id, _db.Now).ConfigureAwait(true));
        Assert.Equal(HistoryHideOutcome.Changed, await _preferences.ClearRoomHistoryAsync(foreignOrganization, foreignRoom, foreign[1], 1000).ConfigureAwait(true));
        Assert.Equal(HistoryHideOutcome.Changed, await _preferences.HideMessageForMemberAsync(foreignOrganization, foreignRoom, foreign[1], inForeignRoom.Id, _db.Now).ConfigureAwait(true));

        (MessageRecord message, MessageHiddenMembers hiddenFrom) = await this.ApplyAsync(organization, room, target, author, change).ConfigureAwait(true);

        Assert.Equal(Ordered(cleared, hid), Ordered([.. hiddenFrom.MemberIds]));
        Assert.Equal(Ordered(cleared, clearedBelow), Ordered([.. message.MentionIds]));
    }

    [Theory]
    [MemberData(nameof(Changes))]
    public async Task Change_WhenNobodyClearedOrHid_NamesNobody_AndInventsNoMention(string change)
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("audn", 2).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, members[0], members).ConfigureAwait(true);
        _ = await this.SendAsync(organization, room, members[0], members[1]).ConfigureAwait(true);
        MessageRecord target = await this.SendAsync(organization, room, members[0]).ConfigureAwait(true);
        await this.PrepareAsync(organization, room, target, members[0], change).ConfigureAwait(true);

        (MessageRecord message, MessageHiddenMembers hiddenFrom) = await this.ApplyAsync(organization, room, target, members[0], change).ConfigureAwait(true);

        Assert.Empty(hiddenFrom.MemberIds);
        Assert.Empty(message.MentionIds);
    }

    private static Guid[] Ordered(params MemberId[] ids) => [.. ids.Select(static id => id.Value).Order()];

    private async Task<MessageRecord> SendAsync(OrganizationId organization, RoomId room, MemberId sender, params MemberId[] mentions)
    {
        ChatStoreAppendResult sent = await _db.Timeline
            .AppendMessageAsync(organization, _db.Request(room, sender) with { MentionIds = mentions })
            .ConfigureAwait(false);
        Assert.Equal(ChatStoreAppendStatus.Appended, sent.Status);
        return sent.Message!;
    }

    // Unpin and removed reaction need something to take away.
    private async Task PrepareAsync(OrganizationId organization, RoomId room, MessageRecord target, MemberId actor, string change)
    {
        if (change == "unpin")
        {
            Assert.NotNull(await _pins.SetMessagePinnedAsync(organization, room, target.Id, actor, true, _db.Now).ConfigureAwait(false));
        }
        else if (change == "unreact")
        {
            MessageReactionResult set = await _reactions.SetReactionAsync(organization, room, target.Id, actor, ThumbsUp, _db.Now).ConfigureAwait(false);
            Assert.Equal(MessageReactionStatus.Updated, set.Status);
        }
    }

    private async Task<(MessageRecord Message, MessageHiddenMembers HiddenFrom)> ApplyAsync(
        OrganizationId organization,
        RoomId room,
        MessageRecord target,
        MemberId actor,
        string change)
    {
        switch (change)
        {
            case "edit":
                MessageMutationResult edited = await _mutations.EditMessageAsync(organization, room, target.Id, actor, "edited", _db.Now).ConfigureAwait(false);
                Assert.Equal(MessageMutationStatus.Updated, edited.Status);
                return (edited.Message!, edited.HiddenFrom);
            case "pin":
            case "unpin":
                MessagePinResult? pinned = await _pins.SetMessagePinnedAsync(organization, room, target.Id, actor, change == "pin", _db.Now).ConfigureAwait(false);
                Assert.NotNull(pinned);
                return (pinned.Message, pinned.HiddenFrom);
            default:
                MessageReactionResult reacted = change == "react"
                    ? await _reactions.SetReactionAsync(organization, room, target.Id, actor, ThumbsUp, _db.Now).ConfigureAwait(false)
                    : await _reactions.RemoveReactionAsync(organization, room, target.Id, actor, _db.Now).ConfigureAwait(false);
                Assert.Equal(MessageReactionStatus.Updated, reacted.Status);
                return (reacted.Message!, reacted.HiddenFrom);
        }
    }
}

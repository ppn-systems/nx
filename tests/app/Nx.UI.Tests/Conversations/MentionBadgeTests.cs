// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading.Tasks;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations;
using Xunit;
using static Nx.UI.Tests.Composer.Suggestions.ComposerMentionTests;

namespace Nx.UI.Tests.Conversations;

/// <summary>Live room-list mention badge (prompt 169).</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources; the view model is disposed via await using.")]
public sealed class MentionBadgeTests
{
    private static readonly Guid s_peer = Guid.Parse("01930000-0000-7000-8000-00000000a200");

    [Fact]
    public async Task LiveMentionInInactiveRoom_IncrementsMentionCountOnce()
    {
        MentionHarness h = await CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Raise(Msg(OtherRoom, 6, mentionsMe: true));
            h.Raise(Msg(OtherRoom, 6, mentionsMe: true));

            ConversationListItemViewModel other = Other(h);
            Assert.Equal(1, other.MentionCount);
            Assert.True(other.HasMention);
        }
    }

    [Fact]
    public async Task LiveMentionInActiveRoomAtBottom_DoesNotIncrementMentionCount()
    {
        MentionHarness h = await CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Vm.MessageTimeline.UpdateScrollAtBottom(true);
            h.Raise(Msg(Room, 6, mentionsMe: true));

            Assert.Equal(0, h.Vm.ConversationList.Conversations.Single(static c => c.RoomId == Room).MentionCount);
        }
    }

    [Fact]
    public async Task LiveMentionInMutedRoom_StillIncrementsBadge()
    {
        MentionHarness h = await CreateAsync(otherMuted: true).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Raise(Msg(OtherRoom, 6, mentionsMe: true));

            Assert.Equal(1, Other(h).MentionCount);
        }
    }

    [Fact]
    public async Task SyncRoomDeltaReplay_DoesNotDoubleCountMentions()
    {
        MentionHarness h = await CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            // RoomSeq <= LastSeq (5): history already counted by SyncRooms.
            h.Raise(Msg(OtherRoom, 5, mentionsMe: true));
            h.Raise(Msg(OtherRoom, 3, mentionsMe: true));

            Assert.Equal(0, Other(h).MentionCount);
        }
    }

    [Fact]
    public async Task ReadStateUpdated_ResetsMentionCountToServerValue()
    {
        MentionHarness h = await CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Raise(Msg(OtherRoom, 6, mentionsMe: true));
            h.Raise(Msg(OtherRoom, 7, mentionsMe: true));
            Assert.Equal(2, Other(h).MentionCount);

            h.Session.RoomPreferences.RoomReadStateUpdated += NSubstitute.Raise.Event<Action<Guid, long, int>>(OtherRoom, 7L, 0);

            Assert.Equal(0, Other(h).MentionCount);
        }
    }

    [Fact]
    public async Task MessageWithoutMention_DoesNotChangeMentionCount()
    {
        MentionHarness h = await CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Raise(Msg(OtherRoom, 6, mentionsMe: false));

            ConversationListItemViewModel other = Other(h);
            Assert.Equal(0, other.MentionCount);
            Assert.Equal(1, other.UnreadCount);
        }
    }

    private static ConversationListItemViewModel Other(MentionHarness h)
        => h.Vm.ConversationList.Conversations.Single(static c => c.RoomId == OtherRoom);

    private static Task<MentionHarness> CreateAsync(bool otherMuted = false)
        => MentionHarness.CreateAsync(
            members: [Member(1, "Lan")],
            extraRooms:
            [
                new ConversationRoomItem
                {
                    RoomId = OtherRoom,
                    Section = WorkspaceSection.InternalChat,
                    Kind = ConversationKind.PublicChannel,
                    Title = "khác",
                    LastSeq = 5,
                    LastReadSeq = 5,
                    IsMuted = otherMuted,
                    LastActivityAtUtc = Now.AddMinutes(-1),
                },
            ]);

    private static ChatMessageItem Msg(Guid roomId, long seq, bool mentionsMe)
        => new()
        {
            MessageId = Guid.Parse($"01930000-0000-7000-8000-{(roomId == Room ? 0xb000 : 0xc000) + seq:x12}"),
            RoomId = roomId,
            RoomSeq = seq,
            SenderId = s_peer,
            SenderName = "Peer",
            Body = "hello",
            MentionsMe = mentionsMe,
            CreatedAtUtc = Now.AddMinutes(seq),
        };
}

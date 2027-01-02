// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Shell.Services.Session;
using Nx.Socket.Chat.Rooms;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Rooms;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Session;

/// <summary>The room list shows and orders by the last message the server names, not by the time it was loaded.</summary>
public sealed class RoomListLastMessageTests
{
    private static readonly Guid s_older = Guid.Parse("01930000-0000-7000-8000-00000000a001");
    private static readonly Guid s_newer = Guid.Parse("01930000-0000-7000-8000-00000000a002");
    private static readonly Guid s_empty = Guid.Parse("01930000-0000-7000-8000-00000000a003");
    private static readonly DateTimeOffset s_at = new(2026, 3, 4, 5, 6, 7, TimeSpan.Zero);

    [Fact]
    public async Task LoadRooms_AfterAReload_OrderAndPreviewsAreThoseOfTheServer()
    {
        LocalWorkspaceStore store = MemoryStore.Open("0123456789abcdef");
        await using (store.ConfigureAwait(true))
        {
            SessionHarness harness = new([], store: store);
            await using (harness.ConfigureAwait(true))
            {
                _ = harness.Socket.Rooms.SyncRoomsAsync(Arg.Any<CancellationToken>()).Returns(new SyncRoomsOutcome(
                    OpStatus.Ok,
                    [
                        Room(s_older, seq: 90, SessionHarness.Other, "chào", s_at),
                        Room(s_newer, seq: 2, SessionHarness.Me, "vâng", s_at.AddHours(1)),
                        Room(s_empty, seq: 0, Guid.Empty, string.Empty, s_at.AddDays(-7)),
                    ]));

                _ = await harness.Session.LoadRoomsAsync().ConfigureAwait(true);
                IReadOnlyList<ConversationRoomItem> reloaded = await harness.Session.LoadRoomsAsync().ConfigureAwait(true);

                (Guid, string, string, DateTimeOffset)[] expected =
                [
                    (s_newer, "Bạn: ", "vâng", s_at.AddHours(1)),
                    (s_older, "Đồng nghiệp 0193: ", "chào", s_at),
                    (s_empty, string.Empty, string.Empty, s_at.AddDays(-7)),
                ];
                Assert.Equal(expected, Rows(reloaded));
                IReadOnlyList<ConversationRoomItem> stored = await store.LoadRoomsAsync().ConfigureAwait(true);
                Assert.Equal(expected, Rows(stored));

                // The row keeps who wrote, so that a name can be looked up for it.
                Assert.Equal(
                    [(s_older, SessionHarness.Other), (s_newer, SessionHarness.Me), (s_empty, Guid.Empty)],
                    [.. stored.OrderBy(static r => r.RoomId).Select(static r => (r.RoomId, r.LastMessageSenderId))]);
            }
        }
    }

    [Fact]
    public async Task ClearRoomHistory_TakesTheTextFromTheStoreAndAsksForTheListAgain()
    {
        LocalWorkspaceStore store = MemoryStore.Open("0123456789abcdef");
        await using (store.ConfigureAwait(true))
        {
            SessionHarness harness = new([], store: store);
            await using (harness.ConfigureAwait(true))
            {
                _ = harness.Socket.Rooms.SyncRoomsAsync(Arg.Any<CancellationToken>())
                    .Returns(new SyncRoomsOutcome(OpStatus.Ok, [Room(s_older, seq: 90, SessionHarness.Other, "chào", s_at)]));
                _ = harness.Socket.Rooms.ClearRoomHistoryAsync(s_older, 90, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
                _ = await harness.Session.LoadRoomsAsync().ConfigureAwait(true);
                int reloads = 0;
                harness.Session.Contacts.ContactsChanged += () => reloads++;

                Assert.Equal(OpStatus.Ok, await harness.Session.RoomPreferences.ClearRoomHistoryAsync(s_older, 90).ConfigureAwait(true));

                ConversationRoomItem stored = Assert.Single(await store.LoadRoomsAsync().ConfigureAwait(true));
                Assert.Equal((string.Empty, 1), (stored.LastMessagePreview, reloads));
            }
        }
    }

    [Theory]
    [InlineData(AppLocale.Vietnamese, "Bạn: ", "Đồng nghiệp 0193: ", "Người dùng đã xoá: ", "Tin nhắn đã thu hồi", "[Hình ảnh]", "[Video]", "[Tệp đính kèm]")]
    [InlineData(AppLocale.English, "You: ", "Teammate 0193: ", "Deleted user: ", "Message recalled", "[Photo]", "[Video]", "[File]")]
    public void MapRoomSummary_EachKindOfLastMessage_HasItsPreview(
        AppLocale locale,
        string mine,
        string colleague,
        string erased,
        string recalled,
        string image,
        string video,
        string file)
    {
        LocalizationService loc = new() { Locale = locale };
        ChatRoomSummarySnapshot text = Room(s_older, seq: 1, SessionHarness.Other, "xin chào", s_at);
        ChatRoomSummarySnapshot attachment = text with { LastMessagePreview = string.Empty };

        Assert.Equal((mine, "xin chào"), Preview(text with { LastMessageSenderId = SessionHarness.Me }, loc));
        Assert.Equal((colleague, "xin chào"), Preview(text, loc));
        Assert.Equal((erased, "xin chào"), Preview(text with { IsLastMessageSenderErased = true }, loc));
        Assert.Equal((colleague, recalled), Preview(attachment with { IsLastMessageRecalled = true }, loc));
        Assert.Equal((colleague, image), Preview(attachment with { LastMessageAttachment = LastMessageAttachmentKind.Image }, loc));
        Assert.Equal((colleague, video), Preview(attachment with { LastMessageAttachment = LastMessageAttachmentKind.Video }, loc));
        Assert.Equal((colleague, file), Preview(attachment with { LastMessageAttachment = LastMessageAttachmentKind.File }, loc));
    }

    private static (string Prefix, string Preview) Preview(ChatRoomSummarySnapshot snapshot, LocalizationService loc)
    {
        ConversationRoomItem item = WorkspaceModelMapper.MapRoomSummary(snapshot, SessionHarness.Me, loc, s_at);
        return (item.LastMessageSenderPrefix, item.LastMessagePreview);
    }

    private static (Guid, string, string, DateTimeOffset)[] Rows(IReadOnlyList<ConversationRoomItem> rooms)
        => [.. rooms
            .OrderByDescending(static r => r.LastActivityAtUtc)
            .Select(static r => (r.RoomId, r.LastMessageSenderPrefix, r.LastMessagePreview, r.LastActivityAtUtc))];

    private static ChatRoomSummarySnapshot Room(Guid id, long seq, Guid sender, string preview, DateTimeOffset at)
        => new(id, RoomKind.PublicChannel, "kênh", string.Empty, Guid.Empty, seq, 2, RoomMemberRole.Member, seq, 0, 0, 0)
        {
            LastMessageSeq = seq,
            LastMessageSenderId = sender,
            LastMessagePreview = preview,
            LastActivityAtUnixMs = at.ToUnixTimeMilliseconds(),
        };
}

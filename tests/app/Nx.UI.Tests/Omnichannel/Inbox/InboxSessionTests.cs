// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Shell.Services.Abstractions;
using Nx.Shell.Services.Omnichannel;
using Nx.Socket.Identity.Members;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Conversations;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.SignIn;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Omnichannel.Inbox;

/// <summary>The session's filtered inbox: what goes to the server, what comes back, and that nothing is kept.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources; sessions are disposed via await using.")]
public sealed class InboxSessionTests
{
    private static readonly string[] s_read = [OmnichannelPermissions.Read];
    private static readonly Guid s_listed = Guid.Parse("01930000-0000-7000-8000-00000000a001");
    private static readonly Guid s_found = Guid.Parse("01930000-0000-7000-8000-00000000a002");
    private static readonly Guid s_tag = Guid.Parse("01930000-0000-7000-8000-00000000a003");

    [Fact]
    public async Task APage_AsksWithEveryFilter_AndMapsTheAnswer_WithoutKeepingIt()
    {
        LocalWorkspaceStore store = MemoryStore.Open("0123456789abcdef");
        SessionHarness h = new(s_read, store: store) { Directory = [new OrganizationMemberSnapshot(SessionHarness.Other, "Lan", "lan@example.test")] };
        await using (h.ConfigureAwait(true))
        {
            await h.SeedChannelRoomsAsync(ChannelSnapshots.Conv(s_listed)).ConfigureAwait(true);
            InboxListQuery? sent = null;
            InboxPageKey? sentAfter = null;
            _ = h.Socket.Conversations.ListInboxAsync(Arg.Any<InboxListQuery>(), Arg.Any<InboxPageKey?>(), Arg.Any<CancellationToken>())
                .Returns(call =>
                {
                    (sent, sentAfter) = (call.Arg<InboxListQuery>(), call.Arg<InboxPageKey?>());
                    return Task.FromResult(new InboxListOutcome(
                        OpStatus.Ok,
                        [ChannelSnapshots.Conv(s_found, tags: [s_tag], assignees: [SessionHarness.Other])],
                        new InboxPageKey(s_found, 9)));
                });
            List<ConversationRoomItem> raised = [];
            h.Session.CustomerConversations.OmnichannelConversationChanged += raised.Add;
            InboxFilter filter = new()
            {
                NotAnswered = true,
                Unread = true,
                Phone = InboxPhoneFilter.WithoutPhone,
                AssigneeMemberId = SessionHarness.Other,
                Unassigned = true,
                TagIds = [s_tag],
                FromUnixMs = 100,
                ToUnixMs = 200,
            };

            InboxPage page = await h.Session.InboxClient!.LoadAsync(filter, new InboxKey(s_listed, 4)).ConfigureAwait(true);

            InboxListQuery query = sent!;
            Assert.True(query.NotAnswered && query.Unread && query.Unassigned);
            Assert.Equal((InboxPhoneFilter.WithoutPhone, SessionHarness.Other, 100L, 200L, 50), (query.Phone, query.AssigneeMemberId, query.LastMessageFromUnixMs, query.LastMessageToUnixMs, query.Limit));
            Assert.Equal([s_tag], query.TagIds);
            Assert.Empty(query.ChannelAccountIds);
            Assert.Equal(new InboxPageKey(s_listed, 4), sentAfter);
            ConversationRoomItem room = Assert.Single(page.Conversations);
            Assert.Equal((OpStatus.Ok, s_found, "Khách", "Lan"), (page.Status, room.RoomId, room.Title, room.AssigneeName));
            Assert.Equal([s_tag], room.ChannelTagIds);
            Assert.Equal(new InboxKey(s_found, 9), page.Next);
            Assert.Empty(raised);
            Assert.DoesNotContain(await store.LoadRoomsAsync().ConfigureAwait(true), r => r.RoomId == s_found);
        }
    }

    [Fact]
    public async Task TheNumbers_AreAskedForEveryAccount_AndMapped()
    {
        SessionHarness h = new(s_read);
        await using (h.ConfigureAwait(true))
        {
            IReadOnlyList<Guid>? accounts = null;
            _ = h.Socket.Conversations.GetInboxCountsAsync(Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
                .Returns(call =>
                {
                    accounts = call.Arg<IReadOnlyList<Guid>>();
                    return Task.FromResult(new InboxCountsOutcome(OpStatus.Ok, 1, 2, 3));
                });

            InboxTotals totals = await h.Session.InboxClient!.LoadTotalsAsync().ConfigureAwait(true);

            Assert.Equal(new InboxTotals(OpStatus.Ok, 1, 2, 3), totals);
            Assert.Empty(accounts!);
        }
    }

    [Fact]
    public async Task WithoutTheRightToRead_NothingIsAsked()
    {
        SessionHarness h = new([]);
        await using (h.ConfigureAwait(true))
        {
            InboxPage page = await h.Session.InboxClient!.LoadAsync(new InboxFilter(), after: null).ConfigureAwait(true);
            InboxTotals totals = await h.Session.InboxClient.LoadTotalsAsync().ConfigureAwait(true);

            Assert.Equal((OpStatus.Forbidden, OpStatus.Forbidden), (page.Status, totals.Status));
            Assert.DoesNotContain(h.Socket.Conversations.ReceivedCalls(), static c => c.GetMethodInfo().Name.Contains("Inbox", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task ARefusal_IsAnsweredAsItIs_WithoutRows()
    {
        SessionHarness h = new(s_read);
        await using (h.ConfigureAwait(true))
        {
            _ = h.Socket.Conversations.ListInboxAsync(Arg.Any<InboxListQuery>(), Arg.Any<InboxPageKey?>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new InboxListOutcome(OpStatus.Unavailable, [], null)));

            InboxPage page = await h.Session.InboxClient!.LoadAsync(new InboxFilter(), after: null).ConfigureAwait(true);

            Assert.Equal(OpStatus.Unavailable, page.Status);
            Assert.Empty(page.Conversations);
            Assert.Null(page.Next);
        }
    }

    [Fact]
    public async Task AWithheldDevice_AsksNothing_EvenWithTheRightStillOnPaper()
    {
        IConversationSocketClient socket = Substitute.For<IConversationSocketClient>();
        InboxSessionService service = Service(socket, Reader(out _), isWithheld: true);

        InboxPage page = await service.LoadAsync(new InboxFilter(), after: null).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, page.Status);
        Assert.Empty(socket.ReceivedCalls());
    }

    [Fact]
    public async Task TheRightGoingWhileNamesAreRead_LeavesNoRows()
    {
        IConversationSocketClient socket = Listing();
        ReaderState state = Reader(out Action revoke);
        InboxSessionService service = Service(socket, state, names: () => revoke());

        InboxPage page = await service.LoadAsync(new InboxFilter(), after: null).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, page.Status);
        Assert.Empty(page.Conversations);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARow_SaysWhetherItsAccountCanSend(bool unavailable)
    {
        InboxSessionService service = Service(Listing(), Reader(out _), sendUnavailable: unavailable);

        InboxPage page = await service.LoadAsync(new InboxFilter(), after: null).ConfigureAwait(true);

        Assert.Equal(unavailable, Assert.Single(page.Conversations).IsExternalSendUnavailable);
    }

    [Fact]
    public async Task ARemovalOfARowOnlyTheFilterHolds_IsAnnounced()
    {
        SessionHarness h = new(s_read);
        await using (h.ConfigureAwait(true))
        {
            await h.SeedChannelRoomsAsync(ChannelSnapshots.Conv(s_listed)).ConfigureAwait(true);
            List<Guid> gone = [];
            h.Session.CustomerConversations.OmnichannelConversationGone += gone.Add;

            h.PushConversationRemoved(s_found);
            h.PushConversationRemoved(s_found);

            Assert.Equal([s_found], gone);
        }
    }

    [Fact]
    public async Task PinAndMarkUnread_OnARowOnlyTheFilterHolds_AreMarkers_AndNothingIsStored()
    {
        LocalWorkspaceStore store = MemoryStore.Open("0123456789abcdef");
        SessionHarness h = new(s_read, store: store);
        await using (h.ConfigureAwait(true))
        {
            (List<ConversationRoomItem> changed, List<ConversationRoomItem> pushed) = await ListUnheldAsync(h).ConfigureAwait(true);
            _ = h.Socket.Conversations
                .SetConversationMarkerAsync(s_found, Arg.Any<ConversationMarkerKind>(), Arg.Any<bool>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(OpStatus.Ok));

            OpStatus pin = await h.Session.SetRoomPreferenceAsync(s_found, isPinned: true, 0, isHidden: false).ConfigureAwait(true);
            OpStatus unread = await h.Session.CustomerConversations.SetOmnichannelManualUnreadAsync(s_found, unread: true).ConfigureAwait(true);

            Assert.Equal((OpStatus.Ok, OpStatus.Ok), (pin, unread));
            _ = await h.Socket.Conversations.Received(1)
                .SetConversationMarkerAsync(s_found, ConversationMarkerKind.Pin, true, 0, Arg.Any<CancellationToken>()).ConfigureAwait(true);
            _ = await h.Socket.Rooms.DidNotReceiveWithAnyArgs().SetRoomPreferenceAsync(default, default, default, default).ConfigureAwait(true);
            Assert.Equal((true, false), (changed[0].IsPinned, changed[0].IsMarkedUnread));
            Assert.Equal((true, true), (changed[^1].IsPinned, changed[^1].IsMarkedUnread));

            // Pinned already: the same pin again asks nothing.
            _ = await h.Session.SetRoomPreferenceAsync(s_found, isPinned: true, 0, isHidden: false).ConfigureAwait(true);
            _ = await h.Socket.Conversations.Received(1)
                .SetConversationMarkerAsync(s_found, ConversationMarkerKind.Pin, true, 0, Arg.Any<CancellationToken>()).ConfigureAwait(true);

            Assert.Empty(pushed);
            Assert.DoesNotContain(await store.LoadRoomsAsync().ConfigureAwait(true), static r => r.RoomId == s_found);
        }
    }

    [Fact]
    public async Task AMarkerPush_ForARowOnlyTheFilterHolds_ChangesIt()
    {
        SessionHarness h = new(s_read);
        await using (h.ConfigureAwait(true))
        {
            (List<ConversationRoomItem> changed, List<ConversationRoomItem> pushed) = await ListUnheldAsync(h).ConfigureAwait(true);

            h.PushConversationMarker(new ConversationMarkerSnapshot(s_found, Pinned: true, MutedUntilUnixMs: 0, ManualUnread: true));

            ConversationRoomItem row = Assert.Single(changed);
            Assert.Equal((s_found, true, true), (row.RoomId, row.IsPinned, row.IsMarkedUnread));
            Assert.Empty(pushed);

            // Without the right to read, a listed row says nothing any more.
            h.PushMemberPermissions();
            h.PushConversationMarker(new ConversationMarkerSnapshot(s_found, Pinned: false, MutedUntilUnixMs: 0, ManualUnread: false));
            _ = Assert.Single(changed);
        }
    }

    [Fact]
    public async Task AHeldRow_IsAnnouncedByTheSessionAlone()
    {
        SessionHarness h = new(s_read);
        await using (h.ConfigureAwait(true))
        {
            (List<ConversationRoomItem> changed, List<ConversationRoomItem> pushed) = await ListUnheldAsync(h, held: s_found).ConfigureAwait(true);

            h.PushConversationMarker(new ConversationMarkerSnapshot(s_found, Pinned: true, MutedUntilUnixMs: 0, ManualUnread: false));

            Assert.Empty(changed);
            Assert.True(Assert.Single(pushed).IsPinned);
        }
    }

    [Theory]
    [InlineData("withheld")]
    [InlineData("list-refused")]
    [InlineData("disposed")]
    public async Task LosingTheCustomers_ForgetsEveryListedRow(string how)
    {
        SessionHarness h = new(s_read);
        await using (h.ConfigureAwait(true))
        {
            _ = await ListUnheldAsync(h).ConfigureAwait(true);
            InboxSessionService inbox = (InboxSessionService)h.Session.InboxClient!;
            Assert.True(inbox.TryGetListed(s_found, out _));

            switch (how)
            {
                case "withheld":
                    h.PushMemberPermissions();
                    h.PushMemberPermissions(s_read);
                    break;
                case "list-refused":
                    _ = h.Socket.Conversations.SyncConversationsAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
                        .Returns(new SyncConversationsOutcome(OpStatus.Forbidden, []));
                    _ = await h.Session.LoadRoomsAsync().ConfigureAwait(true);
                    break;
                default:
                    await h.Session.DisposeAsync().ConfigureAwait(true);
                    break;
            }

            Assert.False(inbox.TryGetListed(s_found, out _));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APageThatAnswersAfterALoss_PutsNothingBack(bool everything)
    {
        SessionHarness h = new(s_read);
        await using (h.ConfigureAwait(true))
        {
            await h.SeedChannelRoomsAsync(ChannelSnapshots.Conv(s_listed)).ConfigureAwait(true);
            TaskCompletionSource<InboxListOutcome> answer = new();
            _ = h.Socket.Conversations.ListInboxAsync(Arg.Any<InboxListQuery>(), Arg.Any<InboxPageKey?>(), Arg.Any<CancellationToken>())
                .Returns(answer.Task);
            Task<InboxPage> asked = h.Session.InboxClient!.LoadAsync(new InboxFilter(), after: null);

            if (everything)
            {
                h.PushMemberPermissions();
                h.PushMemberPermissions(s_read);
            }
            else
            {
                h.PushConversationRemoved(s_found);
            }

            answer.SetResult(new InboxListOutcome(OpStatus.Ok, [ChannelSnapshots.Conv(s_found)], null));
            _ = await asked.ConfigureAwait(true);

            Assert.False(((InboxSessionService)h.Session.InboxClient).TryGetListed(s_found, out _));
        }
    }

    [Fact]
    public async Task ARemovedRow_IsForgotten_AndItsNextRemovalIsAnnouncedAgain()
    {
        SessionHarness h = new(s_read);
        await using (h.ConfigureAwait(true))
        {
            _ = await ListUnheldAsync(h).ConfigureAwait(true);
            InboxSessionService inbox = (InboxSessionService)h.Session.InboxClient!;
            List<Guid> gone = [];
            h.Session.CustomerConversations.OmnichannelConversationGone += gone.Add;

            h.PushConversationRemoved(s_found);
            Assert.False(inbox.TryGetListed(s_found, out _));

            // Given back, and only the filter lists it: the session never holds it.
            _ = await inbox.LoadAsync(new InboxFilter(), after: null).ConfigureAwait(true);
            Assert.True(inbox.TryGetListed(s_found, out _));
            h.PushConversationRemoved(s_found);

            Assert.Equal([s_found, s_found], gone);
        }
    }

    [Fact]
    public async Task ARowForgottenWhileItsMarkerIsApplied_IsNotPutBack()
    {
        SessionHarness h = new(s_read);
        await using (h.ConfigureAwait(true))
        {
            (List<ConversationRoomItem> changed, _) = await ListUnheldAsync(h).ConfigureAwait(true);
            InboxSessionService inbox = (InboxSessionService)h.Session.InboxClient!;

            inbox.Change(
                s_found,
                row =>
                {
                    _ = inbox.Forget(s_found);
                    return row;
                },
                announce: true);

            Assert.False(inbox.TryGetListed(s_found, out _));
            Assert.Empty(changed);
        }
    }

    [Fact]
    public async Task AConversationTheServerNoLongerKnows_IsForgotten()
    {
        SessionHarness h = new(s_read);
        await using (h.ConfigureAwait(true))
        {
            _ = await ListUnheldAsync(h, held: s_found).ConfigureAwait(true);
            _ = h.Socket.ChannelMessages.SyncConversationAsync(s_found, Arg.Any<long>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
                .Returns(new SyncConversationOutcome(OpStatus.NotFound, false, 0, []));

            _ = await h.Session.LoadMessagesAsync(s_found).ConfigureAwait(true);

            Assert.False(((InboxSessionService)h.Session.InboxClient!).TryGetListed(s_found, out _));
        }
    }

    // A page that lists s_found, which the session holds only when told to.
    private static async Task<(List<ConversationRoomItem> Changed, List<ConversationRoomItem> Pushed)> ListUnheldAsync(SessionHarness h, Guid? held = null)
    {
        await h.SeedChannelRoomsAsync(ChannelSnapshots.Conv(held ?? s_listed)).ConfigureAwait(true);
        _ = h.Socket.Conversations.ListInboxAsync(Arg.Any<InboxListQuery>(), Arg.Any<InboxPageKey?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new InboxListOutcome(OpStatus.Ok, [ChannelSnapshots.Conv(s_found)], null)));
        _ = await h.Session.InboxClient.LoadAsync(new InboxFilter(), after: null).ConfigureAwait(true);
        List<ConversationRoomItem> changed = [];
        List<ConversationRoomItem> pushed = [];
        h.Session.InboxClient.RowChanged += changed.Add;
        h.Session.CustomerConversations.OmnichannelConversationChanged += pushed.Add;
        return (changed, pushed);
    }

    private static IConversationSocketClient Listing()
    {
        IConversationSocketClient socket = Substitute.For<IConversationSocketClient>();
        _ = socket.ListInboxAsync(Arg.Any<InboxListQuery>(), Arg.Any<InboxPageKey?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new InboxListOutcome(OpStatus.Ok, [ChannelSnapshots.Conv(s_found)], null)));
        return socket;
    }

    private static ReaderState Reader(out Action revoke)
    {
        ReaderState state = new() { OmnichannelPermissions = OmnichannelPermissionSet.Create(new HashSet<string>(s_read)) };
        revoke = () => state.OmnichannelPermissions = OmnichannelPermissionSet.Empty;
        return state;
    }

    private static InboxSessionService Service(
        IConversationSocketClient socket,
        IWorkspaceSessionState state,
        bool isWithheld = false,
        bool sendUnavailable = false,
        Action? names = null)
        => new(
            socket,
            state,
            () => isWithheld,
            (_, _) =>
            {
                names?.Invoke();
                return Task.FromResult<IReadOnlyDictionary<Guid, string>>(new Dictionary<Guid, string>());
            },
            _ => sendUnavailable,
            new LocalizationService());

    private sealed class ReaderState : IWorkspaceSessionState
    {
        public ServerAccountDescriptor Account { get; set; } = SessionHarness.NewAccount();

        public OmnichannelPermissionSet OmnichannelPermissions { get; set; } = OmnichannelPermissionSet.Empty;

        public bool IsDisposed => false;

        public string QuoteAuthorFallback => string.Empty;
    }
}

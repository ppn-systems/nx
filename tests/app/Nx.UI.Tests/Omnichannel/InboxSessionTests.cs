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
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;
using Nx.Socket.Omnichannel;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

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
        InMemoryLocalWorkspaceStore store = new("0123456789abcdef");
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
            h.Session.OmnichannelConversationChanged += raised.Add;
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

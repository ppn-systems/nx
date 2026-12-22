// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Socket.Omnichannel;
using Nx.UI.Core.Models;
using Xunit;

namespace Nx.UI.Tests.Session;

/// <summary>Facade behaviour of the channel-contact and channel-account concerns.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources; sessions are disposed via await using.")]
public sealed class ChannelContactAndAccountBehaviourTests
{
    private static readonly string[] s_read = [OmnichannelPermissions.Read];
    private static readonly string[] s_readHandle = [OmnichannelPermissions.Read, OmnichannelPermissions.Handle];
    private static readonly Guid s_roomA = Guid.Parse("01930000-0000-7000-8000-00000000c001");
    private static readonly Guid s_roomB = Guid.Parse("01930000-0000-7000-8000-00000000c002");
    private static readonly Guid s_roomC = Guid.Parse("01930000-0000-7000-8000-00000000c003");
    private static readonly Guid s_otherContact = Guid.Parse("01930000-0000-7000-8000-00000000c101");
    private static readonly Guid s_otherAccount = Guid.Parse("01930000-0000-7000-8000-00000000c201");

    [Fact]
    public async Task UpdateCustomerInfo_GatesAreCheckedInOrder_ForbiddenThenInvalidThenNotFound()
    {
        SessionHarness denied = new(s_read);
        await using (denied.ConfigureAwait(true))
        {
            await denied.SeedChannelRoomsAsync(ChannelSnapshots.Conv(s_roomA)).ConfigureAwait(true);
            Assert.Equal(OpStatus.Forbidden, await denied.Session.UpdateOmnichannelCustomerInfoAsync(s_roomA, "  ", "1").ConfigureAwait(true));
            await AssertNoContactCallAsync(denied).ConfigureAwait(true);
        }

        SessionHarness h = new(s_readHandle);
        await using (h.ConfigureAwait(true))
        {
            await h.SeedChannelRoomsAsync(
                ChannelSnapshots.Conv(s_roomA),
                ChannelSnapshots.Conv(s_roomB, contact: Guid.Empty)).ConfigureAwait(true);

            Assert.Equal(OpStatus.Invalid, await h.Session.UpdateOmnichannelCustomerInfoAsync(s_roomA, "   ", "1").ConfigureAwait(true));
            Assert.Equal(OpStatus.Invalid, await h.Session.UpdateOmnichannelCustomerInfoAsync(Guid.NewGuid(), string.Empty, "1").ConfigureAwait(true));
            Assert.Equal(OpStatus.NotFound, await h.Session.UpdateOmnichannelCustomerInfoAsync(Guid.NewGuid(), "Lan", "1").ConfigureAwait(true));
            Assert.Equal(OpStatus.NotFound, await h.Session.UpdateOmnichannelCustomerInfoAsync(s_roomB, "Lan", "1").ConfigureAwait(true));
            await AssertNoContactCallAsync(h).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task UpdateCustomerInfo_SocketThrows_MapsToFault_AndKeepsTheRoom()
    {
        SessionHarness h = new(s_readHandle);
        await using (h.ConfigureAwait(true))
        {
            await h.SeedChannelRoomsAsync(ChannelSnapshots.Conv(s_roomA)).ConfigureAwait(true);
            _ = h.Socket.ChannelContacts.UpdateChannelContactAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns<OpStatus>(_ => throw new InvalidOperationException("down"));

            Assert.Equal(OpStatus.Fault, await h.Session.UpdateOmnichannelCustomerInfoAsync(s_roomA, "Lan", "1").ConfigureAwait(true));

            _ = h.Socket.ChannelContacts.UpdateChannelContactAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(OpStatus.Ok);
            Assert.Equal(OpStatus.Ok, await h.Session.UpdateOmnichannelCustomerInfoAsync(s_roomA, "Lan", "1").ConfigureAwait(true));

            _ = h.Socket.ChannelContacts.UpdateChannelContactAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns<OpStatus>(_ => throw new OperationCanceledException());
            _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => h.Session.UpdateOmnichannelCustomerInfoAsync(s_roomA, "Lan", "1")).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task LoadContact_SocketThrows_MapsToFault()
    {
        SessionHarness h = new(s_read);
        await using (h.ConfigureAwait(true))
        {
            await h.SeedChannelRoomsAsync(ChannelSnapshots.Conv(s_roomA)).ConfigureAwait(true);
            _ = h.Socket.ChannelContacts.GetChannelContactAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns<GetChannelContactOutcome>(_ => throw new InvalidOperationException("down"));

            (OpStatus status, string phone) = await h.Session.LoadOmnichannelContactAsync(s_roomA).ConfigureAwait(true);

            Assert.Equal(OpStatus.Fault, status);
            Assert.Equal(string.Empty, phone);

            _ = h.Socket.ChannelContacts.GetChannelContactAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns<GetChannelContactOutcome>(_ => throw new OperationCanceledException());
            _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => h.Session.LoadOmnichannelContactAsync(s_roomA)).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ContactPush_UpdatesEveryMatchingRoom_PersistsAndRaisesOncePerRoom_BlankNameKeepsTitle()
    {
        LoggedWorkspaceStore store = new();
        SessionHarness h = new(s_read, store: store);
        await using (h.ConfigureAwait(true))
        {
            await h.SeedChannelRoomsAsync(
                ChannelSnapshots.Conv(s_roomA),
                ChannelSnapshots.Conv(s_roomB),
                ChannelSnapshots.Conv(s_roomC, contact: s_otherContact)).ConfigureAwait(true);
            List<ConversationRoomItem> raised = [];
            h.Session.OmnichannelConversationChanged += raised.Add;

            h.PushChannelContact(new ChannelContactSnapshot(ChannelSnapshots.Contact, "Mới", "0901", Guid.Empty, [], 0));

            Assert.Equal(2, raised.Count);
            Assert.All(raised, r =>
            {
                Assert.Equal("Mới", r.Title);
                Assert.Equal("0901", r.CustomerHandle);
            });
            Assert.DoesNotContain(raised, r => r.RoomId == s_roomC);
            Assert.Equal(2, h.Log.Count(e => e == "UpsertRoom"));

            raised.Clear();
            h.PushChannelContact(new ChannelContactSnapshot(ChannelSnapshots.Contact, "  ", "0902", Guid.Empty, [], 0));

            Assert.Equal(2, raised.Count);
            Assert.All(raised, r =>
            {
                Assert.Equal("Mới", r.Title);
                Assert.Equal("0902", r.CustomerHandle);
            });
        }
    }

    [Fact]
    public async Task AccountPush_RaisesConversationChangedPerAffectedRoomThenNoticesOnce()
    {
        SessionHarness h = new(s_read);
        await using (h.ConfigureAwait(true))
        {
            await h.SeedChannelRoomsAsync(
                ChannelSnapshots.Conv(s_roomA),
                ChannelSnapshots.Conv(s_roomB),
                ChannelSnapshots.Conv(s_roomC, account: s_otherAccount)).ConfigureAwait(true);
            h.Session.OmnichannelConversationChanged += r => h.Mark("Conversation:" + (r.IsExternalSendUnavailable ? "unavailable" : "available"));
            h.Session.ChannelAccountNoticesChanged += _ => h.Mark("Notices");

            h.PushChannelAccount(ChannelSnapshots.AccountSnap(ChannelAccountState.NeedsRelogin));

            string[] events = [.. h.Log.Where(e => e.StartsWith("Conversation:", StringComparison.Ordinal) || e == "Notices")];
            Assert.Equal(["Conversation:unavailable", "Conversation:unavailable", "Notices"], events);
        }
    }

    [Fact]
    public async Task AccountPush_UnchangedAvailability_RaisesNoRoomEvent()
    {
        SessionHarness h = new(s_read);
        await using (h.ConfigureAwait(true))
        {
            await h.SeedChannelRoomsAsync(ChannelSnapshots.Conv(s_roomA)).ConfigureAwait(true);
            int rooms = 0;
            int notices = 0;
            h.Session.OmnichannelConversationChanged += _ => rooms++;
            h.Session.ChannelAccountNoticesChanged += _ => notices++;

            h.PushChannelAccount(ChannelSnapshots.AccountSnap(ChannelAccountState.Active));

            Assert.Equal(0, rooms);
            Assert.Equal(1, notices);
        }
    }

    [Fact]
    public async Task RefreshAccounts_NotOk_KeepsPreviousStates_AndRaisesNoNotices()
    {
        SessionHarness h = new(s_read);
        await using (h.ConfigureAwait(true))
        {
            _ = h.Socket.ChannelAccounts.ListChannelAccountsAsync(Arg.Any<CancellationToken>()).Returns(
                new ListChannelAccountsOutcome(OpStatus.Ok, [ChannelSnapshots.AccountSnap(ChannelAccountState.NeedsRelogin)], true));
            int notices = 0;
            h.Session.ChannelAccountNoticesChanged += _ => notices++;
            await h.SeedChannelRoomsAsync(ChannelSnapshots.Conv(s_roomA)).ConfigureAwait(true);
            Assert.Equal(1, notices);

            _ = h.Socket.ChannelAccounts.ListChannelAccountsAsync(Arg.Any<CancellationToken>()).Returns(
                new ListChannelAccountsOutcome(OpStatus.Unavailable, [], false));
            IReadOnlyList<ConversationRoomItem> rooms = await h.Session.LoadRoomsAsync().ConfigureAwait(true);

            Assert.Equal(1, notices);
            Assert.True(Assert.Single(rooms).IsExternalSendUnavailable);
            ChannelAccountNoticeItem notice = Assert.Single(await h.Session.LoadChannelAccountNoticesAsync().ConfigureAwait(true));
            Assert.Equal("Zalo A", notice.DisplayName);
        }
    }

    [Fact]
    public async Task RefreshAccounts_Throws_IsSwallowed()
    {
        SessionHarness h = new(s_read);
        await using (h.ConfigureAwait(true))
        {
            _ = h.Socket.ChannelAccounts.ListChannelAccountsAsync(Arg.Any<CancellationToken>())
                .Returns<ListChannelAccountsOutcome>(_ => throw new InvalidOperationException("down"));

            await h.SeedChannelRoomsAsync(ChannelSnapshots.Conv(s_roomA)).ConfigureAwait(true);

            IReadOnlyList<ConversationRoomItem> rooms = await h.Session.LoadRoomsAsync().ConfigureAwait(true);
            _ = Assert.Single(rooms, r => r.Section == WorkspaceSection.Omnichannel);
        }
    }

    [Fact]
    public async Task Notices_AreRaisedOnceByARefresh()
    {
        SessionHarness h = new(s_read);
        await using (h.ConfigureAwait(true))
        {
            _ = h.Socket.ChannelAccounts.ListChannelAccountsAsync(Arg.Any<CancellationToken>()).Returns(
                new ListChannelAccountsOutcome(OpStatus.Ok, [ChannelSnapshots.AccountSnap(ChannelAccountState.NeedsRelogin)], true));
            List<IReadOnlyList<ChannelAccountNoticeItem>> raised = [];
            h.Session.ChannelAccountNoticesChanged += raised.Add;

            await h.SeedChannelRoomsAsync(ChannelSnapshots.Conv(s_roomA)).ConfigureAwait(true);
            _ = Assert.Single(raised);
            _ = await h.Session.LoadRoomsAsync().ConfigureAwait(true);

            Assert.Equal(2, raised.Count);
            Assert.All(raised, n => Assert.Equal("Zalo A", Assert.Single(n).DisplayName));
        }
    }

    [Fact]
    public async Task IsChannelAccountManager_EmptyIds_AreFalse()
    {
        SessionHarness h = new(s_read);
        await using (h.ConfigureAwait(true))
        {
            _ = h.Socket.ChannelAccounts.ListChannelAccountsAsync(Arg.Any<CancellationToken>()).Returns(
                new ListChannelAccountsOutcome(OpStatus.Ok, [ChannelSnapshots.AccountSnap(ChannelAccountState.Active, manager: SessionHarness.Me)], true));
            await h.SeedChannelRoomsAsync(ChannelSnapshots.Conv(s_roomA)).ConfigureAwait(true);

            Assert.False(h.Session.IsChannelAccountManager(Guid.Empty));
            Assert.False(h.Session.IsChannelAccountManager(s_otherAccount));
            Assert.True(h.Session.IsChannelAccountManager(ChannelSnapshots.Account));
        }
    }

    private static async Task AssertNoContactCallAsync(SessionHarness h)
    {
        _ = await h.Socket.ChannelContacts.DidNotReceive().UpdateChannelContactAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await h.Socket.ChannelContacts.DidNotReceive().GetChannelContactAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }
}

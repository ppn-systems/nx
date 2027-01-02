// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Contacts;
using Xunit;

namespace Nx.UI.Tests.Contacts;

/// <summary>The contacts say whether they load, failed or are known, and overlapping reads do not undo each other.</summary>
public sealed class ContactsLoadStateTests
{
    private static readonly Guid s_stranger = Guid.Parse("01930000-0000-7000-8000-0000000000df");
    private static readonly Guid s_strangerRoom = Guid.Parse("01930000-0000-7000-8000-0000000000ef");

    private readonly EmptyListSession _server = new();
    private int _asked;

    public enum Fails
    {
        Refused,
        Thrown,
        Cancelled,
    }

    [Theory]
    [InlineData(Fails.Refused)]
    [InlineData(Fails.Thrown)]
    [InlineData(Fails.Cancelled)]
    public async Task AFirstReadThatFails_IsSaid_AndAPressedRetryAsksOnce(Fails how)
    {
        TaskCompletionSource<ContactsSnapshot> first = this.Holds();
        WorkspaceViewModel vm = _server.Create();
        await using (vm.ConfigureAwait(true))
        {
            Assert.False(vm.Contacts.IsLoadFailed);
            Task opened = vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Contacts);
            Assert.False(vm.Contacts.IsLoadFailed);

            End(first, how);
            _ = await Record.ExceptionAsync(() => opened).ConfigureAwait(true);
            Assert.True(vm.Contacts.IsLoadFailed);
            Assert.False(vm.Contacts.SaysNoFriends);

            TaskCompletionSource<ContactsSnapshot> again = this.Holds();
            int before = _asked;
            Task retry = vm.Contacts.RetryLoadCommand.ExecuteAsync(null);
            Task twice = vm.Contacts.RetryLoadCommand.ExecuteAsync(null);
            Assert.Equal(before + 1, _asked);
            Assert.False(vm.Contacts.IsLoadFailed);

            again.SetResult(Friends(2));
            await Task.WhenAll(retry, twice).ConfigureAwait(true);
            Assert.True(vm.Contacts.IsKnown);
            Assert.Equal(2, vm.Contacts.Friends.TotalFriendsCount);
        }
    }

    [Fact]
    public async Task OpeningTheContacts_WithAReadThatTimesOut_LetsNothingOut_UntilTheyAreKnown()
    {
        this.Answers(() => Task.FromException<ContactsSnapshot>(new TimeoutException("no answer")));
        WorkspaceViewModel vm = _server.Create();
        await using (vm.ConfigureAwait(true))
        {
            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Contacts).ConfigureAwait(true);
            Assert.True(vm.Contacts.IsLoadFailed);
            await vm.Contacts.RetryLoadCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.True(vm.Contacts.IsLoadFailed);

            this.Answers(() => Task.FromResult(Friends(1)));
            await vm.Contacts.RefreshAsync().ConfigureAwait(true);
            Assert.False(vm.Contacts.IsLoadFailed);

            this.Answers(() => Task.FromException<ContactsSnapshot>(new TimeoutException("no answer")));
            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.InternalChat).ConfigureAwait(true);
            _ = await Assert.ThrowsAsync<TimeoutException>(() => vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Contacts)).ConfigureAwait(true);
            Assert.False(vm.Contacts.IsLoadFailed);
        }
    }

    [Theory]
    [InlineData(Fails.Refused)]
    [InlineData(Fails.Thrown)]
    public async Task AKnownList_IsNotTouchedByAFailedRead(Fails how)
    {
        ConversationRoomItem stranger = new()
        {
            RoomId = s_strangerRoom,
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.Direct,
            PeerMemberId = s_stranger,
            Title = "Người lạ",
        };
        _server.Stored(stranger);
        _server.Served(stranger);
        this.Answers(() => Task.FromResult(Friends(6) with { IncomingRequests = [Request()] }));
        WorkspaceViewModel vm = _server.Create();
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);
            await vm.SelectRoomAsync(s_strangerRoom).ConfigureAwait(true);
            Assert.True(vm.Room.Relationship.ShowStrangerBanner);
            ContactListRowViewModel[] rows = [.. vm.Contacts.Friends.FriendRows];
            Guid[] listed = [.. vm.ConversationList.Conversations.Select(static r => r.RoomId)];
            Assert.Equal(6, rows.OfType<FriendContactItemViewModel>().Count());

            TaskCompletionSource<ContactsSnapshot> held = this.Holds();
            Task read = vm.Contacts.RefreshAsync();
            _server.Time.Advance(TimeSpan.FromSeconds(1));
            Assert.False(vm.Contacts.Placeholder.IsShown);
            End(held, how);
            _ = await Record.ExceptionAsync(() => read).ConfigureAwait(true);

            Assert.False(vm.Contacts.IsLoadFailed);
            Assert.False(vm.Contacts.Placeholder.IsShown);
            Assert.Equal(rows, vm.Contacts.Friends.FriendRows);
            Assert.Equal(1, vm.PendingContactsBadgeCount);
            Assert.Equal(listed, vm.ConversationList.Conversations.Select(static r => r.RoomId));
            Assert.True(vm.Room.Relationship.ShowStrangerBanner);
        }
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 3)]
    public async Task OfTwoReads_AnOlderAnswerIsDropped_UnlessTheNewerOneFailed(bool newerRefused, int friends)
    {
        TaskCompletionSource<ContactsSnapshot> older = this.Holds();
        WorkspaceViewModel vm = _server.Create();
        await using (vm.ConfigureAwait(true))
        {
            Task first = vm.Contacts.RefreshAsync();
            TaskCompletionSource<ContactsSnapshot> newer = this.Holds();
            Task second = vm.Contacts.RefreshAsync();

            newer.SetResult(newerRefused ? ContactsSnapshot.Empty : Friends(1));
            await second.ConfigureAwait(true);
            // One read still runs: the contacts load, they have not failed.
            Assert.False(vm.Contacts.IsLoadFailed);

            older.SetResult(Friends(3));
            await first.ConfigureAwait(true);
            Assert.Equal(friends, vm.Contacts.Friends.TotalFriendsCount);
        }
    }

    [Fact]
    public async Task AReconnectWithAnAnswer_EndsTheFailure()
    {
        this.Answers(() => Task.FromResult(ContactsSnapshot.Empty));
        WorkspaceViewModel vm = _server.Create();
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);
            Assert.True(vm.Contacts.IsLoadFailed);

            _server.Connect(WorkspaceConnectionState.Reconnecting);
            this.Answers(() => Task.FromResult(Friends(2)));
            _server.Connect(WorkspaceConnectionState.Connected);

            Assert.True(vm.Contacts.IsKnown);
            Assert.False(vm.Contacts.IsLoadFailed);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClosingTheWorkspace_DuringAHeldRead_ShowsNothingLater(bool answered)
    {
        TaskCompletionSource<ContactsSnapshot> held = this.Holds();
        WorkspaceViewModel vm = _server.Create();
        Task read = vm.Contacts.RefreshAsync();
        await vm.DisposeAsync().ConfigureAwait(true);

        _server.Time.Advance(TimeSpan.FromSeconds(1));
        Assert.False(vm.Contacts.Placeholder.IsShown);
        held.SetResult(answered ? Friends(2) : ContactsSnapshot.Empty);
        await read.ConfigureAwait(true);
        Assert.False(vm.Contacts.IsKnown);
        Assert.Equal(0, vm.Contacts.Friends.TotalFriendsCount);
        Assert.False(vm.Contacts.Placeholder.IsShown);
        Assert.False(vm.Contacts.IsLoadFailed);
    }

    private static ContactsSnapshot Friends(int count) => new()
    {
        Friends =
        [
            .. Enumerable.Range(1, count).Select(static i => new FriendContactItem
            {
                MemberId = Guid.Parse($"01930000-0000-7000-8000-0000000000f{i}"),
                DisplayName = $"Bạn {i}",
                Email = "ban@example.test",
            }),
        ],
    };

    private static FriendRequestItem Request() => new()
    {
        RequestId = Guid.Parse("01930000-0000-7000-8000-0000000000e1"),
        PeerMemberId = Guid.Parse("01930000-0000-7000-8000-0000000000e2"),
        PeerDisplayName = "Người gửi",
    };

    private static void End(TaskCompletionSource<ContactsSnapshot> held, Fails how)
    {
        if (how == Fails.Refused)
        {
            held.SetResult(ContactsSnapshot.Empty);
        }
        else if (how == Fails.Thrown)
        {
            held.SetException(new InvalidOperationException("no answer"));
        }
        else
        {
            held.SetCanceled();
        }
    }

    private TaskCompletionSource<ContactsSnapshot> Holds()
    {
        TaskCompletionSource<ContactsSnapshot> answer = new();
        this.Answers(() => answer.Task);
        return answer;
    }

    private void Answers(Func<Task<ContactsSnapshot>> answer)
        => _ = _server.Session.Contacts.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(_ =>
        {
            _asked++;
            return answer();
        });
}

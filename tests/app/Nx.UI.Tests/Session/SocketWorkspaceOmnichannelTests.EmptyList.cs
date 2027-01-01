// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Shell.Services.Session;
using Nx.Socket.Chat.Contacts;
using Nx.Socket.Chat.Rooms;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Omnichannel.Accounts;
using Nx.Socket.Omnichannel.Conversations;
using Nx.Socket.Omnichannel.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Workspace;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace;
using Xunit;
using State = Nx.UI.ViewModels.Workspace.Conversations.ConversationListEmptyState;

namespace Nx.UI.Tests.Session;

// What the empty conversation list says, through the real session over the fake socket.
public sealed partial class SocketWorkspaceOmnichannelTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EmptyList_RoomListNotAnswered_CouldNotBeLoaded_InBothSections(bool throws)
    {
        ISocketSession socket = CreateSocket(out _, out _);
        if (throws)
        {
            _ = socket.Rooms.SyncRoomsAsync(Arg.Any<CancellationToken>())
                .Returns(_ => Task.FromException<SyncRoomsOutcome>(new TimeoutException()));
        }
        else
        {
            _ = socket.Rooms.SyncRoomsAsync(Arg.Any<CancellationToken>()).Returns(new SyncRoomsOutcome(OpStatus.Unavailable, []));
        }

        await InWorkspaceAsync(socket, async vm =>
        {
            Assert.Equal(State.LoadFailed, vm.ConversationList.EmptyState);
            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
            Assert.Equal(State.LoadFailed, vm.ConversationList.EmptyState);

            // Asked again, and answered this time.
            ArrangeNoRooms(socket);
            await vm.ConversationList.RetryLoadCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.Equal(State.NoCustomerMessages, vm.ConversationList.EmptyState);
            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.InternalChat).ConfigureAwait(true);
            Assert.Equal(State.NoChats, vm.ConversationList.EmptyState);
        }).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EmptyList_ConversationListNotAnswered_OnlyTheInboxCouldNotBeLoaded(bool throws)
    {
        ISocketSession socket = CreateSocket(out _, out _);
        ArrangeNoRooms(socket);
        if (throws)
        {
            _ = socket.Conversations.SyncConversationsAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
                .Returns(_ => Task.FromException<SyncConversationsOutcome>(new TimeoutException()));
        }
        else
        {
            _ = socket.Conversations.SyncConversationsAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
                .Returns(new SyncConversationsOutcome(OpStatus.Unavailable, []));
        }

        await InWorkspaceAsync(socket, async vm =>
        {
            Assert.Equal(State.NoChats, vm.ConversationList.EmptyState);
            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
            Assert.Equal(State.LoadFailed, vm.ConversationList.EmptyState);

            ArrangeChannelRooms(socket);
            await vm.ConversationList.RetryLoadCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.Equal(State.NoCustomerMessages, vm.ConversationList.EmptyState);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task EmptyList_AForbiddenConversationList_IsAnAnswer()
    {
        ISocketSession socket = CreateSocket(out _, out _);
        ArrangeNoRooms(socket);
        _ = socket.Conversations.SyncConversationsAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new SyncConversationsOutcome(OpStatus.Forbidden, []));

        await InWorkspaceAsync(socket, async vm =>
        {
            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);

            Assert.Equal(State.NoCustomerMessages, vm.ConversationList.EmptyState);
        }).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(ChannelAccountState.Disabled, true)]
    [InlineData(ChannelAccountState.Active, false)]
    [InlineData(ChannelAccountState.Connecting, false)]
    [InlineData(ChannelAccountState.NeedsRelogin, false)]
    public async Task EmptyList_SaysNoAccountIsConnected_OnlyWhenTheServerListsNone(ChannelAccountState? account, bool missing)
    {
        ISocketSession socket = CreateSocket(out _, out _);
        ArrangeNoRooms(socket);
        ArrangeAccounts(socket, false, account is { } state ? [Account(s_accountA, "Alpha", state)] : []);

        await InWorkspaceAsync(socket, async vm =>
        {
            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);

            Assert.Equal(State.NoCustomerMessages, vm.ConversationList.EmptyState);
            Assert.Equal(missing, vm.ConversationList.IsChannelAccountMissing);
        }).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(OpStatus.Unavailable)]
    [InlineData(OpStatus.Forbidden)]
    public async Task EmptyList_AnAccountListNotGiven_ClaimsNothing_AlsoAfterAPush(OpStatus status)
    {
        ISocketSession socket = CreateSocket(out _, out _);
        Action<ChannelAccountSnapshot> push = CaptureAccountPush(socket);
        ArrangeNoRooms(socket);
        _ = socket.ChannelAccounts.ListChannelAccountsAsync(Arg.Any<CancellationToken>())
            .Returns(new ListChannelAccountsOutcome(status, [], false));

        await InWorkspaceAsync(socket, async vm =>
        {
            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
            Assert.False(vm.ConversationList.IsChannelAccountMissing);

            // One account is known to be disabled; there may be others.
            push(Account(s_accountA, "Alpha", ChannelAccountState.Disabled));
            Assert.False(vm.ConversationList.IsChannelAccountMissing);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task EmptyList_AnAccountConnectedOrRemoved_ChangesTheSentenceLive()
    {
        ISocketSession socket = CreateSocket(out _, out _);
        Action<ChannelAccountSnapshot> push = CaptureAccountPush(socket);
        ArrangeNoRooms(socket);
        ArrangeAccounts(socket, false);

        await InWorkspaceAsync(socket, async vm =>
        {
            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
            Assert.True(vm.ConversationList.IsChannelAccountMissing);

            push(Account(s_accountA, "Alpha", ChannelAccountState.Active));
            Assert.False(vm.ConversationList.IsChannelAccountMissing);

            push(Account(s_accountA, "Alpha", ChannelAccountState.Disabled));
            Assert.True(vm.ConversationList.IsChannelAccountMissing);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task EmptyList_TheRightTakenAndGivenBack_TheInboxSaysOnlyWhatItAskedSince()
    {
        ISocketSession socket = CreateSocket(out _, out _);
        Action<string[]> rights = CaptureMemberPermissionsPush(socket);
        ArrangeNoRooms(socket);
        ArrangeAccounts(socket, false);

        await InWorkspaceAsync(socket, async vm =>
        {
            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
            Assert.True(vm.ConversationList.IsChannelAccountMissing);

            rights([]);
            Assert.Equal(State.None, vm.ConversationList.EmptyState);

            // Given back, and the server has not answered yet.
            TaskCompletionSource<SyncConversationsOutcome> held = new();
            _ = socket.Conversations.SyncConversationsAsync(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(held.Task);
            rights([OmnichannelPermissions.Read]);
            Assert.Equal(State.Loading, vm.ConversationList.EmptyState);
            Assert.False(vm.ConversationList.IsChannelAccountMissing);

            held.SetResult(new SyncConversationsOutcome(OpStatus.Unavailable, []));
            await WaitUntilAsync(() => vm.ConversationList.EmptyState == State.LoadFailed).ConfigureAwait(true);
            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.InternalChat).ConfigureAwait(true);
            Assert.Equal(State.NoChats, vm.ConversationList.EmptyState);
            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);

            // Taken and given back again: answered, and this time without a list of accounts.
            _ = socket.ChannelAccounts.ListChannelAccountsAsync(Arg.Any<CancellationToken>())
                .Returns(new ListChannelAccountsOutcome(OpStatus.Unavailable, [], false));
            ArrangeChannelRooms(socket);
            rights([]);
            rights([OmnichannelPermissions.Read]);

            await WaitUntilAsync(() => vm.ConversationList.EmptyState == State.NoCustomerMessages).ConfigureAwait(true);
            Assert.False(vm.ConversationList.IsChannelAccountMissing);
        }).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EmptyList_FailedAtStartThenTakenAndGivenBack_SaysWhatTheNewLoadGot(bool throws)
    {
        ISocketSession socket = CreateSocket(out _, out _);
        Action<string[]> rights = CaptureMemberPermissionsPush(socket);
        ArrangeNoRooms(socket);
        _ = socket.Conversations.SyncConversationsAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new SyncConversationsOutcome(OpStatus.Unavailable, []));

        await InWorkspaceAsync(socket, async vm =>
        {
            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
            Assert.Equal(State.LoadFailed, vm.ConversationList.EmptyState);
            rights([]);

            // What may not be read has not failed to load.
            Assert.Equal(State.None, vm.ConversationList.EmptyState);

            ArrangeChannelRooms(socket);
            if (throws)
            {
                // The list answered; what was asked for after it did not.
                _ = socket.QuickReplies.ListQuickRepliesAsync(Arg.Any<CancellationToken>())
                    .Returns(_ => Task.FromException<ListQuickRepliesOutcome>(new TimeoutException()));
            }

            rights([OmnichannelPermissions.Read]);

            await WaitUntilAsync(() => vm.ConversationList.EmptyState == State.NoCustomerMessages).ConfigureAwait(true);
        }).ConfigureAwait(true);
    }

    private static Action<string[]> CaptureMemberPermissionsPush(ISocketSession socket)
    {
        Action<string[]>? push = null;
        _ = socket.Roles.SubscribeMemberPermissionsChanged(Arg.Do<Action<string[]>>(handler => push = handler));
        return nodes => push!(nodes);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using CancellationTokenSource limit = new(TimeSpan.FromSeconds(30));
        while (!condition())
        {
            await Task.Delay(10, limit.Token).ConfigureAwait(true);
        }
    }

    private static void ArrangeNoRooms(ISocketSession socket)
    {
        _ = socket.Rooms.SyncRoomsAsync(Arg.Any<CancellationToken>()).Returns(new SyncRoomsOutcome(OpStatus.Ok, []));
        ArrangeChannelRooms(socket);
    }

    private static async Task InWorkspaceAsync(ISocketSession socket, Func<WorkspaceViewModel, Task> test)
    {
        SocketWorkspaceSession session = CreateSession(socket, new InMemoryLocalWorkspaceStore(ScopeKey), OmnichannelPermissions.Read);

        _ = socket.QuickReplies.ListQuickRepliesAsync(Arg.Any<CancellationToken>()).Returns(new ListQuickRepliesOutcome(OpStatus.Ok, []));

        _ = socket.Tags.ListTagsAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(new ListTagsOutcome(OpStatus.Ok, []));

        _ = socket.Contacts.SyncContactsAsync(Arg.Any<CancellationToken>()).Returns(new SyncContactsOutcome(OpStatus.Ok, true, [], [], [], []));

        // The workspace owns the session and disposes it.
        // A clock that stands still: a slow runner must not bring up the loading blocks in front of the texts asked for.
        WorkspaceViewModel vm = new(session, new FakeSynchronousUIDispatcher(), new(), new FakeFilePickerService(), new FakeTimeProvider(DateTimeOffset.UtcNow));
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);
            await test(vm).ConfigureAwait(true);
        }
    }
}

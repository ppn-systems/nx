// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.Tests.Omnichannel;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Workspace.Loading;

/// <summary>After a start the open room is refreshed first, and the lists are read together.</summary>
public sealed class WorkspaceRefreshOrderTests
{
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000f001");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheOpenRoom_IsNotHeldUp_ByLabelsThatAreSlowOrFail(bool fails)
    {
        IWorkspaceSession session = Session(cached: true);
        TaskCompletionSource<IReadOnlyList<ConversationLabelItem>> labels = new();
        _ = session.Labels.LoadLabelsAsync(Arg.Any<CancellationToken>())
            .Returns(fails ? Task.FromException<IReadOnlyList<ConversationLabelItem>>(new TimeoutException()) : labels.Task);
        WorkspaceViewModel vm = New(session);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);

        Task load = vm.InitializeAsync();

        _ = await session.Received(1).LoadMessagesAsync(s_room, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await session.Received(1).LoadMembersAsync(s_room, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.NotEmpty(vm.MessageTimeline.TimelineEntries);
        labels.SetResult([]);
        await load.ConfigureAwait(true);
    }

    [Fact]
    public async Task TheLists_AreReadTogether()
    {
        IWorkspaceSession session = Session(cached: true);
        TaskCompletionSource<LoadQuickRepliesResult> replies = new();
        _ = session.QuickReplies.LoadQuickRepliesAsync(Arg.Any<CancellationToken>()).Returns(replies.Task);
        WorkspaceViewModel vm = New(session);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);

        Task load = vm.InitializeAsync();

        _ = await session.Labels.Received(1).LoadLabelsAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await session.Tags.Received(1).LoadLabelsAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await session.ChannelAccounts.Received(1).LoadChannelAccountNoticesAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await session.Contacts.Received(1).LoadContactsAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
        replies.SetResult(new LoadQuickRepliesResult(Nx.Contracts.Common.OpStatus.Ok, []));
        await load.ConfigureAwait(true);
    }

    // The room was refreshed before the labels came, and the contacts applied before them.
    [Fact]
    public async Task LabelsThatComeLate_ReachTheOpenRoom_AndTheContacts()
    {
        IWorkspaceSession session = Session(cached: true);
        TaskCompletionSource<IReadOnlyList<ConversationLabelItem>> labels = new();
        _ = session.Labels.LoadLabelsAsync(Arg.Any<CancellationToken>()).Returns(labels.Task);
        WorkspaceViewModel vm = New(session);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        Task load = vm.InitializeAsync();
        Assert.Empty(vm.Room.QuickLabels.Items);

        labels.SetResult([new ConversationLabelItem { LabelId = Guid.CreateVersion7(), Name = "VIP", ColorIndex = 1, RoomIds = [] }]);
        await load.ConfigureAwait(true);

        Assert.Equal("VIP", Assert.Single(vm.Room.QuickLabels.Items).Name);
        Assert.Equal("VIP", Assert.Single(vm.Contacts.AvailableLabels).Name);
    }

    [Fact]
    public async Task AFailedContactsRead_LeavesTheOtherListsApplied()
    {
        IWorkspaceSession session = Session(cached: true);
        _ = session.Contacts.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromException<ContactsSnapshot>(new TimeoutException()));
        _ = session.Labels.LoadLabelsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>(
            [new ConversationLabelItem { LabelId = Guid.CreateVersion7(), Name = "VIP", ColorIndex = 1, RoomIds = [] }]));
        WorkspaceViewModel vm = New(session);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);

        await vm.InitializeAsync().ConfigureAwait(true);

        Assert.Equal("VIP", Assert.Single(vm.ConversationList.Labels.Items).Name);
        Assert.NotEmpty(vm.MessageTimeline.TimelineEntries);
    }

    // Which conversation is a stranger's is known from the contacts: none is opened by itself before they are in.
    [Fact]
    public async Task WithNothingStored_NoRoomIsOpened_BeforeTheContactsAreIn()
    {
        IWorkspaceSession session = Session(cached: false);
        TaskCompletionSource<ContactsSnapshot> contacts = new();
        _ = session.Contacts.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(contacts.Task);
        WorkspaceViewModel vm = New(session);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);

        Task load = vm.InitializeAsync();
        Assert.Equal(Guid.Empty, vm.Room.ActiveRoomId);

        contacts.SetResult(new ContactsSnapshot());
        await load.ConfigureAwait(true);
        Assert.Equal(s_room, vm.Room.ActiveRoomId);
    }

    // With nothing stored, only the contacts say which conversation is a stranger's.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WithNothingStored_TheListIsFirstDrawn_WhenTheContactsReadEnded(bool fails)
    {
        IWorkspaceSession session = Session(cached: false, stranger: true);
        TaskCompletionSource<ContactsSnapshot> contacts = new();
        TaskCompletionSource<IReadOnlyList<ConversationLabelItem>> labels = new();
        _ = session.Contacts.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(contacts.Task);
        _ = session.Labels.LoadLabelsAsync(Arg.Any<CancellationToken>()).Returns(labels.Task);
        WorkspaceViewModel vm = New(session);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);

        Task load = vm.InitializeAsync();
        Assert.Empty(vm.ConversationList.Conversations);
        Assert.Equal(0, vm.ConversationList.StrangersSummaryUnreadCount);

        if (fails)
        {
            contacts.SetException(new TimeoutException());
        }
        else
        {
            contacts.SetResult(new ContactsSnapshot());
        }

        // Slow labels do not hold the list once the contacts have ended.
        if (fails)
        {
            Assert.Equal(2, vm.ConversationList.Conversations.Count + (vm.ConversationList.ShowStrangersSummaryRow ? 1 : 0));
        }
        else
        {
            Assert.Equal(s_room, Assert.Single(vm.ConversationList.Conversations).RoomId);
            Assert.Equal(3, vm.ConversationList.StrangersSummaryUnreadCount);
        }

        labels.SetResult([]);
        if (fails)
        {
            _ = await Assert.ThrowsAsync<TimeoutException>(() => load).ConfigureAwait(true);
        }
        else
        {
            await load.ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task WithStoredRooms_TheListIsDrawn_WithoutWaitingForTheContacts()
    {
        IWorkspaceSession session = Session(cached: true);
        TaskCompletionSource<ContactsSnapshot> contacts = new();
        _ = session.Contacts.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(contacts.Task);
        WorkspaceViewModel vm = New(session);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);

        Task load = vm.InitializeAsync();

        Assert.Equal(s_room, Assert.Single(vm.ConversationList.Conversations).RoomId);
        contacts.SetResult(new ContactsSnapshot());
        await load.ConfigureAwait(true);
    }

    private static WorkspaceViewModel New(IWorkspaceSession session)
        => new(session, new FakeSynchronousUIDispatcher(), new LocalizationService(), new FakeFilePickerService(), new FakeTimeProvider(), static () => { });

    private static IWorkspaceSession Session(bool cached, bool stranger = false)
    {
        ConversationRoomItem room = new()
        {
            RoomId = s_room,
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.PrivateChannel,
            Title = "Team",
            LastSeq = 1,
        };
        ChatMessageItem message = new()
        {
            MessageId = Guid.CreateVersion7(),
            RoomId = s_room,
            RoomSeq = 1,
            SenderId = Guid.CreateVersion7(),
            SenderName = "Lan",
            Body = "fresh",
            CreatedAtUtc = new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero),
        };
        IWorkspaceSession session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>(cached ? [room] : []));
        ConversationRoomItem direct = room with
        {
            RoomId = Guid.CreateVersion7(),
            Kind = ConversationKind.Direct,
            PeerMemberId = Guid.CreateVersion7(),
            UnreadCount = 3,
            Title = "Unknown",
        };
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>(stranger ? [room, direct] : [room]));
        _ = session.LoadMessagesAsync(s_room, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([message]));
        _ = session.Contacts.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new ContactsSnapshot()));
        return session;
    }
}

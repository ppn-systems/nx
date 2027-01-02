// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.Tests.Omnichannel;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Timeline.MessageActions;

/// <summary>What an answer about one room may change when the room, or the member, moved on while it was awaited.</summary>
public sealed class MessageAnswerRoomChangeTests
{
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000c751");
    private static readonly Guid s_otherRoom = Guid.Parse("01930000-0000-7000-8000-00000000c752");
    private static readonly Guid s_message = Guid.Parse("01930000-0000-7000-8000-00000000c753");
    private static readonly Guid s_older = Guid.Parse("01930000-0000-7000-8000-00000000c754");
    private static readonly Guid s_peer = Guid.Parse("01930000-0000-7000-8000-00000000c755");

    [Fact]
    public async Task Pin_AnsweredAfterAMessageArrived_KeepsWhatTheRoomLearned()
    {
        IWorkspaceSession session = Session(Room(s_room), Room(s_otherRoom));
        TaskCompletionSource<OpStatus> answer = new();
        _ = session.MessageActions.SetMessagePinnedAsync(default, default, default).ReturnsForAnyArgs(answer.Task);
        WorkspaceViewModel vm = await OpenAsync(session).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        vm.MessageTimeline.UpdateScrollAtBottom(false);
        Task pin = ((IAsyncRelayCommand)Row(vm, s_message).TogglePinCommand).ExecuteAsync(null);

        session.MessageReceived += NSubstitute.Raise.Event<Action<ChatMessageItem>>(Message(s_room, Guid.CreateVersion7(), 6));
        answer.SetResult(OpStatus.Ok);
        await pin.ConfigureAwait(true);

        _ = Assert.Single(vm.MessageTimeline.TimelineEntries.OfType<UnreadDividerEntryViewModel>());
    }

    [Fact]
    public async Task Unpin_AnsweredAfterAnotherRoomWasOpened_LeavesThatHeaderAlone()
    {
        Guid otherPinned = Guid.CreateVersion7();
        IWorkspaceSession session = Session(
            Room(s_room) with { PinnedMessageId = s_message, PinnedMessagePreview = "first" },
            Room(s_otherRoom) with { PinnedMessageId = otherPinned, PinnedMessagePreview = "second" });
        _ = session.LoadMessagesAsync(s_room, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([Message(s_room, s_message, 5) with { IsPinned = true }]));
        TaskCompletionSource<OpStatus> answer = new();
        _ = session.MessageActions.SetMessagePinnedAsync(default, default, default).ReturnsForAnyArgs(answer.Task);
        WorkspaceViewModel vm = await OpenAsync(session).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        Task unpin = ((IAsyncRelayCommand)Row(vm, s_message).TogglePinCommand).ExecuteAsync(null);

        await vm.SelectRoomAsync(s_otherRoom).ConfigureAwait(true);
        answer.SetResult(OpStatus.Ok);
        await unpin.ConfigureAwait(true);

        _ = await session.MessageActions.Received(1).SetMessagePinnedAsync(s_room, s_message, false, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.True(vm.Room.HasPinnedBanner);
        Assert.Equal(otherPinned, vm.Room.PinnedBannerMessageId);
    }

    [Fact]
    public async Task MessageWindow_AnsweredAfterAMessageArrived_KeepsWhatTheRoomLearned()
    {
        IWorkspaceSession session = Session(Room(s_room), Room(s_otherRoom));
        ChatMessageItem older = Message(s_room, s_older, 2);
        TaskCompletionSource<RoomHistoryPage> window = new();
        _ = session.Search.SearchRoomMessagesAsync(default, default!, default, default, default, default, default, default)
            .ReturnsForAnyArgs(Task.FromResult(new MessageSearchPage(OpStatus.Ok, [older])));
        _ = session.Search.LoadRoomHistoryAsync(s_room, 22, 40, Arg.Any<CancellationToken>()).Returns(window.Task);
        WorkspaceViewModel vm = await OpenAsync(session).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        vm.MessageTimeline.UpdateScrollAtBottom(false);
        vm.MessageTimeline.InChatSearch.Query = "older";
        await vm.MessageTimeline.InChatSearch.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);
        TaskCompletionSource shown = new();
        vm.MessageTimeline.ScrollToEntryRequested += _ => shown.TrySetResult();
        Assert.Single(vm.MessageTimeline.InChatSearch.Results).JumpCommand.Execute(null);

        session.MessageReceived += NSubstitute.Raise.Event<Action<ChatMessageItem>>(Message(s_room, Guid.CreateVersion7(), 6));
        window.SetResult(new RoomHistoryPage(OpStatus.Ok, false, [older]));
        await shown.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        _ = Assert.Single(vm.MessageTimeline.TimelineEntries.OfType<UnreadDividerEntryViewModel>());
    }

    [Fact]
    public async Task DeleteForMe_AnsweredAfterAnotherRoomWasOpened_LeavesItsRowsAlone()
    {
        IWorkspaceSession session = Session(Room(s_room), Room(s_otherRoom));
        TaskCompletionSource<OpStatus> answer = new();
        _ = session.MessageActions.HideMessageForMeAsync(default, default).ReturnsForAnyArgs(answer.Task);
        WorkspaceViewModel vm = await OpenAsync(session).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        Row(vm, s_message).DeleteForMeCommand.Execute(null);

        await vm.SelectRoomAsync(s_otherRoom).ConfigureAwait(true);
        Guid[] otherRows = Rows(vm);
        TaskCompletionSource removed = new();
        vm.MessageTimeline.ListInvalidated += () => removed.TrySetResult();
        answer.SetResult(OpStatus.Ok);
        await removed.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        Assert.Equal(otherRows, Rows(vm));
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public async Task SendAgain_Refused_MarksOnlyTheOpenStrangerRoomBlocked(bool stranger, bool stays, bool blocked)
    {
        Guid clientId = Guid.CreateVersion7();
        ConversationRoomItem first = stranger ? Stranger(s_room) : Room(s_room);
        IWorkspaceSession session = Session(first, Stranger(s_otherRoom));
        ChatMessageItem unsent = Message(s_room, clientId, 0) with { ClientMessageId = clientId, IsMine = true, IsKept = true, DeliveryState = MessageDeliveryState.NotConfirmed };
        _ = session.LoadKeptMessagesAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<KeptMessage>>([new KeptMessage(new OutgoingMessage(s_room, clientId, "hello"), unsent, 1)]));
        _ = session.IsRoomKindKnown(Arg.Any<Guid>()).Returns(true);
        TaskCompletionSource<ChatMessageItem> answer = new();
        _ = session.SendMessageAsync(default, default, default!, default, default, default!, default, default!, default).ReturnsForAnyArgs(answer.Task);
        WorkspaceViewModel vm = await OpenAsync(session).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        Task again = ((IAsyncRelayCommand)Row(vm, clientId).SendAgainCommand!).ExecuteAsync(null);

        if (!stays)
        {
            await vm.SelectRoomAsync(s_otherRoom).ConfigureAwait(true);
        }

        answer.SetResult(unsent with { DeliveryState = MessageDeliveryState.Failed, IsRefusalTransient = false });
        await again.ConfigureAwait(true);

        Assert.Equal(blocked, vm.Room.Relationship.StrangerBannerText == new LocalizationService().StrangerMessageBlockedNotice);
    }

    private static ConversationRoomItem Room(Guid roomId) => new()
    {
        RoomId = roomId,
        Section = WorkspaceSection.InternalChat,
        Kind = ConversationKind.PrivateChannel,
        Title = "Team",
        LastSeq = 5,
        LastReadSeq = 5,
    };

    private static ConversationRoomItem Stranger(Guid roomId) => Room(roomId) with { Kind = ConversationKind.Direct, IsStranger = true };

    private static ChatMessageItem Message(Guid roomId, Guid messageId, long roomSeq) => new()
    {
        MessageId = messageId,
        RoomId = roomId,
        RoomSeq = roomSeq,
        SenderId = s_peer,
        SenderName = "Anna",
        Body = "Hello",
        CreatedAtUtc = DateTimeOffset.UnixEpoch,
    };

    private static IWorkspaceSession Session(ConversationRoomItem open, ConversationRoomItem other)
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);
        IReadOnlyList<ConversationRoomItem> rooms = [open, other];
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
        _ = session.LoadMessagesAsync(open.RoomId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([Message(open.RoomId, s_message, 5)]));
        _ = session.LoadMessagesAsync(other.RoomId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([Message(other.RoomId, Guid.CreateVersion7(), 5)]));
        return session;
    }

    private static async Task<WorkspaceViewModel> OpenAsync(IWorkspaceSession session)
    {
        WorkspaceViewModel vm = new(session, new FakeSynchronousUIDispatcher(), new LocalizationService(), new FakeFilePickerService(), new FakeTimeProvider(), static () => { });
        await vm.InitializeAsync().ConfigureAwait(true);
        await vm.SelectRoomAsync(s_room).ConfigureAwait(true);
        return vm;
    }

    private static Guid[] Rows(WorkspaceViewModel vm)
        => [.. vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Select(static m => m.MessageId)];

    private static MessageEntryViewModel Row(WorkspaceViewModel vm, Guid messageId)
        => vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single(m => m.MessageId == messageId);
}

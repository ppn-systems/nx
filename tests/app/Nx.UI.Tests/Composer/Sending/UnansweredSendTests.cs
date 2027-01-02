// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Exceptions;
using NSubstitute;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Messages;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Rooms.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.Tests.Omnichannel;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline.MessageActions;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Composer.Sending;

/// <summary>A send that ends without an answer keeps the message, which can be sent again or removed.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed partial class UnansweredSendTests
{
    private static readonly Guid s_internal = Guid.Parse("01930000-0000-7000-8000-00000000b001");
    private static readonly Guid s_customer = Guid.Parse("01930000-0000-7000-8000-00000000b002");
    private static readonly DateTimeOffset s_now = new(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);
    private static readonly LocalizationService s_loc = new();

    /// <summary>How the send ends without an answer.</summary>
    public enum Loss
    {
        Timeout,
        Connection,
    }

    /// <summary>What is being written.</summary>
    public enum Kind
    {
        Text,
        InternalNote,
        CustomerMessage,
    }

    [Theory]
    [InlineData(Loss.Timeout, Kind.Text)]
    [InlineData(Loss.Connection, Kind.Text)]
    [InlineData(Loss.Timeout, Kind.InternalNote)]
    [InlineData(Loss.Connection, Kind.InternalNote)]
    [InlineData(Loss.Timeout, Kind.CustomerMessage)]
    [InlineData(Loss.Connection, Kind.CustomerMessage)]
    public Task AnUnansweredSend_StaysInTheTimelineAsNotConfirmed(Loss loss, Kind kind) => RunAsync(async h =>
    {
        if (kind != Kind.Text)
        {
            await h.OpenAsync(s_customer).ConfigureAwait(true);
        }

        if (kind == Kind.InternalNote)
        {
            h.Vm.MessageComposer.SetInternalNoteModeCommand.Execute(null);
        }

        h.Lose(loss);
        await h.TypeAndSendAsync("Xin chào").ConfigureAwait(true);

        MessageEntryViewModel row = Assert.Single(h.Rows);
        Assert.Equal("Xin chào", row.Message.Body);
        Assert.Equal(MessageDeliveryState.NotConfirmed, row.Message.DeliveryState);
        Assert.Equal(kind == Kind.InternalNote, row.IsInternalNote);
        Assert.Equal(s_loc.Get("DeliveryPillNotConfirmedLabel"), row.SendStatusText);
        Assert.NotNull(row.SendAgainCommand);
        Assert.NotNull(row.RemoveUnsentCommand);
        Assert.False(row.HasMessageActions);
        Assert.False(row.CanEditMessage);
        Assert.False(row.CanRecallMessage);
        Assert.Equal(string.Empty, h.Vm.MessageComposer.ComposerText);
    });

    [Fact]
    public Task AnUnansweredReply_KeepsItsQuote() => RunAsync(async h =>
    {
        Guid quoted = Guid.CreateVersion7();
        h.Push(h.Stored(Guid.CreateVersion7(), quoted, seq: 2) with { IsMine = false, Body = "câu hỏi" });
        h.Rows.Single().ReplyCommand.Execute(null);
        h.Lose(Loss.Timeout);

        await h.TypeAndSendAsync("trả lời").ConfigureAwait(true);
        await h.Rows.Last().SendAgainCommand!.PressAsync().ConfigureAwait(true);

        Assert.Equal(quoted, h.Rows.Last().Message.QuoteReply?.TargetMessageId);
        Assert.All(h.TextSends, send => Assert.Equal(quoted, send.Quote?.TargetMessageId));
    });

    [Theory]
    [InlineData(Loss.Timeout, 0)]
    [InlineData(Loss.Connection, 0)]
    [InlineData(Loss.Timeout, 1)]
    [InlineData(Loss.Connection, 1)]
    public Task AnUnansweredAttachment_KeepsItAndTheFollowingOnesInOrder(Loss loss, int failing) => RunAsync(async h =>
    {
        await h.PickAsync("a.pdf", "b.pdf", "c.pdf").ConfigureAwait(true);
        h.Lose(loss, after: failing);

        await h.TypeAndSendAsync("ba tệp").ConfigureAwait(true);

        // The ones after the unanswered one are not sent, so that they cannot overtake it.
        Assert.Equal(failing + 1, h.FileSends.Count);
        MessageEntryViewModel[] rows = [.. h.Rows];
        Assert.Equal(["a.pdf", "b.pdf", "c.pdf"], rows.Select(r => r.AttachmentFileName));
        Assert.Equal(
            Enumerable.Range(0, 3).Select(i => i < failing ? MessageDeliveryState.Sent : i == failing ? MessageDeliveryState.NotConfirmed : MessageDeliveryState.Failed),
            rows.Select(r => r.Message.DeliveryState));
        Assert.Equal("ba tệp", rows[0].Message.Body);
        Assert.All(rows.Skip(failing), r => Assert.NotNull(r.SendAgainCommand));

        h.Answer();
        foreach (Guid clientId in rows.Skip(failing).Select(r => r.Message.ClientMessageId))
        {
            await h.Rows.Single(r => r.Message.ClientMessageId == clientId).SendAgainCommand!.PressAsync().ConfigureAwait(true);
        }

        Assert.Equal(["a.pdf", "b.pdf", "c.pdf"], h.Rows.Select(r => r.AttachmentFileName));
        Assert.All(h.Rows, r => Assert.Equal(MessageDeliveryState.Sent, r.Message.DeliveryState));
        Assert.Equal(rows.Select(r => r.Message.ClientMessageId), h.Rows.Select(r => r.Message.ClientMessageId));
    });

    [Fact]
    public Task SendAgain_UsesTheSameClientMessageIdAndEndsSentOnce() => RunAsync(async h =>
    {
        h.Lose(Loss.Timeout);
        await h.TypeAndSendAsync("Xin chào").ConfigureAwait(true);
        h.Answer();

        await h.Rows.Single().SendAgainCommand!.PressAsync().ConfigureAwait(true);

        Assert.Equal(2, h.TextSends.Count);
        Assert.Equal(h.TextSends[0].ClientMessageId, h.TextSends[1].ClientMessageId);
        MessageEntryViewModel row = Assert.Single(h.Rows);
        Assert.Equal(MessageDeliveryState.Sent, row.Message.DeliveryState);
        Assert.False(row.IsKept);
        Assert.Null(row.SendAgainCommand);

        // The push of the original arrives after the answer to the repeat.
        h.Push(row.Message);
        _ = Assert.Single(h.Rows);
    });

    [Fact]
    public Task TheOriginalArrivingFirst_TakesTheRowsPlaceAndLeavesNothingToRepeat() => RunAsync(async h =>
    {
        h.Lose(Loss.Timeout);
        await h.TypeAndSendAsync("Xin chào").ConfigureAwait(true);
        MessageEntryViewModel kept = h.Rows.Single();
        Guid stored = Guid.CreateVersion7();

        h.Push(h.Stored(kept.Message.ClientMessageId, stored, seq: 2));
        await kept.SendAgainCommand!.PressAsync().ConfigureAwait(true);

        _ = Assert.Single(h.TextSends);
        MessageEntryViewModel row = Assert.Single(h.Rows);
        Assert.Equal(stored, row.MessageId);
        Assert.False(row.IsKept);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task TheOriginalArrivingWhileItIsRepeated_StaysAsTheOnlyRow(bool repeatAnswered) => RunAsync(async h =>
    {
        h.Lose(Loss.Timeout);
        await h.TypeAndSendAsync("Xin chào").ConfigureAwait(true);
        TaskCompletionSource<ChatMessageItem> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Reply = _ => answer.Task;
        Task repeating = h.Rows.Single().SendAgainCommand!.PressAsync();

        Assert.Equal(MessageDeliveryState.Sending, h.Rows.Single().Message.DeliveryState);
        Assert.Null(h.Rows.Single().SendAgainCommand);

        Guid clientId = h.TextSends[0].ClientMessageId;
        Guid stored = Guid.CreateVersion7();
        h.Push(h.Stored(clientId, stored, seq: 2) with { Body = "bản trên máy chủ" });
        if (repeatAnswered)
        {
            answer.SetResult(h.Stored(clientId, stored, seq: 2));
        }
        else
        {
            answer.SetException(new TimeoutException());
        }

        await repeating.ConfigureAwait(true);

        MessageEntryViewModel row = Assert.Single(h.Rows);
        Assert.Equal("bản trên máy chủ", row.Message.Body);
        Assert.False(row.IsKept);
    });

    [Theory]
    [InlineData(Kind.Text)]
    [InlineData(Kind.CustomerMessage)]
    public Task OpenDetails_FollowTheMessageThroughItsSend(Kind kind) => RunAsync(async h =>
    {
        Guid room = kind == Kind.Text ? s_internal : s_customer;
        await h.OpenAsync(room).ConfigureAwait(true);
        h.Lose(Loss.Timeout);
        await h.TypeAndSendAsync("Xin chào").ConfigureAwait(true);
        MessageDetailsDialogViewModel details = h.Vm.MessageTimeline.MessageDetails;
        h.Rows.Single().ViewDetailsCommand.Execute(null);
        Assert.Equal(s_loc.Get("DeliveryPillNotConfirmedLabel"), details.Status);

        TaskCompletionSource<ChatMessageItem> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Reply = _ => answer.Task;
        Task repeating = h.Rows.Single().SendAgainCommand!.PressAsync();
        Assert.Equal(s_loc.DeliveryPillSendingLabel, details.Status);

        // The stored message has another id than the row the details were opened on.
        ChatMessageItem stored = h.Stored(h.TextSends[0].ClientMessageId, Guid.CreateVersion7(), seq: 2) with { RoomId = room };
        answer.SetResult(stored);
        await repeating.ConfigureAwait(true);
        Assert.Equal(s_loc.DeliveryPillSentLabel, details.Status);
        Assert.False(details.HasFailureReason);

        if (kind == Kind.CustomerMessage)
        {
            h.Push(stored with { DeliveryState = MessageDeliveryState.Failed, FailureReason = MessageFailureReason.ReplyWindowClosed, ChangeSeq = 2 });

            Assert.Equal(s_loc.Get("DeliveryPillFailedLabel"), details.Status);
            Assert.Equal(s_loc.Get("DeliveryFailureReplyWindowClosed"), details.FailureReason);
        }

        Assert.True(details.IsOpen);
    });

    /// <summary>How the shown message leaves the member's view, or does not.</summary>
    public enum Removal
    {
        HiddenById,
        ClearedHistory,
        ClearedAndNotHeld,
        OtherRoom,
        LaterThanTheClearing,
    }

    [Theory]
    [InlineData(Removal.HiddenById, true)]
    [InlineData(Removal.ClearedHistory, true)]
    [InlineData(Removal.ClearedAndNotHeld, true)]
    [InlineData(Removal.OtherRoom, false)]
    [InlineData(Removal.LaterThanTheClearing, false)]
    public Task OpenDetails_CloseAndEmptyWhenTheMessageLeavesTheView(Removal removal, bool closes) => RunAsync(async h =>
    {
        ChatMessageItem shown = h.Stored(Guid.CreateVersion7(), Guid.CreateVersion7(), seq: 5) with { Body = "nội dung riêng" };
        MessageDetailsDialogViewModel details = h.Vm.MessageTimeline.MessageDetails;
        if (removal == Removal.ClearedAndNotHeld)
        {
            details.Show(shown);
            Assert.Empty(h.Rows);
        }
        else
        {
            h.Push(shown);
            h.Rows.Single().ViewDetailsCommand.Execute(null);
        }

        Assert.Equal("nội dung riêng", details.Body);
        h.Hide(removal switch
        {
            Removal.HiddenById => new RoomHistoryRemoval(s_internal, 0, [shown.MessageId], null),
            Removal.OtherRoom => new RoomHistoryRemoval(s_customer, 9, [], null),
            Removal.LaterThanTheClearing => new RoomHistoryRemoval(s_internal, 4, [], null),
            Removal.ClearedHistory or Removal.ClearedAndNotHeld => new RoomHistoryRemoval(s_internal, 5, [], null),
            _ => throw new ArgumentOutOfRangeException(nameof(removal)),
        });

        Assert.Equal(!closes, details.IsOpen);
        Assert.Equal(closes ? string.Empty : "nội dung riêng", details.Body);
        Assert.Equal(closes ? string.Empty : "Tôi", details.SenderName);
        Assert.Equal(closes, !details.HasStatus);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task OpenDetails_OfARecalledMessage_DropItsText() => RunAsync(async h =>
    {
        ChatMessageItem shown = h.Stored(Guid.CreateVersion7(), Guid.CreateVersion7(), seq: 2) with { Body = "nội dung riêng" };
        h.Push(shown);
        h.Rows.Single().ViewDetailsCommand.Execute(null);

        h.Push(shown with { IsRecalled = true, Body = string.Empty, ModSeq = 3 });

        MessageDetailsDialogViewModel details = h.Vm.MessageTimeline.MessageDetails;
        Assert.True(details.IsOpen);
        Assert.Equal(s_loc.Get("MessageRecalledTombstone"), details.Body);
        await Task.CompletedTask.ConfigureAwait(true);
    });

    [Fact]
    public Task Remove_DropsTheRowOnThisDeviceOnly() => RunAsync(async h =>
    {
        h.Lose(Loss.Connection);
        await h.TypeAndSendAsync("Xin chào").ConfigureAwait(true);

        h.Rows.Single().RemoveUnsentCommand!.Execute(null);

        Assert.Empty(h.Rows);
        await h.Vm.SyncWorkspaceAsync().ConfigureAwait(true);
        await h.OpenAsync(s_internal).ConfigureAwait(true);
        Assert.Empty(h.Rows);
        _ = await h.Session.MessageActions.DidNotReceive().HideMessageForMeAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    });

    [Fact]
    public Task AKeptMessage_SurvivesARoomChangeAndAReload() => RunAsync(async h =>
    {
        h.Lose(Loss.Timeout);
        await h.TypeAndSendAsync("Xin chào").ConfigureAwait(true);

        await h.OpenAsync(s_customer).ConfigureAwait(true);
        Assert.Empty(h.Rows);
        await h.Vm.SyncWorkspaceAsync().ConfigureAwait(true);

        await h.AssertKeptShowsWhileLoadingAsync(s_internal).ConfigureAwait(true);
        Assert.Equal("Xin chào", Assert.Single(h.Rows).Message.Body);
    });

    [Fact]
    public async Task AReloadThatHoldsTheMessage_ShowsItOnceAndForgetsTheKeptOne()
    {
        LocalWorkspaceStore disk = MemoryStore.Open();
        await RunAsync(async h =>
        {
            h.Lose(Loss.Timeout);
            await h.TypeAndSendAsync("Xin chào").ConfigureAwait(true);
            ChatMessageItem stored = h.Stored(h.TextSends[0].ClientMessageId, Guid.CreateVersion7(), seq: 2);
            h.Loads(s_internal, stored);

            await h.Vm.SyncWorkspaceAsync().ConfigureAwait(true);

            MessageEntryViewModel row = Assert.Single(h.Rows);
            Assert.Equal(stored.MessageId, row.MessageId);
            Assert.False(row.IsKept);
            Assert.Empty(await disk.LoadKeptMessagesAsync().ConfigureAwait(true));
        }, disk).ConfigureAwait(true);
    }

    [Fact]
    public Task AReloadOfTheOpenRoom_KeepsTheKeptMessageOnceAndLast() => RunAsync(async h =>
    {
        h.Lose(Loss.Timeout);
        await h.TypeAndSendAsync("Xin chào").ConfigureAwait(true);
        ChatMessageItem other = h.Stored(Guid.CreateVersion7(), Guid.CreateVersion7(), seq: 2) with { IsMine = false, Body = "trả lời" };
        h.Loads(s_internal, other);

        await h.Vm.SyncWorkspaceAsync().ConfigureAwait(true);
        await h.Vm.SyncWorkspaceAsync().ConfigureAwait(true);

        Assert.Equal(["trả lời", "Xin chào"], h.Rows.Select(r => r.Message.Body));
        Assert.True(h.Rows.Last().IsKept);
    });

    [Fact]
    public Task ACaughtUpRoomThatIsNotOpen_KeepsItsKeptMessage() => RunAsync(async h =>
    {
        await h.OpenAsync(s_customer).ConfigureAwait(true);
        h.Lose(Loss.Connection);
        await h.TypeAndSendAsync("Xin chào").ConfigureAwait(true);
        await h.OpenAsync(s_internal).ConfigureAwait(true);

        h.Session.CustomerConversations.OmnichannelMessagesCaughtUp += Raise.Event<Action<Guid>>(s_customer);

        await h.AssertKeptShowsWhileLoadingAsync(s_customer).ConfigureAwait(true);
    });

    [Fact]
    public async Task AnOfflineRestartWithNothingCached_StillShowsTheKeptMessage()
    {
        LocalWorkspaceStore disk = MemoryStore.Open();
        await RunAsync(async h =>
        {
            h.Lose(Loss.Connection);
            await h.TypeAndSendAsync("Xin chào").ConfigureAwait(true);
        }, disk).ConfigureAwait(true);

        Harness offline = new(disk);
        _ = offline.Session.LoadRoomsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromException<IReadOnlyList<ConversationRoomItem>>(new NetworkException("Offline.")));
        WorkspaceViewModel vm = offline.Vm;
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);

            Assert.True(Assert.Single(offline.Rows).IsKept);
        }
    }

    [Fact]
    public async Task ARemovedRoom_TakesItsKeptMessagesWithIt()
    {
        LocalWorkspaceStore disk = MemoryStore.Open();
        await RunAsync(async h =>
        {
            h.Lose(Loss.Timeout);
            await h.TypeAndSendAsync("Xin chào").ConfigureAwait(true);

            h.Session.RoomPreferences.RoomRemoved += Raise.Event<Action<Guid, bool>>(s_internal, false);

            Assert.Empty(await disk.LoadKeptMessagesAsync().ConfigureAwait(true));
        }, disk).ConfigureAwait(true);
    }

    [Fact]
    public Task AMessageFromSomeoneElse_StaysAboveTheKeptOne() => RunAsync(async h =>
    {
        h.Lose(Loss.Timeout);
        await h.TypeAndSendAsync("của tôi").ConfigureAwait(true);

        h.Push(h.Stored(Guid.CreateVersion7(), Guid.CreateVersion7(), seq: 2) with { IsMine = false, Body = "của An" });

        Assert.Equal(["của An", "của tôi"], h.Rows.Select(r => r.Message.Body));
    });

    [Fact]
    public Task ARefusalThatCanPass_OffersSendAgain() => RunAsync(async h =>
    {
        h.Refuse(transient: true);

        await h.TypeAndSendAsync("Xin chào").ConfigureAwait(true);

        MessageEntryViewModel row = Assert.Single(h.Rows);
        Assert.Equal(s_loc.Get("DeliveryPillFailedLabel"), row.SendStatusText);
        Assert.NotNull(row.SendAgainCommand);
    });

    [Fact]
    public Task AFinalRefusal_SaysItFailedAndOffersNoRepeat() => RunAsync(async h =>
    {
        h.Refuse(transient: false);

        await h.TypeAndSendAsync("Xin chào").ConfigureAwait(true);

        MessageEntryViewModel row = Assert.Single(h.Rows);
        Assert.Equal(s_loc.Get("DeliveryPillFailedLabel"), row.BottomDeliveryPillText);
        Assert.Null(row.SendAgainCommand);
        Assert.False(row.IsKept);
    });

    [Fact]
    public async Task ARefusedRepeat_KeepsTheTextAndOffersOnlyRemoving()
    {
        LocalWorkspaceStore disk = MemoryStore.Open();
        await RunAsync(async h =>
        {
            h.Lose(Loss.Timeout);
            await h.TypeAndSendAsync("Xin chào").ConfigureAwait(true);
            h.Refuse(transient: false);

            await h.Rows.Single().SendAgainCommand!.PressAsync().ConfigureAwait(true);

            MessageEntryViewModel row = Assert.Single(h.Rows);
            Assert.Equal(MessageDeliveryState.Failed, row.Message.DeliveryState);
            Assert.Equal("Xin chào", row.Message.Body);
            Assert.Null(row.SendAgainCommand);
            Assert.NotNull(row.RemoveUnsentCommand);
            _ = Assert.Single(await disk.LoadKeptMessagesAsync().ConfigureAwait(true));
        }, disk).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task ARepeatToACustomerConversation_KeepsItsRoomIdAndNoteFlag(bool note) => RunAsync(async h =>
    {
        await h.OpenAsync(s_customer).ConfigureAwait(true);
        if (note)
        {
            h.Vm.MessageComposer.SetInternalNoteModeCommand.Execute(null);
        }

        h.Lose(Loss.Timeout);
        await h.TypeAndSendAsync("Xin chào").ConfigureAwait(true);
        h.Answer();

        await h.Rows.Single().SendAgainCommand!.PressAsync().ConfigureAwait(true);

        Assert.Equal(2, h.TextSends.Count);
        Assert.Equal(h.TextSends[0], h.TextSends[1]);
        Assert.Equal(s_customer, h.TextSends[1].RoomId);
        Assert.Equal(note, h.TextSends[1].Note);
    });

    [Fact]
    public async Task AKeptNoteThatHasAFile_IsNeverSent()
    {
        LocalWorkspaceStore disk = MemoryStore.Open();
        Guid clientMessageId = Guid.CreateVersion7();
        OutgoingMessage message = new(s_customer, clientMessageId, "ghi chú")
        {
            IsInternalNote = true,
            File = new PickedMediaFile { FileName = "a.pdf", ContentType = "application/pdf", Data = new byte[4] },
        };
        ChatMessageItem row = new Harness(MemoryStore.Open()).Stored(clientMessageId, clientMessageId, seq: 0) with
        {
            RoomId = s_customer,
            IsInternalNote = true,
            IsKept = true,
            DeliveryState = MessageDeliveryState.NotConfirmed,
        };
        await disk.SaveKeptMessageAsync(new KeptMessage(message, row, 1)).ConfigureAwait(true);

        await RunAsync(async h =>
        {
            await h.OpenAsync(s_customer).ConfigureAwait(true);

            await h.Rows.Single().SendAgainCommand!.PressAsync().ConfigureAwait(true);

            Assert.Empty(h.TextSends);
            Assert.Empty(h.FileSends);
            Assert.Empty(h.FileRepeats);
            Assert.Equal(MessageDeliveryState.Failed, Assert.Single(h.Rows).Message.DeliveryState);
        }, disk).ConfigureAwait(true);
    }

    [Fact]
    public Task AStagedFile_CannotBeSentAsAnInternalNote() => RunAsync(async h =>
    {
        await h.OpenAsync(s_customer).ConfigureAwait(true);
        await h.PickAsync("a.pdf").ConfigureAwait(true);
        h.Vm.MessageComposer.SetInternalNoteModeCommand.Execute(null);

        await h.TypeAndSendAsync("ghi chú").ConfigureAwait(true);

        Assert.Empty(h.TextSends);
        Assert.Empty(h.FileSends);
    });

    [Fact]
    public Task AnAttachmentSentAgain_GoesAsARepeat() => RunAsync(async h =>
    {
        h.Lose(Loss.Connection);
        await h.PickAsync("a.pdf").ConfigureAwait(true);
        await h.TypeAndSendAsync(string.Empty).ConfigureAwait(true);
        h.Answer();

        await h.Rows.Single().SendAgainCommand!.PressAsync().ConfigureAwait(true);

        Assert.Equal(Assert.Single(h.FileSends).ClientMessageId, Assert.Single(h.FileRepeats).ClientMessageId);
    });

    [Fact]
    public Task WhileTheRoomsKindIsUnknown_NothingIsSentAgainAndTheRowStays() => RunAsync(async h =>
    {
        h.Lose(Loss.Timeout);
        await h.TypeAndSendAsync("Xin chào").ConfigureAwait(true);
        _ = h.Session.IsRoomKindKnown(s_internal).Returns(false);

        await h.Rows.Single().SendAgainCommand!.PressAsync().ConfigureAwait(true);

        _ = Assert.Single(h.TextSends);
        Assert.Equal(MessageDeliveryState.NotConfirmed, Assert.Single(h.Rows).Message.DeliveryState);
    });

    [Fact]
    public Task ARepeatEndingWhileItsRoomIsMissingFromTheList_CanStillBeRepeated() => RunAsync(async h =>
    {
        h.Lose(Loss.Timeout);
        await h.TypeAndSendAsync("Xin chào").ConfigureAwait(true);
        TaskCompletionSource<ChatMessageItem> answer = new();
        h.Reply = _ => answer.Task;
        Task repeat = h.Rows.Single().SendAgainCommand!.PressAsync();
        IReadOnlyList<ConversationRoomItem> rooms = await h.Session.LoadRoomsAsync().ConfigureAwait(true);
        _ = h.Session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([rooms[1]]));
        await h.Vm.SyncWorkspaceAsync().ConfigureAwait(true);

        answer.SetException(new TimeoutException());
        await repeat.ConfigureAwait(true);
        _ = h.Session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
        await h.Vm.SyncWorkspaceAsync().ConfigureAwait(true);
        await h.OpenAsync(s_internal).ConfigureAwait(true);

        Assert.NotNull(Assert.Single(h.Rows).SendAgainCommand);
    });

    [Fact]
    public async Task FilesBeyondTheLimits_AreNotWrittenToDisk()
    {
        const int Megabyte = 1024 * 1024;
        LocalWorkspaceStore disk = MemoryStore.Open();
        await RunAsync(async h =>
        {
            h.Lose(Loss.Timeout);
            await h.PickSizedAsync((10 * Megabyte) + 1, "lớn.pdf").ConfigureAwait(true);
            await h.PickSizedAsync(9 * Megabyte, "1.pdf", "2.pdf", "3.pdf", "4.pdf", "5.pdf", "6.pdf").ConfigureAwait(true);
            await h.TypeAndSendAsync(string.Empty).ConfigureAwait(true);

            Assert.Equal(7, h.Rows.Count());
            Assert.Equal(
                ["1.pdf", "2.pdf", "3.pdf", "4.pdf", "5.pdf"],
                (await disk.LoadKeptMessagesAsync().ConfigureAwait(true)).Select(k => k.Message.File!.FileName));
        }, disk).ConfigureAwait(true);
    }

    [Fact]
    public async Task APicture_IsWrittenOnceAndShownAgainAfterARestart()
    {
        LocalWorkspaceStore disk = MemoryStore.Open();
        await RunAsync(async h =>
        {
            h.Lose(Loss.Timeout);
            await h.PickSizedAsync(16, "ảnh.png").ConfigureAwait(true);
            await h.TypeAndSendAsync(string.Empty).ConfigureAwait(true);
        }, disk).ConfigureAwait(true);
        KeptMessage written = Assert.Single(await disk.LoadKeptMessagesAsync().ConfigureAwait(true));
        Assert.Null(written.Row.Attachment!.ImageBytes);
        Assert.Null(written.Message.Preview!.ImageBytes);

        await RunAsync(h =>
        {
            Assert.Equal(16, Assert.Single(h.Rows).Message.Attachment!.ImageBytes!.Length);
            return Task.CompletedTask;
        }, disk).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(30, 1)]
    [InlineData(61, 0)]
    public async Task AKeptMessageOfADisappearingRoom_EndsWithTheRoomsLifetime(int secondsLater, int rows)
    {
        LocalWorkspaceStore disk = MemoryStore.Open();
        await RunAsync(
            async h =>
            {
                h.Lose(Loss.Timeout);
                await h.TypeAndSendAsync("Xin chào").ConfigureAwait(true);
            },
            disk,
            disappearingSeconds: 60).ConfigureAwait(true);

        await RunAsync(
            async h =>
            {
                Assert.Equal(rows, h.Rows.Count());
                Assert.Equal(rows, (await disk.LoadKeptMessagesAsync().ConfigureAwait(true)).Count);
            },
            disk,
            disappearingSeconds: 60,
            now: s_now.AddSeconds(secondsLater)).ConfigureAwait(true);
    }

    [Fact]
    public Task AnUnansweredForward_IsKeptAndItsNoteWaitsBehindIt() => RunAsync(async h =>
    {
        h.Push(h.Stored(Guid.CreateVersion7(), Guid.CreateVersion7(), seq: 2) with { IsMine = false, Body = "chuyển đi" });
        h.Rows.Single().ShareCommand.Execute(null);
        h.Vm.MessageTimeline.ShareDialog.FilteredTargets.Single(t => t.RoomId == s_internal).IsSelected = true;
        h.Vm.MessageTimeline.ShareDialog.DescriptionText = "xem nhé";
        h.Lose(Loss.Timeout);

        await h.Vm.MessageTimeline.ShareDialog.ConfirmShareCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = Assert.Single(h.TextSends);
        MessageEntryViewModel[] kept = [.. h.Rows.Where(r => r.IsKept)];
        Assert.Equal(["chuyển đi", "xem nhé"], kept.Select(r => r.Message.Body));
        Assert.Equal([MessageDeliveryState.NotConfirmed, MessageDeliveryState.Failed], kept.Select(r => r.Message.DeliveryState));
    });

    [Fact]
    public Task AnUnansweredSticker_IsKeptToo() => RunAsync(h =>
    {
        h.Lose(Loss.Connection);

        h.Vm.MessageComposer.StickerEmojiPicker.FilteredStickers[0].SelectCommand.Execute(null);

        Assert.Equal(MessageDeliveryState.NotConfirmed, Assert.Single(h.Rows).Message.DeliveryState);
        return Task.CompletedTask;
    });

    [Fact]
    public async Task AKeptMessage_SurvivesARestart()
    {
        LocalWorkspaceStore disk = MemoryStore.Open();
        await RunAsync(async h =>
        {
            h.Lose(Loss.Timeout);
            await h.TypeAndSendAsync("một").ConfigureAwait(true);
            await h.TypeAndSendAsync("hai").ConfigureAwait(true);
        }, disk).ConfigureAwait(true);
        Guid[] ids = [.. (await disk.LoadKeptMessagesAsync().ConfigureAwait(true)).Select(k => k.Message.ClientMessageId)];

        await RunAsync(async h =>
        {
            Assert.Equal(["một", "hai"], h.Rows.Select(r => r.Message.Body));
            Assert.All(h.Rows, r => Assert.Equal(MessageDeliveryState.NotConfirmed, r.Message.DeliveryState));

            await h.Rows.First().SendAgainCommand!.PressAsync().ConfigureAwait(true);

            Assert.Equal(ids[0], Assert.Single(h.TextSends).ClientMessageId);
            Assert.Equal(ids[1], Assert.Single(await disk.LoadKeptMessagesAsync().ConfigureAwait(true)).Message.ClientMessageId);
        }, disk).ConfigureAwait(true);
    }

    [Fact]
    public async Task ARemovedMessage_DoesNotComeBackAfterARestart()
    {
        LocalWorkspaceStore disk = MemoryStore.Open();
        await RunAsync(async h =>
        {
            h.Lose(Loss.Connection);
            await h.TypeAndSendAsync("bỏ đi").ConfigureAwait(true);
            Assert.Single(h.Rows).RemoveUnsentCommand!.Execute(null);
        }, disk).ConfigureAwait(true);

        await RunAsync(h =>
        {
            Assert.Empty(h.Rows);
            return Task.CompletedTask;
        }, disk).ConfigureAwait(true);
    }

    private static async Task RunAsync(
        Func<Harness, Task> body,
        LocalWorkspaceStore? disk = null,
        int disappearingSeconds = 0,
        DateTimeOffset? now = null,
        ChannelKind customer = ChannelKind.FacebookPage)
    {
        Harness harness = new(disk ?? MemoryStore.Open(), disappearingSeconds, now, customer);
        WorkspaceViewModel vm = harness.Vm;
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);
            await harness.OpenAsync(s_internal).ConfigureAwait(true);
            await body(harness).ConfigureAwait(true);
        }
    }

    private sealed record Send(Guid ClientMessageId, string Body, QuoteReplyPreview? Quote, Guid RoomId = default, bool Note = false);

    // One internal channel and one customer conversation (Messenger unless a test says otherwise), over a session whose sends the test answers.
    private sealed class Harness
    {
        private readonly FakeFilePickerService _picker = new();
        private long _seq = 1;

        public Harness(LocalWorkspaceStore disk, int disappearingSeconds = 0, DateTimeOffset? now = null, ChannelKind customer = ChannelKind.FacebookPage)
        {
            ConversationRoomItem internalRoom = new()
            {
                RoomId = s_internal,
                Section = WorkspaceSection.InternalChat,
                Kind = ConversationKind.PublicChannel,
                Title = "Nhóm",
                DisappearingSeconds = disappearingSeconds,
                LastSeq = 1,
                LastActivityAtUtc = s_now,
            };
            ConversationRoomItem customerRoom = new()
            {
                RoomId = s_customer,
                Section = WorkspaceSection.Omnichannel,
                Kind = ConversationKind.ExternalCustomer,
                ExternalChannel = customer,
                Title = "Lan",
                LastSeq = 1,
                LastMessageSeq = 1,
                LastMessagePreview = "câu hỏi của khách",
                LastActivityAtUtc = s_now,
            };

            this.Session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);
            IReadOnlyList<ConversationRoomItem> rooms = [internalRoom, customerRoom];
            _ = this.Session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
            _ = this.Session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
            _ = this.Session.LoadKeptMessagesAsync(Arg.Any<CancellationToken>())
                .Returns(call => disk.LoadKeptMessagesAsync(call.Arg<CancellationToken>()));
            _ = this.Session.SaveKeptMessageAsync(Arg.Any<KeptMessage>(), Arg.Any<CancellationToken>())
                .Returns(call => disk.SaveKeptMessageAsync(call.Arg<KeptMessage>()));
            _ = this.Session.RemoveKeptMessageAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(call => disk.RemoveKeptMessageAsync(call.ArgAt<Guid>(0), call.ArgAt<Guid>(1)));
            _ = this.Session.Contacts.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(ContactsSnapshot.Empty));
            IRoomPresenceSource presence = Substitute.For<IRoomPresenceSource>();
            _ = this.Session.Presence.Returns(presence);

            _ = this.Session.SendMessageAsync(
                Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<QuoteReplyPreview?>(), Arg.Any<bool>(),
                Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<bool>(), Arg.Any<IReadOnlyList<ChannelMentionWire>>(), Arg.Any<CancellationToken>())
                .Returns(call =>
                {
                    Send send = new(call.ArgAt<Guid>(1), call.ArgAt<string>(2), call.ArgAt<QuoteReplyPreview?>(3), call.ArgAt<Guid>(0), call.ArgAt<bool>(4));
                    this.TextSends.Add(send);
                    return this.Reply(this.Stored(send.ClientMessageId, Guid.CreateVersion7(), ++_seq) with
                    {
                        RoomId = call.ArgAt<Guid>(0),
                        Body = send.Body,
                        QuoteReply = send.Quote,
                        IsInternalNote = call.ArgAt<bool>(4),
                    });
                });
            _ = this.Session.Attachments.SendAttachmentMessageAsync(
                Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<PickedMediaFile>(), Arg.Any<string>(), Arg.Any<QuoteReplyPreview?>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
                .Returns(call =>
                {
                    Send send = new(call.ArgAt<Guid>(1), call.ArgAt<string>(3), call.ArgAt<QuoteReplyPreview?>(4));
                    this.FileSends.Add(send);
                    return this.Reply(this.Stored(send.ClientMessageId, Guid.CreateVersion7(), ++_seq) with { Body = send.Body });
                });

            _ = this.Session.IsRoomKindKnown(Arg.Any<Guid>()).Returns(true);
            _ = this.Session.Attachments.RepeatAttachmentMessageAsync(
                Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<PickedMediaFile>(), Arg.Any<string>(), Arg.Any<QuoteReplyPreview?>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
                .Returns(call =>
                {
                    Send send = new(call.ArgAt<Guid>(1), call.ArgAt<string>(3), call.ArgAt<QuoteReplyPreview?>(4));
                    this.FileRepeats.Add(send);
                    return this.Reply(this.Stored(send.ClientMessageId, Guid.CreateVersion7(), ++_seq) with { Body = send.Body });
                });

            this.Time = new FakeTimeProvider(now ?? s_now);
            IUIDispatcher dispatcher = SingleThreadContext.OfCurrentThread is null ? new FakeSynchronousUIDispatcher() : new SingleThreadUIDispatcher();
            this.Vm = new WorkspaceViewModel(this.Session, dispatcher, new LocalizationService(), _picker, this.Time, clipboardTextWriter: text =>
            {
                this.Copied = text;
                return Task.CompletedTask;
            });
        }

        public IWorkspaceSession Session { get; }

        public WorkspaceViewModel Vm { get; }

        public FakeTimeProvider Time { get; }

        public string Copied { get; private set; } = string.Empty;

        public List<Send> TextSends { get; } = [];

        public List<Send> FileSends { get; } = [];

        public List<Send> FileRepeats { get; } = [];

        /// <summary>Answers a send, given the row the server would return.</summary>
        public Func<ChatMessageItem, Task<ChatMessageItem>> Reply { get; set; } = Task.FromResult;

        public IEnumerable<MessageEntryViewModel> Rows => this.Vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>();

        public void Hide(RoomHistoryRemoval removal) => this.Session.HistoryRemoved += Raise.Event<Action<RoomHistoryRemoval>>(removal);

        public Task OpenAsync(Guid roomId) => this.Vm.SelectRoomAsync(roomId);

        public void Answer() => this.Reply = Task.FromResult;

        // Opens the room with its load still running: what shows then is what the cache kept.
        public async Task AssertKeptShowsWhileLoadingAsync(Guid roomId)
        {
            TaskCompletionSource<IReadOnlyList<ChatMessageItem>> load = new();
            _ = this.Session.LoadMessagesAsync(roomId, Arg.Any<CancellationToken>()).Returns(load.Task);
            Task opening = this.OpenAsync(roomId);

            Assert.True(Assert.Single(this.Rows).IsKept);

            load.SetResult([]);
            await opening.ConfigureAwait(true);
        }

        public void Loads(Guid roomId, params ChatMessageItem[] page)
            => _ = this.Session.LoadMessagesAsync(roomId, Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>(page));

        public void Lose(Loss loss, int after = 0)
        {
            int answered = 0;
            this.Reply = row => answered++ < after
                ? Task.FromResult(row)
                : Task.FromException<ChatMessageItem>(loss == Loss.Timeout ? new TimeoutException() : new NetworkException("Connection lost."));
        }

        public void Refuse(bool transient)
            => this.Reply = row => Task.FromResult(row with
            {
                MessageId = row.ClientMessageId,
                RoomSeq = 0,
                DeliveryState = MessageDeliveryState.Failed,
                IsRefusalTransient = transient,
            });

        public ChatMessageItem Stored(Guid clientMessageId, Guid messageId, long seq)
            => new()
            {
                MessageId = messageId,
                ClientMessageId = clientMessageId,
                RoomId = s_internal,
                RoomSeq = seq,
                SenderId = ChannelSessionFixture.Me,
                SenderName = "Tôi",
                IsMine = true,
                Body = "Xin chào",
                CreatedAtUtc = s_now,
            };

        public void Push(ChatMessageItem message) => this.Session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(message);

        public async Task TypeAndSendAsync(string text)
        {
            this.Vm.MessageComposer.ComposerText = text;
            await this.Vm.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);
        }

        public async Task PickSizedAsync(int bytes, params string[] names)
        {
            foreach (string name in names)
            {
                bool picture = name.EndsWith(".png", StringComparison.Ordinal);
                _picker.NextFiles.Clear();
                _picker.NextFiles.Add(new PickedMediaFile { FileName = name, ContentType = picture ? "image/png" : "application/pdf", Data = new byte[bytes] });
                await this.Vm.MessageComposer.Attachments.PickAndSendFileCommand.ExecuteAsync(null).ConfigureAwait(true);
            }
        }

        public async Task PickImageAsync(string name, int bytes)
        {
            _picker.NextImages.Clear();
            _picker.NextImages.Add(new PickedMediaFile { FileName = name, ContentType = "image/png", Data = new byte[bytes] });
            await this.Vm.MessageComposer.Attachments.PickAndSendImageCommand.ExecuteAsync(null).ConfigureAwait(true);
        }

        public async Task PickAsync(params string[] names)
        {
            foreach (string name in names)
            {
                _picker.NextFiles.Clear();
                _picker.NextFiles.Add(new PickedMediaFile { FileName = name, ContentType = "application/pdf", Data = new byte[16] });
                await this.Vm.MessageComposer.Attachments.PickAndSendFileCommand.ExecuteAsync(null).ConfigureAwait(true);
            }
        }
    }
}

/// <summary>Runs a command of a row the way a press does and waits for it.</summary>
internal static class UnansweredSendCommands
{
    public static Task PressAsync(this System.Windows.Input.ICommand command)
        => command is CommunityToolkit.Mvvm.Input.IAsyncRelayCommand async
            ? async.ExecuteAsync(null)
            : throw new InvalidOperationException("Not an asynchronous command.");
}

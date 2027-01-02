// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using NSubstitute;
using Microsoft.Extensions.Time.Testing;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Contracts.Storage;
using Nx.Socket.Chat.Messages;
using Nx.Socket.Chat.Rooms;
using Nx.Socket.Omnichannel.Contacts;
using Nx.Socket.Omnichannel.Conversations;
using Nx.Socket.Omnichannel.Messages;
using Nx.Socket.Storage;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Contacts;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Omnichannel.Inbox;

/// <summary>
/// A reply the platform has not taken yet shows a waiting mark, from the server's snapshot to the bubble, through the
/// real session, composer and timeline.
/// </summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources; sessions are disposed with the fixture.")]
public sealed class WaitingReplyTests
{
    private static readonly Guid s_omni = ChannelSessionFixture.RoomA;
    private static readonly Guid s_other = ChannelSessionFixture.RoomB;
    private static readonly Guid s_internal = Guid.Parse("01930000-0000-7000-8000-00000000e9b1");
    private static readonly Guid s_message = Guid.Parse("01930000-0000-7000-8000-00000000e9a1");
    private static readonly LocalizationService s_loc = new();

    [Theory]
    [InlineData(DeliveryState.Pending, MessageDirection.Outbound, DeliveryTickKind.Waiting, "DeliveryPillWaitingLabel")]
    [InlineData(DeliveryState.Sent, MessageDirection.Outbound, DeliveryTickKind.Sent, "DeliveryPillSentLabel")]
    [InlineData(DeliveryState.Failed, MessageDirection.Outbound, DeliveryTickKind.Alert, "DeliveryPillFailedLabel")]
    [InlineData(DeliveryState.PartiallySent, MessageDirection.Outbound, DeliveryTickKind.Alert, "DeliveryPillPartiallySentLabel")]
    [InlineData(DeliveryState.None, MessageDirection.Outbound, DeliveryTickKind.Sent, "DeliveryPillSentLabel")]
    [InlineData(DeliveryState.Pending, MessageDirection.Inbound, DeliveryTickKind.None, null)]
    [InlineData(DeliveryState.Pending, MessageDirection.InternalNote, DeliveryTickKind.Sent, "DeliveryPillSentLabel")]
    public async Task Snapshot_ReachesTheBubble(DeliveryState state, MessageDirection direction, DeliveryTickKind tick, string? name)
    {
        Workspace w = await Workspace.OpenAsync(Message(state, direction)).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable wScope = w.ConfigureAwait(true);

        MessageEntryViewModel row = w.Row;

        string expected = name is null ? string.Empty : s_loc.Get(name);
        Assert.Equal(tick, row.DeliveryTick);
        Assert.Equal(expected, row.DeliveryTickAccessibleName);
        Assert.Equal(tick == DeliveryTickKind.Waiting, row.Message.IsAwaitingPlatform);
        // A failed reply has its reason line and a note its card: neither has the pill.
        bool pill = direction == MessageDirection.Outbound && tick is DeliveryTickKind.Waiting or DeliveryTickKind.Sent;
        Assert.Equal(pill, row.HasBottomDeliveryPill);
        Assert.Equal(pill ? expected : string.Empty, row.BottomDeliveryPillText);

        // The details text is the same as the mark's name.
        row.ViewDetailsCommand.Execute(null);
        Assert.Equal(expected, w.Vm.MessageTimeline.MessageDetails.Status);
    }

    [Theory]
    [InlineData("vi-VN", "Đang chờ gửi")]
    [InlineData("en-US", "Waiting to be sent")]
    public void WaitingText_IsLocalized(string culture, string expected)
    {
        LocalizationService loc = new();
        if (culture != loc.ActiveCulture.Name)
        {
            loc.ToggleLocale();
        }


        Assert.Equal(expected, loc.DeliveryPillWaitingLabel);
        Assert.Equal(expected, TimelineLabels.Create(loc).DeliveryWaiting);
    }

    [Theory]
    [InlineData(DeliveryState.Sent, DeliveryTickKind.Sent)]
    [InlineData(DeliveryState.Failed, DeliveryTickKind.Alert)]
    public async Task TextReply_WaitsAfterTheSend_AndFollowsThePushedChange(DeliveryState state, DeliveryTickKind tick)
    {
        Workspace w = await Workspace.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable wScope = w.ConfigureAwait(true);
        w.ServerTakesText(s_omni);

        await w.SendAsync("trả lời").ConfigureAwait(true);

        Assert.Equal(DeliveryTickKind.Waiting, w.Row.DeliveryTick);
        Assert.Equal(s_loc.DeliveryPillWaitingLabel, w.Row.BottomDeliveryPillText);

        w.Push(w.LastSent(state, modSeq: 9));

        Assert.Equal(tick, w.Row.DeliveryTick);
        Assert.False(w.Row.Message.IsAwaitingPlatform);
    }

    [Fact]
    public async Task FileReply_WaitsAfterTheSend_AndFollowsThePushedChange()
    {
        Workspace w = await Workspace.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable wScope = w.ConfigureAwait(true);
        w.ServerTakesFile();
        w.Picker.NextFiles.Add(ContactAndManagementBehaviourTests.File("a.pdf", "application/pdf"));
        await w.Vm.MessageComposer.Attachments.PickAndSendFileCommand.ExecuteAsync(null).ConfigureAwait(true);

        await w.SendAsync(string.Empty).ConfigureAwait(true);

        Assert.Equal(MessageDeliveryState.Sent, w.Row.Message.DeliveryState);
        Assert.Equal(DeliveryTickKind.Waiting, w.Row.DeliveryTick);

        w.Push(w.LastSent(DeliveryState.Sent, modSeq: 9));

        Assert.Equal(DeliveryTickKind.Sent, w.Row.DeliveryTick);
    }

    [Theory]
    [InlineData(DeliveryState.Sent, DeliveryTickKind.Sent)]
    [InlineData(DeliveryState.Failed, DeliveryTickKind.Alert)]
    public async Task ChangeThatArrivesBeforeTheReplyOfTheSend_Stays(DeliveryState state, DeliveryTickKind tick)
    {
        Workspace w = await Workspace.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable wScope = w.ConfigureAwait(true);
        TaskCompletionSource<SendChannelMessageOutcome> reply = w.ServerHoldsText(s_omni);

        Task send = w.SendAsync("trả lời");
        w.Push(w.LastSent(state, modSeq: 9));
        reply.SetResult(w.Answer);
        await send.ConfigureAwait(true);

        Assert.Equal(tick, w.Row.DeliveryTick);
        Assert.False(w.Row.Message.IsAwaitingPlatform);
    }

    [Fact]
    public async Task InternalRoom_OwnMessageShowsTheCheckAtOnce()
    {
        Workspace w = await Workspace.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable wScope = w.ConfigureAwait(true);
        _ = w.Harness.Socket.Messages.SendMessageAsync(
                s_internal, Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<Guid?>(), Arg.Any<Guid[]?>(),
                Arg.Any<bool>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns(new SendMessageOutcome(OpStatus.Ok, s_message, 1, 1_700_000_000_000));

        ChatMessageItem sent = await w.Harness.Session.SendMessageAsync(s_internal, Guid.CreateVersion7(), "chào", null, false, [], false, []).ConfigureAwait(true);

        Assert.False(sent.IsAwaitingPlatform);
        Assert.Equal(MessageDeliveryState.Sent, sent.DeliveryState);
    }

    [Fact]
    public async Task InternalNote_NeverWaits()
    {
        Workspace w = await Workspace.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable wScope = w.ConfigureAwait(true);
        _ = w.Harness.Socket.ChannelMessages.AddInternalNoteAsync(s_omni, Arg.Any<Guid>(), "ghi chú", Arg.Any<CancellationToken>())
            .Returns(new SendChannelMessageOutcome(OpStatus.Ok, s_message, 1, 1_700_000_000_000));

        ChatMessageItem note = await w.Harness.Session.SendMessageAsync(s_omni, Guid.CreateVersion7(), "ghi chú", null, true, [], false, []).ConfigureAwait(true);

        Assert.True(note.IsInternalNote);
        Assert.False(note.IsAwaitingPlatform);
    }

    // The pushed row has no picture, so the timeline reads the uploaded one back. Here that read ends after the reply.
    [SingleThreadTheory]
    [InlineData(DeliveryState.Sent, DeliveryTickKind.Sent, true)]
    [InlineData(DeliveryState.Failed, DeliveryTickKind.Alert, true)]
    [InlineData(DeliveryState.Sent, DeliveryTickKind.Sent, false)]
    public async Task ChangeThatArrivesBeforeTheReplyOfAPictureSend_KeepsThePictureJustSent(DeliveryState state, DeliveryTickKind tick, bool preload)
    {
        BackgroundPostsWait dispatcher = new();
        Workspace w = await Workspace.OpenAsync(dispatcher).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable wScope = w.ConfigureAwait(true);
        w.Vm.ApplyPreferences(new UserPreferences { AutoPreloadMediaOnSync = preload });
        TaskCompletionSource<SendChannelMessageOutcome> reply = w.ServerHoldsFile();
        (PickedMediaFile picture, Task send) = await w.SendPictureAsync(state).ConfigureAwait(true);
        reply.SetResult(w.Answer);
        await send.ConfigureAwait(true);

        await dispatcher.RunNextAsync().ConfigureAwait(true);

        Assert.Same(picture.Data, w.Row.AttachmentImageBytes);
        // A picture read from this device shows also when pictures are not loaded on their own.
        Assert.True(w.Row.IsAttachmentPreviewLoaded);
        Assert.Equal(tick, w.Row.DeliveryTick);
        Assert.False(w.Row.Message.IsAwaitingPlatform);
        Assert.Equal(s_message, w.Row.MessageId);
        Assert.Equal(9, w.Row.Message.ChangeSeq);
    }

    [SingleThreadFact]
    public async Task PictureReadBeforeTheReplyOfTheSend_IsNotReplacedByTheReply()
    {
        BackgroundPostsWait dispatcher = new();
        Workspace w = await Workspace.OpenAsync(dispatcher).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable wScope = w.ConfigureAwait(true);
        TaskCompletionSource<SendChannelMessageOutcome> reply = w.ServerHoldsFile();
        (PickedMediaFile picture, Task send) = await w.SendPictureAsync(DeliveryState.Sent).ConfigureAwait(true);
        await dispatcher.RunNextAsync().ConfigureAwait(true);
        byte[]? read = w.Row.AttachmentImageBytes;
        Assert.Equal(picture.Data, read);

        reply.SetResult(w.Answer);
        await send.ConfigureAwait(true);

        Assert.Same(read, w.Row.AttachmentImageBytes);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task CachedRowOfASend_WaitsUnlessTheChangeCameFirst(bool file, bool changeFirst)
    {
        Workspace w = await Workspace.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable wScope = w.ConfigureAwait(true);
        TaskCompletionSource<SendChannelMessageOutcome> reply = file ? w.ServerHoldsFile() : w.ServerHoldsText(s_omni);
        Guid clientMessageId = Guid.CreateVersion7();
        Task<ChatMessageItem> send = file
            ? w.Harness.Session.Attachments.SendAttachmentMessageAsync(s_omni, clientMessageId, ContactAndManagementBehaviourTests.File("a.pdf", "application/pdf"), string.Empty, null, [], false)
            : w.Harness.Session.SendMessageAsync(s_omni, clientMessageId, "trả lời", null, false, [], false, []);

        await w.ReplyAsked.ConfigureAwait(true);
        if (changeFirst)
        {
            w.Push(w.LastSent(DeliveryState.Failed, modSeq: 9));
        }

        reply.SetResult(w.Answer);
        _ = await send.ConfigureAwait(true);

        ChatMessageItem cached = Assert.Single(await w.Harness.Session.LoadCachedMessagesAsync(s_omni).ConfigureAwait(true));
        Assert.Equal(!changeFirst, cached.IsAwaitingPlatform);
        Assert.Equal(changeFirst ? MessageDeliveryState.Failed : MessageDeliveryState.Sent, cached.DeliveryState);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CachedRow_SaysWhatTheCacheKnows(bool waiting)
    {
        string directory = Path.Combine(Path.GetTempPath(), "nx-waiting-" + Guid.NewGuid().ToString("N"));
        LocalWorkspaceStore store = await LocalWorkspaceStore.OpenOnDiskAsync("0123456789abcdef", Path.Combine(directory, "store-1")).ConfigureAwait(true);
        await using (store.ConfigureAwait(true))
        {
            ChatMessageItem row = new()
            {
                MessageId = s_message,
                RoomId = s_omni,
                RoomSeq = 1,
                SenderId = ChannelSessionFixture.Me,
                SenderName = "Tôi",
                IsMine = true,
                IsAwaitingPlatform = waiting,
            };
            await store.UpsertMessagesAsync(s_omni, [new StoredMessage(row, 0)]).ConfigureAwait(true);

            Assert.Equal(waiting, Assert.Single(await store.LoadMessagesAsync(s_omni, 10).ConfigureAwait(true)).IsAwaitingPlatform);
        }
    }

    // A waiting message is a sent one for every rule: were the flag a delivery state of its own, each of these would refuse it.
    [Fact]
    public async Task WaitingMessage_CanStillBeRecalledReactedToAndForwarded()
    {
        Workspace waiting = await Workspace.OpenAsync(Message(DeliveryState.Pending, MessageDirection.Outbound)).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable waitingScope = waiting.ConfigureAwait(true);
        Workspace sent = await Workspace.OpenAsync(Message(DeliveryState.Sent, MessageDirection.Outbound)).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable sentScope = sent.ConfigureAwait(true);

        Assert.True(waiting.Row.Message.IsAwaitingPlatform);
        Assert.True(sent.Row.CanRecallMessage);
        Assert.True(waiting.Row.CanRecallMessage);
        Assert.NotEmpty(sent.Row.ReactionChoices);
        Assert.Equal(sent.Row.ReactionChoices.Count, waiting.Row.ReactionChoices.Count);

        foreach (Workspace w in new[] { waiting, sent })
        {
            _ = w.Harness.Socket.ChannelMessages.SetChannelMessageReactionAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<Reaction>(), Arg.Any<CancellationToken>())
                .Returns(OpStatus.Ok);
            await ((IAsyncRelayCommand<string>)w.Row.QuickReactCommand).ExecuteAsync(w.Row.ReactionChoices[0].Emoji).ConfigureAwait(true);
            _ = await w.Harness.Socket.ChannelMessages.ReceivedWithAnyArgs(1).SetChannelMessageReactionAsync(default, default, default, default).ConfigureAwait(true);

            w.ServerTakesText(s_other);
            w.Row.ShareCommand.Execute(null);
            w.Vm.MessageTimeline.ShareDialog.FilteredTargets.Single(t => t.RoomId == s_other).IsSelected = true;
            await w.Vm.MessageTimeline.ShareDialog.ConfirmShareCommand.ExecuteAsync(null).ConfigureAwait(true);
            _ = await w.Harness.Socket.ChannelMessages.Received(1).SendChannelMessageAsync(
                s_other, Arg.Any<Guid>(), "xin chào", Arg.Is<Guid?>(o => o == null), Arg.Any<IReadOnlyList<ChannelMentionWire>>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    // Forwarding reads the state in one place: where a message without a told end finds it in the room's setting.
    [SingleThreadTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EndedMessage_IsNotLeftToForward_WaitingOrNot(bool waiting)
    {
        DateTimeOffset now = new(2026, 12, 18, 13, 15, 0, TimeSpan.Zero);
        FakeTimeProvider time = new(now);
        IWorkspaceSession session = ChannelVmFixture.CreateSession(OmnichannelPermissionSet.Create(OmnichannelPermissions.Handle));
        IReadOnlyList<ConversationRoomItem> rooms = await session.LoadCachedRoomsAsync().ConfigureAwait(true);
        IReadOnlyList<ConversationRoomItem> disappearing = [rooms[0] with { DisappearingSeconds = 60 }];
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(disappearing));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(disappearing));
        IReadOnlyList<ChatMessageItem> messages =
        [
            new()
            {
                MessageId = s_message,
                RoomId = ChannelVmFixture.Room,
                RoomSeq = 1,
                SenderId = ChannelSessionFixture.Me,
                SenderName = "Tôi",
                IsMine = true,
                Body = "xin chào",
                IsAwaitingPlatform = waiting,
                CreatedAtUtc = now,
            },
        ];
        _ = session.LoadMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(messages));

        WorkspaceViewModel vm = new(session, new SingleThreadUIDispatcher(), new LocalizationService(), new FakeFilePickerService(), time);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        await vm.InitializeAsync().ConfigureAwait(true);
        await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
        await vm.SelectRoomAsync(ChannelVmFixture.Room).ConfigureAwait(true);
        Assert.Single(vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>()).ShareCommand.Execute(null);
        Assert.True(vm.MessageTimeline.ShareDialog.IsOpen);

        time.Advance(TimeSpan.FromMinutes(2));

        Assert.False(vm.MessageTimeline.ShareDialog.IsOpen);
    }

    private static ChannelMessageSnapshot Message(DeliveryState state, MessageDirection direction)
        => new(
            s_message,
            s_omni,
            1,
            direction,
            direction == MessageDirection.Inbound ? Guid.Empty : ChannelSessionFixture.Me,
            Guid.Empty,
            "xin chào",
            Guid.Empty,
            string.Empty,
            string.Empty,
            0,
            state,
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            Guid.Empty,
            false,
            Reaction.None,
            Reaction.None)
        { ModSeq = 1 };

    // The app's UI thread for a test on one thread, except that what background work posts waits for the test to run it.
    private sealed class BackgroundPostsWait : IUIDispatcher
    {
        private readonly Channel<Action> _held = Channel.CreateUnbounded<Action>();

        public void Post(Action action)
        {
            if (SingleThreadContext.OfCurrentThread is null)
            {
                _ = _held.Writer.TryWrite(action);
            }
            else
            {
                action();
            }
        }

        /// <summary>Waits for the one post of background work and runs it.</summary>
        public async Task RunNextAsync()
        {
            Action next = await _held.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
            Assert.Equal(0, _held.Reader.Count);
            next();
        }
    }

    private sealed class Workspace : IAsyncDisposable
    {
        private readonly HttpClient _http;
        private readonly TaskCompletionSource _asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private Guid _clientMessageId;

        private Workspace(HttpClient http)
        {
            _http = http;
            this.Harness = new SessionHarness([OmnichannelPermissions.Read, OmnichannelPermissions.Handle], http);
        }

        public SessionHarness Harness { get; }

        /// <summary>Completes when the reply reached the server.</summary>
        public Task ReplyAsked => _asked.Task.WaitAsync(TimeSpan.FromSeconds(30));

        public FakeFilePickerService Picker { get; } = new();

        public WorkspaceViewModel Vm { get; private set; } = null!;

        public SendChannelMessageOutcome Answer { get; } = new(OpStatus.Ok, s_message, 1, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

        public MessageEntryViewModel Row => Assert.Single(this.Vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>());

        public static Task<Workspace> OpenAsync(params ChannelMessageSnapshot[] history)
            => OpenAsync(new FakeSynchronousUIDispatcher(), history);

        public static async Task<Workspace> OpenAsync(IUIDispatcher dispatcher, params ChannelMessageSnapshot[] history)
        {
            Workspace w = new(new HttpClient(new FakeSidecarHandler()));
            _ = w.Harness.Socket.ChannelMessages.SyncConversationAsync(s_omni, Arg.Any<long>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
                .Returns(new SyncConversationOutcome(OpStatus.Ok, false, 1, history));
            _ = w.Harness.Socket.ChannelContacts.GetChannelContactAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(new GetChannelContactOutcome(OpStatus.NotFound, null));
            _ = w.Harness.Socket.Rooms.ListRoomBoardItemsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns((OpStatus.NotFound, (IReadOnlyList<RoomBoardItemSnapshot>)[]));
            await w.Harness.SeedChannelRoomsAsync(
                    ChannelSessionFixture.Conv(s_omni, ChannelSessionFixture.ContactA) with { LastSeq = history.Length },
                    ChannelSessionFixture.Conv(s_other, Guid.CreateVersion7()))
                .ConfigureAwait(true);
            w.Vm = new WorkspaceViewModel(w.Harness.Session, dispatcher, new LocalizationService(), w.Picker, new FakeTimeProvider(DateTimeOffset.UtcNow));
            await w.Vm.InitializeAsync().ConfigureAwait(true);
            await w.Vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
            await w.Vm.SelectRoomAsync(s_omni).ConfigureAwait(true);
            return w;
        }

        public void ServerTakesText(Guid roomId)
            => this.ServerHoldsText(roomId).SetResult(this.Answer);

        public TaskCompletionSource<SendChannelMessageOutcome> ServerHoldsText(Guid roomId)
        {
            TaskCompletionSource<SendChannelMessageOutcome> reply = new();
            _ = this.Harness.Socket.ChannelMessages.SendChannelMessageAsync(
                    roomId, Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<Guid?>(),
                    Arg.Any<IReadOnlyList<ChannelMentionWire>>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
                .Returns(call =>
                {
                    _clientMessageId = call.ArgAt<Guid>(1);
                    _ = _asked.TrySetResult();
                    return reply.Task;
                });
            return reply;
        }

        public Guid UploadedObjectId { get; } = Guid.CreateVersion7();

        public void ServerTakesFile()
            => this.ServerHoldsFile().SetResult(this.Answer);

        public TaskCompletionSource<SendChannelMessageOutcome> ServerHoldsFile()
        {
            Guid objectId = this.UploadedObjectId;
            _ = this.Harness.Socket.Storage.RequestObjectUploadTicketAsync(
                    Arg.Any<StorageObjectPurpose>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<long>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
                .Returns(new ObjectUploadTicketOutcome(OpStatus.Ok, objectId, "https://sidecar.example.test", "ticket"));
            _ = this.Harness.Socket.Storage.CompleteObjectUploadAsync(objectId, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
            return this.ServerHoldsText(s_omni);
        }

        public ChannelMessageSnapshot LastSent(DeliveryState state, long modSeq)
            => Message(state, MessageDirection.Outbound) with { ClientMessageId = _clientMessageId, ModSeq = modSeq };

        public void Push(ChannelMessageSnapshot message) => this.Harness.PushChannelMessage(message);

        /// <summary>Sends a picture and pushes the server's change of it while the reply is still on its way.</summary>
        public async Task<(PickedMediaFile Picture, Task Send)> SendPictureAsync(DeliveryState state)
        {
            PickedMediaFile picture = ContactAndManagementBehaviourTests.File("a.png", "image/png");
            this.Picker.NextImages.Add(picture);
            await this.Vm.MessageComposer.Attachments.PickAndSendImageCommand.ExecuteAsync(null).ConfigureAwait(true);

            Task send = this.SendAsync(string.Empty);
            await this.ReplyAsked.ConfigureAwait(true);
            this.Push(this.LastSent(state, modSeq: 9) with
            {
                Body = string.Empty,
                AttachmentObjectId = this.UploadedObjectId,
                AttachmentFileName = "a.png",
                AttachmentContentType = "image/png",
                AttachmentSizeBytes = picture.Data.LongLength,
            });
            return (picture, send);
        }

        public async Task SendAsync(string text)
        {
            this.Vm.MessageComposer.ComposerText = text;
            await this.Vm.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);
        }

        public async ValueTask DisposeAsync()
        {
            await this.Vm.DisposeAsync().ConfigureAwait(true);
            await this.Harness.DisposeAsync().ConfigureAwait(true);
            _http.Dispose();
        }
    }
}

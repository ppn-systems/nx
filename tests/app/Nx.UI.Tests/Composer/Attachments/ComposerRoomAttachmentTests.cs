// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Messages;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Rooms.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.Tests.Omnichannel;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Contacts;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Composer.Attachments;

/// <summary>A pending attachment stays with the room in which the member started to add it.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class ComposerRoomAttachmentTests
{
    private static readonly Guid s_internal = Guid.Parse("01930000-0000-7000-8000-00000000a001");
    private static readonly Guid s_customer = Guid.Parse("01930000-0000-7000-8000-00000000a002");
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 13, 15, 0, TimeSpan.Zero);

    /// <summary>The ways of adding a file that await something first.</summary>
    public enum Source
    {
        Image,
        File,
        Folder,
        Paste,
        Capture,
    }

    [Fact]
    public Task InternalRoomToCustomerAndBack_TrayFollowsTheRoom() => RunAsync(async h =>
    {
        await h.PickFileAsync("plan.pdf").ConfigureAwait(true);

        await h.OpenAsync(s_customer).ConfigureAwait(true);

        Assert.Empty(h.Tray);
        Assert.False(h.Vm.MessageComposer.Attachments.HasPendingAttachment);
        Assert.False(h.Vm.MessageComposer.CanSendMessage);

        await h.OpenAsync(s_internal).ConfigureAwait(true);

        Assert.Equal(["plan.pdf"], h.Tray);
    });

    [Fact]
    public Task TwoRooms_KeepTheirOwnFiles() => RunAsync(async h =>
    {
        await h.PickFileAsync("plan.pdf").ConfigureAwait(true);
        await h.OpenAsync(s_customer).ConfigureAwait(true);
        await h.PickFileAsync("price.pdf").ConfigureAwait(true);

        Assert.Equal(["price.pdf"], h.Tray);
        await h.OpenAsync(s_internal).ConfigureAwait(true);
        Assert.Equal(["plan.pdf"], h.Tray);
        await h.OpenAsync(s_customer).ConfigureAwait(true);
        Assert.Equal(["price.pdf"], h.Tray);
    });

    [Fact]
    public Task SendingInTheSecondRoom_SendsNoAttachment() => RunAsync(async h =>
    {
        await h.PickFileAsync("plan.pdf").ConfigureAwait(true);
        await h.OpenAsync(s_customer).ConfigureAwait(true);
        h.Vm.MessageComposer.ComposerText = "Xin chào";

        await h.Vm.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = await h.Session.Attachments.DidNotReceive().SendAttachmentMessageAsync(
            Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<PickedMediaFile>(), Arg.Any<string>(), Arg.Any<QuoteReplyPreview?>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await h.Session.Received(1).SendMessageAsync(
            s_customer, Arg.Any<Guid>(), "Xin chào", Arg.Any<QuoteReplyPreview?>(), false,
            Arg.Any<IReadOnlyList<Guid>>(), false, Arg.Any<IReadOnlyList<ChannelMentionWire>>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        await h.OpenAsync(s_internal).ConfigureAwait(true);
        Assert.Equal(["plan.pdf"], h.Tray);
    });

    [Theory]
    [InlineData(Source.Image)]
    [InlineData(Source.File)]
    [InlineData(Source.Folder)]
    [InlineData(Source.Paste)]
    [InlineData(Source.Capture)]
    public Task AnAddThatEndsAfterTheRoomChanged_LandsWhereItBegan(Source source) => RunAsync(async h =>
    {
        Task adding = h.Start(source, "late.png", "image/png");
        await h.OpenAsync(s_customer).ConfigureAwait(true);

        await h.FinishAsync(adding).ConfigureAwait(true);

        Assert.Empty(h.Tray);
        await h.OpenAsync(s_internal).ConfigureAwait(true);
        Assert.Equal(["late.png"], h.Tray);
    });

    [Fact]
    public Task AFileTheOtherChannelRefuses_StaysInTheInternalRoomItWasPickedIn() => RunAsync(async h =>
    {
        Task adding = h.Start(Source.File, "clip.mp4", "video/mp4");
        await h.OpenAsync(s_customer).ConfigureAwait(true);

        await h.FinishAsync(adding).ConfigureAwait(true);

        Assert.Empty(h.Tray);
        Assert.Equal(string.Empty, h.Vm.CustomerInfo.OmnichannelErrorText);
        await h.OpenAsync(s_internal).ConfigureAwait(true);
        Assert.Equal(["clip.mp4"], h.Tray);
    });

    [Theory]
    [InlineData(Source.File)]
    [InlineData(Source.Capture)]
    public Task AFileItsOwnChannelRefuses_IsRefusedAfterTheRoomChanged(Source source) => RunAsync(async h =>
    {
        await h.OpenAsync(s_customer).ConfigureAwait(true);
        Task adding = h.Start(source, "a.webp", "image/webp");
        await h.OpenAsync(s_internal).ConfigureAwait(true);

        await h.FinishAsync(adding).ConfigureAwait(true);

        Assert.Empty(h.Tray);
        LocalizationService loc = new();
        Assert.Equal(loc.Format("OmnichannelErrorOtherConversationFormat", loc.Get("ComposerAttachmentKindNotAccepted")), h.Vm.CustomerInfo.OmnichannelErrorText);
        await h.OpenAsync(s_customer).ConfigureAwait(true);
        Assert.Empty(h.Tray);
    });

    [Fact]
    public Task APickStartedInNoteMode_IsRefusedAfterTheRoomChanged() => RunAsync(async h =>
    {
        await h.OpenAsync(s_customer).ConfigureAwait(true);
        h.Vm.MessageComposer.SetInternalNoteModeCommand.Execute(null);
        Task adding = h.Start(Source.File, "a.pdf", "application/pdf");
        await h.OpenAsync(s_internal).ConfigureAwait(true);

        await h.FinishAsync(adding).ConfigureAwait(true);

        await h.OpenAsync(s_customer).ConfigureAwait(true);
        Assert.Empty(h.Tray);
    });

    [Fact]
    public Task DraftsNotKept_LeavingARoomDropsItsFiles() => RunAsync(async h =>
    {
        h.Vm.ApplyPreferences(new UserPreferences { AutoRestoreDrafts = false });
        await h.PickFileAsync("plan.pdf").ConfigureAwait(true);

        await h.OpenAsync(s_customer).ConfigureAwait(true);
        await h.OpenAsync(s_internal).ConfigureAwait(true);

        Assert.Empty(h.Tray);
    });

    [Fact]
    public Task DraftsNotKept_APickThatEndsInAnotherRoomIsDropped() => RunAsync(async h =>
    {
        h.Vm.ApplyPreferences(new UserPreferences { AutoRestoreDrafts = false });
        Task adding = h.Start(Source.File, "late.pdf", "application/pdf");
        await h.OpenAsync(s_customer).ConfigureAwait(true);

        await h.FinishAsync(adding).ConfigureAwait(true);

        Assert.Empty(h.Tray);
        await h.OpenAsync(s_internal).ConfigureAwait(true);
        Assert.Empty(h.Tray);
    });

    [Fact]
    public Task ARoomThatDropsOutOfOneListAndReturns_KeepsItsFilesAndDraft() => RunAsync(async h =>
    {
        await h.PickFileAsync("kept.pdf").ConfigureAwait(true);
        h.Vm.MessageComposer.ComposerText = "bản nháp";
        Task adding = h.Start(Source.File, "late.pdf", "application/pdf");
        await h.OpenAsync(s_customer).ConfigureAwait(true);

        h.PushRooms(h.CustomerRoom);
        await h.FinishAsync(adding).ConfigureAwait(true);
        h.PushRooms(h.InternalRoom, h.CustomerRoom);
        await h.OpenAsync(s_internal).ConfigureAwait(true);

        Assert.Equal(["kept.pdf", "late.pdf"], h.Tray);
        Assert.Equal("bản nháp", h.Vm.MessageComposer.ComposerText);
    });

    // A failed sync answers with the local cache, which can lack rooms or be empty.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AFailedSync_LosesNothing(bool emptyCache) => RunAsync(async h =>
    {
        await h.PickFileAsync("kept.pdf").ConfigureAwait(true);
        h.Vm.MessageComposer.ComposerText = "bản nháp";
        await h.OpenAsync(s_customer).ConfigureAwait(true);

        h.PushRooms(emptyCache ? [] : [h.CustomerRoom]);
        h.PushRooms(h.InternalRoom, h.CustomerRoom);
        await h.OpenAsync(s_internal).ConfigureAwait(true);

        Assert.Equal(["kept.pdf"], h.Tray);
        Assert.Equal("bản nháp", h.Vm.MessageComposer.ComposerText);
    });

    [Fact]
    public Task TheOpenRoomThatDropsOutAndReturns_StillTakesFiles() => RunAsync(async h =>
    {
        await h.OpenAsync(s_customer).ConfigureAwait(true);
        h.PushRooms(h.InternalRoom);
        h.PushRooms(h.InternalRoom, h.CustomerRoom);

        await h.PickFileAsync("price.pdf").ConfigureAwait(true);

        Assert.Equal(["price.pdf"], h.Tray);
    });

    [Fact]
    public Task TheOpenRoomLeftAndJoinedAgain_StillTakesFiles() => RunAsync(async h =>
    {
        await h.LeaveFromContactsAsync().ConfigureAwait(true);
        await h.PickFileAsync("refused.pdf").ConfigureAwait(true);
        Assert.Empty(h.Tray);
        h.PushRooms(h.InternalRoom, h.CustomerRoom);

        await h.PickFileAsync("plan.pdf").ConfigureAwait(true);

        Assert.Equal(["plan.pdf"], h.Tray);
    });

    [Fact]
    public Task ARoomLeftWhileAFileIsBeingAdded_DropsIt() => RunAsync(async h =>
    {
        Task adding = h.Start(Source.File, "late.pdf", "application/pdf");
        await h.OpenAsync(s_customer).ConfigureAwait(true);
        await h.LeaveFromContactsAsync().ConfigureAwait(true);
        h.PushRooms(h.InternalRoom, h.CustomerRoom);

        await h.FinishAsync(adding).ConfigureAwait(true);

        await h.OpenAsync(s_internal).ConfigureAwait(true);
        Assert.Empty(h.Tray);
    });

    [Fact]
    public Task LeavingTheOpenRoom_DropsItsDraft() => RunAsync(async h =>
    {
        h.Vm.MessageComposer.ComposerText = "bản nháp";

        await h.Vm.Room.RoomActions.LeaveCommand.ThenConfirmAsync(h.Vm.Room.RoomActions.Confirmation).ConfigureAwait(true);
        h.PushRooms(h.InternalRoom, h.CustomerRoom);
        await h.OpenAsync(s_internal).ConfigureAwait(true);

        Assert.Equal(string.Empty, h.Vm.MessageComposer.ComposerText);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ACaptureThatEndsInItsOpenRoom_FollowsTheNoteRule(bool switchedAwayAndBack) => RunAsync(async h =>
    {
        await h.OpenAsync(s_customer).ConfigureAwait(true);
        Task adding = h.Start(Source.Capture, "shot.png", "image/png");
        h.Vm.MessageComposer.SetInternalNoteModeCommand.Execute(null);
        if (switchedAwayAndBack)
        {
            await h.OpenAsync(s_internal).ConfigureAwait(true);
            await h.OpenAsync(s_customer).ConfigureAwait(true);
        }

        await h.FinishAsync(adding).ConfigureAwait(true);

        Assert.True(h.Vm.MessageComposer.IsInternalNoteMode);
        Assert.Empty(h.Tray);
        Assert.Equal(new LocalizationService().Get("ComposerAttachmentNoteNotAllowed"), h.Vm.CustomerInfo.OmnichannelErrorText);
    });

    [Fact]
    public Task LeavingTheOpenRoom_DropsItsFiles() => RunAsync(async h =>
    {
        await h.PickFileAsync("plan.pdf").ConfigureAwait(true);

        await h.Vm.Room.RoomActions.LeaveCommand.ThenConfirmAsync(h.Vm.Room.RoomActions.Confirmation).ConfigureAwait(true);

        Assert.NotEqual(s_internal, h.Vm.Room.ActiveRoomId);
        Assert.Empty(h.Tray);
        h.PushRooms(h.InternalRoom, h.CustomerRoom);
        await h.OpenAsync(s_internal).ConfigureAwait(true);
        Assert.Empty(h.Tray);
    });

    [Fact]
    public Task AGroupLeftFromContacts_LosesItsFiles() => RunAsync(async h =>
    {
        await h.PickFileAsync("plan.pdf").ConfigureAwait(true);
        await h.OpenAsync(s_customer).ConfigureAwait(true);

        await h.LeaveFromContactsAsync().ConfigureAwait(true);

        h.PushRooms(h.InternalRoom, h.CustomerRoom);
        await h.OpenAsync(s_internal).ConfigureAwait(true);
        Assert.Empty(h.Tray);
    });

    [Fact]
    public Task AClosedWorkspace_HoldsNoFiles() => RunAsync(async h =>
    {
        await h.PickFileAsync("plan.pdf").ConfigureAwait(true);
        Task adding = h.Start(Source.File, "late.pdf", "application/pdf");

        await h.Vm.DisposeAsync().ConfigureAwait(true);
        await h.FinishAsync(adding).ConfigureAwait(true);

        Assert.Empty(h.Tray);
    });

    [Fact]
    public Task LeavingARoom_StopsTypingForThatRoomAndSwallowsAFailedSignal() => RunAsync(async h =>
    {
        h.Vm.MessageComposer.ComposerText = "đang gõ";
        _ = h.Presence.SendTypingAsync(s_internal, false, Arg.Any<CancellationToken>())
            .Returns<Task>(_ => throw new InvalidOperationException("offline"));
        _ = h.Session.SendTypingAsync(s_internal, false, Arg.Any<CancellationToken>())
            .Returns<Task>(_ => throw new InvalidOperationException("offline"));

        await h.OpenAsync(s_customer).ConfigureAwait(true);

        Assert.Equal(s_customer, h.Vm.Room.ActiveRoomId);
        await h.Presence.Received(1).SendTypingAsync(s_internal, false, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    });

    [Fact]
    public Task AStorageFullRefusal_IsSaidByTheFilesHeldBehindIt() => RunAsync(async h =>
    {
        ChatMessageItem refused = new()
        {
            MessageId = Guid.CreateVersion7(),
            RoomId = s_internal,
            RoomSeq = 2,
            SenderId = Guid.CreateVersion7(),
            SenderName = "Tôi",
            Body = "a.pdf",
            CreatedAtUtc = s_now,
            DeliveryState = MessageDeliveryState.Failed,
            IsRefusalTransient = true,
            FailureReason = MessageFailureReason.StorageFull,
        };
        _ = h.Session.Attachments.SendAttachmentMessageAsync(
            Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<PickedMediaFile>(), Arg.Any<string>(), Arg.Any<QuoteReplyPreview?>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(refused with { ClientMessageId = call.ArgAt<Guid>(1) }));
        await h.PickFileAsync("a.pdf").ConfigureAwait(true);
        await h.PickFileAsync("b.pdf").ConfigureAwait(true);

        await h.Vm.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(
            [MessageFailureReason.StorageFull, MessageFailureReason.StorageFull],
            h.Vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Select(m => m.Message).Where(m => m.DeliveryState == MessageDeliveryState.Failed).Select(m => m.FailureReason));
    });

    private static async Task RunAsync(Func<Harness, Task> body)
    {
        Harness harness = new();
        WorkspaceViewModel vm = harness.Vm;
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);
            await harness.OpenAsync(s_internal).ConfigureAwait(true);
            await body(harness).ConfigureAwait(true);
        }
    }

    // One internal channel and one Messenger conversation; every add waits for its gate.
    private sealed class Harness
    {
        private readonly FakeFilePickerService _picker = new();
        private readonly TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private PickedMediaFile? _pasted;
        private PickedMediaFile? _captured;

        public Harness()
        {
            this.InternalRoom = new ConversationRoomItem
            {
                RoomId = s_internal,
                Section = WorkspaceSection.InternalChat,
                Kind = ConversationKind.PublicChannel,
                Title = "Nhóm",
                LastSeq = 1,
                LastActivityAtUtc = s_now,
            };
            this.CustomerRoom = new ConversationRoomItem
            {
                RoomId = s_customer,
                Section = WorkspaceSection.Omnichannel,
                Kind = ConversationKind.ExternalCustomer,
                ExternalChannel = ChannelKind.FacebookPage,
                Title = "Lan",
                LastSeq = 1,
                LastActivityAtUtc = s_now,
            };

            this.Session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);
            this.SetRooms(this.InternalRoom, this.CustomerRoom);
            this.Presence = Substitute.For<IRoomPresenceSource>();
            _ = this.Session.Presence.Returns(this.Presence);
            _ = this.Session.Contacts.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(ContactsSnapshot.Empty));
            _ = this.Session.RoomPreferences.LeaveRoomAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
            ChatMessageItem sent = new() { MessageId = Guid.CreateVersion7(), RoomId = s_customer, RoomSeq = 2, SenderId = Guid.CreateVersion7(), SenderName = "Tôi", Body = "Xin chào", CreatedAtUtc = s_now };
            _ = this.Session.SendMessageAsync(
                Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<QuoteReplyPreview?>(), Arg.Any<bool>(),
                Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<bool>(), Arg.Any<IReadOnlyList<ChannelMentionWire>>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(sent));

            this.Vm = new WorkspaceViewModel(
                this.Session,
                new FakeSynchronousUIDispatcher(),
                new LocalizationService(),
                _picker,
                new FakeTimeProvider(s_now),
                clipboardMediaProvider: this.ReadClipboardAsync,
                captureScreenRequested: this.CaptureAsync);
        }

        public IWorkspaceSession Session { get; }

        public IRoomPresenceSource Presence { get; }

        public WorkspaceViewModel Vm { get; }

        public ConversationRoomItem InternalRoom { get; }

        public ConversationRoomItem CustomerRoom { get; }

        public IEnumerable<string> Tray => this.Vm.MessageComposer.Attachments.PendingAttachments.Select(a => a.FileName);

        public Task OpenAsync(Guid roomId) => this.Vm.SelectRoomAsync(roomId);

        public async Task PickFileAsync(string name)
        {
            _picker.NextFiles.Clear();
            _picker.NextFiles.Add(Media(name, "application/pdf"));
            await this.Vm.MessageComposer.Attachments.PickAndSendFileCommand.ExecuteAsync(null).ConfigureAwait(true);
        }

        public Task Start(Source source, string name, string contentType)
        {
            PickedMediaFile file = Media(name, contentType);
            _picker.Gate = _gate;
            _picker.NextFiles.Clear();
            _picker.NextFiles.Add(file);
            _picker.NextImages.Add(file);
            _picker.NextFolderZip = file;
            _pasted = file;
            _captured = file;
            return source switch
            {
                Source.Image => this.Vm.MessageComposer.Attachments.PickAndSendImageCommand.ExecuteAsync(null),
                Source.File => this.Vm.MessageComposer.Attachments.PickAndSendFileCommand.ExecuteAsync(null),
                Source.Folder => this.Vm.MessageComposer.Attachments.PickAndSendFolderCommand.ExecuteAsync(null),
                Source.Paste => this.Vm.MessageComposer.Attachments.TryPasteMediaFromClipboardAsync(),
                Source.Capture => this.Vm.MessageComposer.Attachments.SelectAndCaptureScreenCommand.ExecuteAsync(true),
                _ => throw new ArgumentOutOfRangeException(nameof(source)),
            };
        }

        public async Task FinishAsync(Task adding)
        {
            _gate.SetResult();
            await adding.ConfigureAwait(true);
        }

        public Task LeaveFromContactsAsync()
        {
            JoinedGroupContactItemViewModel group = Assert.Single(this.Vm.Contacts.Groups.JoinedGroups);
            return group.LeaveGroupCommand.ThenConfirmAsync(this.Vm.Room.RoomActions.Confirmation);
        }

        public void PushRooms(params ConversationRoomItem[] rooms)
        {
            this.SetRooms(rooms);
            this.Session.Contacts.ContactsChanged += Raise.Event<Action>();
        }

        private static PickedMediaFile Media(string name, string contentType)
            => new() { FileName = name, ContentType = contentType, Data = new byte[16], ImageWidth = 4, ImageHeight = 4 };

        private void SetRooms(params ConversationRoomItem[] rooms)
        {
            _ = this.Session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>(rooms));
            _ = this.Session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>(rooms));
        }

        private async Task<IReadOnlyList<PickedMediaFile>> ReadClipboardAsync()
        {
            await _gate.Task.ConfigureAwait(true);
            return [_pasted!];
        }

        private async Task CaptureAsync(bool includeWindow)
        {
            Func<ChatAttachmentPreview, PickedMediaFile?, bool> attach = this.Vm.MessageComposer.Attachments.PrepareScreenshotAttachment();
            await _gate.Task.ConfigureAwait(true);
            PickedMediaFile file = _captured!;
            _ = attach(
                ChatAttachmentPreview.Create(Guid.Empty, file.FileName, file.ContentType, file.Data.LongLength, file.Data, 4, 4),
                file);
        }
    }
}

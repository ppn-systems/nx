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
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Omnichannel.Messages;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase.Fakes;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.SharedMedia;
using Nx.UI.ViewModels.Workspace.Timeline;
using Xunit;

namespace Nx.UI.Tests.Rooms;

/// <summary>"Block sharing" client enforcement: hidden actions and the choke points that refuse on their own.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources; the view model is disposed via await using.")]
public sealed class SharingBlockedActionsTests
{
    private static readonly Guid s_roomA = Guid.Parse("01930000-0000-7000-8000-00000000c001");
    private static readonly Guid s_roomB = Guid.Parse("01930000-0000-7000-8000-00000000c002");
    private static readonly Guid s_me = Guid.Parse("01930000-0000-7000-8000-00000000c100");
    private static readonly Guid s_fileObject = Guid.Parse("01930000-0000-7000-8000-00000000c200");
    private static readonly DateTimeOffset s_now = new(2026, 12, 19, 13, 30, 0, TimeSpan.Zero);

    [Fact]
    public async Task MessageEntry_SharingBlocked_HidesShareCopyAndDownload()
    {
        Harness h = await Harness.CreateAsync(blocked: true).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            MessageEntryViewModel text = h.Entry(1);
            MessageEntryViewModel file = h.Entry(2);

            Assert.True(text.IsSharingBlocked);
            Assert.False(text.CanShare);
            Assert.False(text.HasCopyableText);
            Assert.False(file.HasDownloadAttachmentAction);
        }
    }

    [Fact]
    public async Task MessageEntry_NotBlocked_KeepsActions()
    {
        Harness h = await Harness.CreateAsync(blocked: false).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Assert.False(h.Entry(1).IsSharingBlocked);
            Assert.True(h.Entry(1).CanShare);
            Assert.True(h.Entry(1).HasCopyableText);
            Assert.True(h.Entry(2).HasDownloadAttachmentAction);
        }
    }

    [Fact]
    public async Task ForwardMessageToRooms_SourceRoomBlocked_SendsNothing()
    {
        Harness h = await Harness.CreateAsync(blocked: true).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Vm.MessageTimeline.ShareModal.Open(h.Message(1), [.. h.Rooms], []);
            h.Vm.MessageTimeline.ShareModal.FilteredTargets.First(t => t.RoomId == s_roomB).IsSelected = true;

            await h.Vm.MessageTimeline.ShareModal.ConfirmShareCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = h.Session.DidNotReceive().SendMessageAsync(
                Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<QuoteReplyPreview?>(), Arg.Any<bool>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<bool>(), Arg.Any<IReadOnlyList<ChannelMentionWire>>());
        }
    }

    [Fact]
    public async Task ForwardMessageToRooms_SourceRoomNotBlocked_SendsToTarget()
    {
        Harness h = await Harness.CreateAsync(blocked: false).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Vm.MessageTimeline.ShareModal.Open(h.Message(1), [.. h.Rooms], []);
            h.Vm.MessageTimeline.ShareModal.FilteredTargets.First(t => t.RoomId == s_roomB).IsSelected = true;

            await h.Vm.MessageTimeline.ShareModal.ConfirmShareCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = h.Session.Received(1).SendMessageAsync(
                s_roomB, Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<QuoteReplyPreview?>(), Arg.Any<bool>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<bool>(), Arg.Any<IReadOnlyList<ChannelMentionWire>>());
        }
    }

    [Fact]
    public async Task ForwardMessageToRooms_FileMessageSourceRoomBlocked_SendsNothing()
    {
        Harness h = await Harness.CreateAsync(blocked: true).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Vm.MessageTimeline.ShareModal.Open(h.Message(2), [.. h.Rooms], []);
            h.Vm.MessageTimeline.ShareModal.FilteredTargets.First(t => t.RoomId == s_roomB).IsSelected = true;

            await h.Vm.MessageTimeline.ShareModal.ConfirmShareCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = h.Session.DidNotReceive().SendMessageAsync(
                Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<QuoteReplyPreview?>(), Arg.Any<bool>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<bool>(), Arg.Any<IReadOnlyList<ChannelMentionWire>>());
            _ = h.Session.DidNotReceive().ForwardAttachmentMessageAsync(
                Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<ChatAttachmentPreview>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        }
    }

    [Fact]
    public async Task OpenShareModal_FileMessage_ActiveRoomBlocked_DoesNotOpen()
    {
        Harness h = await Harness.CreateAsync(blocked: true).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Entry(2).ShareCommand!.Execute(null);

            Assert.False(h.Vm.MessageTimeline.ShareModal.IsOpen);
        }
    }

    [Fact]
    public async Task SharedMediaEntry_CanForward_FollowsSharingBlocked()
    {
        Harness blocked = await Harness.CreateAsync(blocked: true).ConfigureAwait(true);
        await using (blocked.Vm.ConfigureAwait(true))
        {
            Assert.False(blocked.Vm.MessageTimeline.SharedMedia.Files.First().CanForward);
        }

        Harness open = await Harness.CreateAsync(blocked: false).ConfigureAwait(true);
        await using (open.Vm.ConfigureAwait(true))
        {
            Assert.True(open.Vm.MessageTimeline.SharedMedia.Files.First().CanForward);
        }
    }

    [Fact]
    public async Task OpenShareModal_ActiveRoomBlocked_DoesNotOpen()
    {
        Harness h = await Harness.CreateAsync(blocked: true).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Entry(1).ShareCommand!.Execute(null);

            Assert.False(h.Vm.MessageTimeline.ShareModal.IsOpen);
        }
    }

    [Fact]
    public async Task CopyMessageText_ActiveRoomBlocked_DoesNotWriteClipboard()
    {
        Harness h = await Harness.CreateAsync(blocked: true).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)h.Entry(1).CopyTextCommand!).ExecuteAsync(null).ConfigureAwait(true);

            Assert.Empty(h.ClipboardWrites);
        }
    }

    [Fact]
    public async Task CopyMessageText_ActiveRoomNotBlocked_WritesClipboard()
    {
        Harness h = await Harness.CreateAsync(blocked: false).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)h.Entry(1).CopyTextCommand!).ExecuteAsync(null).ConfigureAwait(true);

            _ = Assert.Single(h.ClipboardWrites);
        }
    }

    [Fact]
    public async Task DownloadAttachment_ActiveRoomBlocked_DoesNotSaveFile()
    {
        Harness h = await Harness.CreateAsync(blocked: true).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)h.Entry(2).DownloadAttachmentCommand!).ExecuteAsync(null).ConfigureAwait(true);
            await h.Vm.MessageTimeline.SharedMedia.Files.First().DownloadCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = h.FilePicker.DidNotReceive().SaveFileAsync(Arg.Any<string>(), Arg.Any<byte[]>(), Arg.Any<CancellationToken>());
            _ = h.FilePicker.DidNotReceive().SaveFileWithPathAsync(Arg.Any<string>(), Arg.Any<byte[]>(), Arg.Any<CancellationToken>());
            _ = h.Session.DidNotReceive().DownloadObjectBytesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
            Assert.False(h.Vm.MessageTimeline.SharedMedia.Files.First().CanDownload);
        }
    }

    [Fact]
    public async Task DownloadAttachment_ActiveRoomNotBlocked_SavesFile()
    {
        Harness h = await Harness.CreateAsync(blocked: false).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            await h.Vm.MessageTimeline.SharedMedia.Files.First().DownloadCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = h.FilePicker.Received(1).SaveFileAsync(Arg.Any<string>(), Arg.Any<byte[]>(), Arg.Any<CancellationToken>());
            Assert.True(h.Vm.MessageTimeline.SharedMedia.Files.First().CanDownload);
        }
    }

    [Fact]
    public async Task MessageEntry_CustomerRoomWithTheFlag_IsNotBlocked()
    {
        Harness h = await Harness.CreateAsync(blocked: true, WorkspaceSection.Omnichannel).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Assert.False(h.Entry(1).IsSharingBlocked);
            Assert.True(h.Entry(1).HasCopyableText);
        }
    }

    [Fact]
    public async Task PhotoViewer_RoomBlocked_SaveCopyShareDoNothing()
    {
        Harness h = await Harness.CreateAsync(blocked: true).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Vm.MessageTimeline.OpenPhotoViewer(h.Message(3).MessageId);
            Assert.True(h.Vm.MessageTimeline.PhotoViewer.IsOpen);
            Assert.True(h.Vm.MessageTimeline.PhotoViewer.IsSharingBlocked);

            await h.Vm.MessageTimeline.PhotoViewer.SaveImageCommand.ExecuteAsync(null).ConfigureAwait(true);
            await h.Vm.MessageTimeline.PhotoViewer.CopyImageCommand.ExecuteAsync(null).ConfigureAwait(true);
            h.Vm.MessageTimeline.PhotoViewer.SharePhotoCommand.Execute(null);

            _ = h.FilePicker.DidNotReceive().SaveFileAsync(Arg.Any<string>(), Arg.Any<byte[]>(), Arg.Any<CancellationToken>());
            Assert.Empty(h.ImageWrites);
            Assert.False(h.Vm.MessageTimeline.ShareModal.IsOpen);
        }
    }

    [Fact]
    public async Task PhotoViewer_RoomNotBlocked_SaveAndCopyWork()
    {
        Harness h = await Harness.CreateAsync(blocked: false).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Vm.MessageTimeline.OpenPhotoViewer(h.Message(3).MessageId);
            Assert.False(h.Vm.MessageTimeline.PhotoViewer.IsSharingBlocked);

            await h.Vm.MessageTimeline.PhotoViewer.SaveImageCommand.ExecuteAsync(null).ConfigureAwait(true);
            await h.Vm.MessageTimeline.PhotoViewer.CopyImageCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = h.FilePicker.Received(1).SaveFileAsync(Arg.Any<string>(), Arg.Any<byte[]>(), Arg.Any<CancellationToken>());
            _ = Assert.Single(h.ImageWrites);
        }
    }

    [Fact]
    public async Task PreferencesPush_FlagToggledForActiveRoom_FlipsProtectionAndActionsBothWays()
    {
        Harness h = await Harness.CreateAsync(blocked: false).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            List<string> changed = [];
            h.Vm.Room.PropertyChanged += (_, e) => changed.Add(e.PropertyName ?? string.Empty);
            Assert.False(h.Vm.Room.IsActiveRoomSharingBlocked);
            Assert.True(h.Entry(1).CanShare);

            IReadOnlyList<ConversationRoomItem> pushTrue = [h.Rooms[0] with { IsSharingBlocked = true }];
            h.Session.RoomPreferencesChanged += Raise.Event<Action<IReadOnlyList<ConversationRoomItem>>>(pushTrue);

            Assert.True(h.Vm.Room.IsActiveRoomSharingBlocked);
            Assert.Contains(nameof(ActiveRoomViewModel.IsActiveRoomSharingBlocked), changed);
            Assert.False(h.Entry(1).CanShare);
            Assert.False(h.Entry(1).HasCopyableText);
            Assert.False(h.Entry(2).HasDownloadAttachmentAction);

            IReadOnlyList<ConversationRoomItem> pushFalse = [h.Rooms[0] with { IsSharingBlocked = false }];
            h.Session.RoomPreferencesChanged += Raise.Event<Action<IReadOnlyList<ConversationRoomItem>>>(pushFalse);

            Assert.False(h.Vm.Room.IsActiveRoomSharingBlocked);
            Assert.True(h.Entry(1).CanShare);
            Assert.True(h.Entry(1).HasCopyableText);
            Assert.True(h.Entry(2).HasDownloadAttachmentAction);
        }
    }

    [Fact]
    public async Task SharedMediaCanDownload_FlagFlipsLive_RaisesChangeAndUpdatesValue()
    {
        Harness h = await Harness.CreateAsync(blocked: false).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            SharedMediaEntryViewModel file = h.Vm.MessageTimeline.SharedMedia.Files.First();
            List<string> raised = [];
            file.PropertyChanged += (_, e) => raised.Add(e.PropertyName ?? string.Empty);
            Assert.True(file.CanDownload);

            IReadOnlyList<ConversationRoomItem> block = [h.Rooms[0] with { IsSharingBlocked = true }];
            h.Session.RoomPreferencesChanged += Raise.Event<Action<IReadOnlyList<ConversationRoomItem>>>(block);

            Assert.False(file.CanDownload);
            Assert.Contains(nameof(SharedMediaEntryViewModel.CanDownload), raised);

            raised.Clear();
            IReadOnlyList<ConversationRoomItem> unblock = [h.Rooms[0] with { IsSharingBlocked = false }];
            h.Session.RoomPreferencesChanged += Raise.Event<Action<IReadOnlyList<ConversationRoomItem>>>(unblock);

            Assert.True(file.CanDownload);
            Assert.Contains(nameof(SharedMediaEntryViewModel.CanDownload), raised);
        }
    }

    [Fact]
    public async Task IsActiveRoomSharingBlocked_InternalBlockedRoom_IsTrue()
    {
        Harness h = await Harness.CreateAsync(blocked: true).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Assert.True(h.Vm.Room.IsActiveRoomSharingBlocked);
        }
    }

    [Fact]
    public async Task IsActiveRoomSharingBlocked_OmnichannelRoom_IsFalse()
    {
        Harness h = await Harness.CreateAsync(blocked: true, section: WorkspaceSection.Omnichannel).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Assert.True(h.Vm.Room.IsOmnichannelRoom);
            Assert.False(h.Vm.Room.IsActiveRoomSharingBlocked);
            Assert.False(h.Entry(1).IsSharingBlocked);
        }
    }

    [Fact]
    public async Task IsActiveRoomSharingBlocked_CompactLayoutOnConversationList_IsFalse()
    {
        Harness h = await Harness.CreateAsync(blocked: true).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Vm.SetCompactLayout(true);
            h.Vm.Navigation.IsMobileConversationOpen = false;
            Assert.False(h.Vm.Room.IsActiveRoomSharingBlocked);

            h.Vm.Navigation.IsMobileConversationOpen = true;
            Assert.True(h.Vm.Room.IsActiveRoomSharingBlocked);
        }
    }

    [Fact]
    public async Task SharingBlockedBannerText_AddsLimitationUnlessEnforced()
    {
        Harness h = await Harness.CreateAsync(blocked: true).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            LocalizationService loc = h.Loc;
            h.Vm.Room.ContentProtection = ContentProtectionLevel.Enforced;
            Assert.Equal(loc.SharingBlockedBanner, h.Vm.Room.SharingBlockedBannerText);

            h.Vm.Room.ContentProtection = ContentProtectionLevel.Partial;
            Assert.Equal(loc.SharingBlockedBanner + " " + loc.SharingBlockedBannerPartial, h.Vm.Room.SharingBlockedBannerText);
        }
    }

    private static ChatMessageItem Msg(long seq, Guid room, string body, ChatAttachmentPreview? attachment = null)
        => new()
        {
            MessageId = Guid.Parse(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"01930000-0000-7000-8000-0000000d{seq:x4}")),
            RoomId = room,
            RoomSeq = seq,
            SenderId = s_me,
            SenderName = "Tôi",
            IsMine = true,
            Body = body,
            CreatedAtUtc = s_now.AddMinutes(seq),
            Attachment = attachment,
        };

    private sealed class Harness
    {
        private Harness(IWorkspaceSession session, WorkspaceViewModel vm, LocalizationService loc, IFilePickerService filePicker, List<ConversationRoomItem> rooms, List<string> clipboard, List<byte[]> images)
        {
            this.Session = session;
            this.Vm = vm;
            this.Loc = loc;
            this.FilePicker = filePicker;
            this.Rooms = rooms;
            this.ClipboardWrites = clipboard;
            this.ImageWrites = images;
        }

        public IWorkspaceSession Session { get; }

        public WorkspaceViewModel Vm { get; }

        public LocalizationService Loc { get; }

        public IFilePickerService FilePicker { get; }

        public List<ConversationRoomItem> Rooms { get; }

        public List<string> ClipboardWrites { get; }

        public List<byte[]> ImageWrites { get; }

        public ChatMessageItem Message(long seq) => this.Vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Count() >= 0
            ? Msg(seq, s_roomA, string.Empty) with { MessageId = this.Entry(seq).MessageId, RoomId = s_roomA, Body = this.Entry(seq).Model.Content.ShownBody, Attachment = this.AttachmentOf(seq) }
            : throw new InvalidOperationException();

        public MessageEntryViewModel Entry(long seq)
        {
            Guid id = Msg(seq, s_roomA, string.Empty).MessageId;
            return this.Vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single(m => m.MessageId == id);
        }

        private ChatAttachmentPreview? AttachmentOf(long seq) => seq switch
        {
            2 => FileAttachment(),
            3 => ImageAttachment(),
            _ => null,
        };

        private static ChatAttachmentPreview FileAttachment() => new()
        {
            ObjectId = s_fileObject,
            FileName = "report.pdf",
            FileSizeLabel = "1 KB",
            PreviewTitle = "report.pdf",
            PreviewSummary = "pdf",
            IsImage = false,
        };

        private static ChatAttachmentPreview ImageAttachment() => new()
        {
            ObjectId = Guid.Parse("01930000-0000-7000-8000-00000000c201"),
            FileName = "photo.png",
            FileSizeLabel = "2 KB",
            PreviewTitle = "photo.png",
            PreviewSummary = "png",
            IsImage = true,
            ImageBytes = [1, 2, 3, 4],
        };

        public static async Task<Harness> CreateAsync(bool blocked, WorkspaceSection section = WorkspaceSection.InternalChat)
        {
            IWorkspaceSession session = Substitute.For<IWorkspaceSession>();
            _ = session.Account.Returns(new ServerAccountDescriptor
            {
                ScopeKey = "0123456789abcdef",
                Server = new PinnedServerEndpoint
                {
                    HostKey = "chat.example.test:443",
                    WebSocketUrl = "wss://chat.example.test/ws/",
                    ServerPublicKeyHex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
                },
                OrganizationId = Guid.Parse("01930000-0000-7000-8000-000000000001"),
                OrganizationName = "Organization",
                OrganizationSlug = "organization",
                MemberId = s_me,
                DisplayName = "Tôi",
            });
            List<ChatMessageItem> messages =
            [
                Msg(1, s_roomA, "xin chào"),
                Msg(2, s_roomA, "report.pdf", FileAttachment()),
                Msg(3, s_roomA, "photo.png", ImageAttachment()),
            ];
            List<ConversationRoomItem> rooms =
            [
                new ConversationRoomItem
                {
                    RoomId = s_roomA,
                    Section = section,
                    Kind = ConversationKind.PublicChannel,
                    Title = "kênh A",
                    MyRole = RoomMemberRole.Owner,
                    LastSeq = 3,
                    LastReadSeq = 3,
                    LastActivityAtUtc = s_now.AddMinutes(10),
                    IsSharingBlocked = blocked,
                },
                new ConversationRoomItem
                {
                    RoomId = s_roomB,
                    Section = WorkspaceSection.InternalChat,
                    Kind = ConversationKind.PublicChannel,
                    Title = "kênh B",
                    MyRole = RoomMemberRole.Owner,
                    LastActivityAtUtc = s_now,
                },
            ];
            _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([]));
            _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>(rooms));
            _ = session.LoadMessagesAsync(s_roomA, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>(messages));
            _ = session.LoadMessagesAsync(s_roomB, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([]));
            _ = session.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(ContactsSnapshot.Empty));
            _ = session.DownloadObjectBytesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<byte[]?>([9, 9, 9]));
            _ = session.SendMessageAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<QuoteReplyPreview?>(), Arg.Any<bool>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<bool>(), Arg.Any<IReadOnlyList<ChannelMentionWire>>())
                .Returns(call => Task.FromResult(Msg(99, call.ArgAt<Guid>(0), call.ArgAt<string>(2))));
            _ = session.ForwardAttachmentMessageAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<ChatAttachmentPreview>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(call => Task.FromResult(Msg(98, call.ArgAt<Guid>(0), call.ArgAt<string>(3), call.ArgAt<ChatAttachmentPreview>(2))));
            IFilePickerService filePicker = Substitute.For<IFilePickerService>();
            _ = filePicker.SaveFileAsync(Arg.Any<string>(), Arg.Any<byte[]>(), Arg.Any<CancellationToken>()).Returns(true);
            _ = filePicker.SaveFileWithPathAsync(Arg.Any<string>(), Arg.Any<byte[]>(), Arg.Any<CancellationToken>()).Returns("/tmp/x");
            List<string> clipboard = [];
            List<byte[]> images = [];
            LocalizationService loc = new();
            WorkspaceViewModel vm = new(
                session,
                new SynchronousUIDispatcher(),
                loc,
                filePicker,
                new FakeTimeProvider(s_now),
                clipboardTextWriter: text =>
                {
                    clipboard.Add(text);
                    return Task.CompletedTask;
                },
                clipboardImageWriter: bytes =>
                {
                    images.Add(bytes);
                    return Task.CompletedTask;
                });
            await vm.InitializeAsync().ConfigureAwait(true);
            await vm.SelectRoomAsync(s_roomA).ConfigureAwait(true);
            vm.MessageTimeline.UpdateScrollAtBottom(false);
            return new Harness(session, vm, loc, filePicker, rooms, clipboard, images);
        }
    }
}

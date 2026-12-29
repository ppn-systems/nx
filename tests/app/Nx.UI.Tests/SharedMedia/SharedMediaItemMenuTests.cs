// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.SharedMedia;
using Xunit;

namespace Nx.UI.Tests.SharedMedia;

/// <summary>Behaviour of the shared-media item context-menu flags and command routing.</summary>
public sealed class SharedMediaItemMenuTests
{
    private static readonly Guid s_roomId = Guid.Parse("01930000-0000-7000-8000-00000000f0ff");
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_showcaseRoom = Guid.Parse("01930000-0000-7000-8000-000000001001");

    private sealed class Recorder
    {
        public List<string> Texts { get; } = [];

        public List<Guid> Images { get; } = [];

        public List<Guid> Forwards { get; } = [];

        public List<(Guid MessageId, Guid ObjectId, string FileName, byte[]? Bytes)> Saves { get; } = [];

        public List<Guid> Deletes { get; } = [];

        public List<Guid> Jumps { get; } = [];

        public List<string> Opened { get; } = [];

        public List<(Guid ObjectId, string FileName)> Downloads { get; } = [];

        public bool Blocked { get; set; }

        public SharedMediaItemActions Actions(bool withClipboard = true)
            => new(
                new LocalizationService(),
                copyText: withClipboard ? (t => { this.Texts.Add(t); return Task.CompletedTask; }) : null,
                copyImage: withClipboard ? (id => { this.Images.Add(id); return Task.CompletedTask; }) : null,
                forward: this.Forwards.Add,
                saveToDevice: (m, o, f, b) => { this.Saves.Add((m, o, f, b)); return Task.CompletedTask; },
                deleteForMe: this.Deletes.Add);

        public SharedMediaEntryViewModel Entry(string name, SharedMediaKind kind, bool isLink = false, SharedMediaItemActions? actions = null, bool useActions = true)
            => new(
                new SharedMediaEntryContent
                {
                    MessageId = Guid.NewGuid(),
                    ObjectId = isLink ? Guid.Empty : Guid.NewGuid(),
                    FileName = name,
                    SizeLabel = "1 KB",
                    SenderName = "Lan",
                    TimestampText = "now",
                    IsImage = kind == SharedMediaKind.Image,
                    ThumbnailBytes = kind == SharedMediaKind.Image ? [1, 2, 3] : null,
                    Kind = kind,
                    IsLink = isLink,
                },
                new SharedMediaRowActions
                {
                    JumpToMessage = this.Jumps.Add,
                    Download = (o, f) => { this.Downloads.Add((o, f)); return Task.FromResult(true); },
                    OpenExternalLink = this.Opened.Add,
                    IsSharingBlocked = () => this.Blocked,
                    Items = useActions ? (actions ?? this.Actions()) : null,
                });
    }

    [Fact]
    public void OpeningALink_LeavesTheApp_OnlyForALinkRow()
    {
        Recorder r = new();
        SharedMediaEntryViewModel link = r.Entry("https://x.vn", SharedMediaKind.Other, isLink: true);
        SharedMediaEntryViewModel file = r.Entry("www.x.pdf", SharedMediaKind.Pdf);

        link.OpenExternalLinkCommand.Execute(null);
        file.OpenExternalLinkCommand.Execute(null);

        Assert.Equal(["https://x.vn"], r.Opened);
        Assert.Equal([file.MessageId], r.Jumps);
    }

    [Fact]
    public async Task RowsThatExist_RefuseCopyForwardSaveAndDownload_OnceSharingIsBlocked()
    {
        Recorder r = new();
        SharedMediaEntryViewModel[] entries =
        [
            r.Entry("a.png", SharedMediaKind.Image),
            r.Entry("a.pdf", SharedMediaKind.Pdf),
            r.Entry("https://x.vn", SharedMediaKind.Other, isLink: true),
        ];

        r.Blocked = true;
        foreach (SharedMediaEntryViewModel e in entries)
        {
            await e.CopyCommand.ExecuteAsync(null).ConfigureAwait(true);
            e.ForwardCommand.Execute(null);
            await e.SaveToDeviceCommand.ExecuteAsync(null).ConfigureAwait(true);
            await e.DownloadCommand.ExecuteAsync(null).ConfigureAwait(true);
        }

        Assert.Empty(r.Texts);
        Assert.Empty(r.Images);
        Assert.Empty(r.Forwards);
        Assert.Empty(r.Saves);
        Assert.Empty(r.Downloads);
    }

    [Fact]
    public void Flags_NotBlocked_ByKind()
    {
        Recorder r = new();
        SharedMediaEntryViewModel image = r.Entry("a.png", SharedMediaKind.Image);
        SharedMediaEntryViewModel file = r.Entry("a.pdf", SharedMediaKind.Pdf);
        SharedMediaEntryViewModel video = r.Entry("a.mp4", SharedMediaKind.Video);
        SharedMediaEntryViewModel link = r.Entry("https://x.vn", SharedMediaKind.Other, isLink: true);

        Assert.True(image.CanCopy && image.CanForward && image.CanSaveToDevice && image.CanDownloadAttachment && image.CanJumpToMessage && image.CanDeleteForMe);
        foreach (SharedMediaEntryViewModel e in new[] { file, video })
        {
            Assert.False(e.CanCopy);
            Assert.True(e.CanForward && e.CanSaveToDevice && e.CanDownloadAttachment && e.CanJumpToMessage && e.CanDeleteForMe);
        }

        Assert.True(link.CanCopy && link.CanForward && link.CanJumpToMessage && link.CanDeleteForMe);
        Assert.False(link.CanSaveToDevice);
        Assert.False(link.CanDownloadAttachment);
    }

    [Fact]
    public void Flags_Blocked_HideCopyForwardSaveDownload_KeepJumpAndDelete()
    {
        Recorder r = new() { Blocked = true };
        SharedMediaEntryViewModel[] entries =
        [
            r.Entry("a.png", SharedMediaKind.Image),
            r.Entry("a.pdf", SharedMediaKind.Pdf),
            r.Entry("https://x.vn", SharedMediaKind.Other, isLink: true),
        ];

        foreach (SharedMediaEntryViewModel e in entries)
        {
            Assert.False(e.CanCopy);
            Assert.False(e.CanForward);
            Assert.False(e.CanSaveToDevice);
            Assert.False(e.CanDownloadAttachment);
            Assert.True(e.CanJumpToMessage);
            Assert.True(e.CanDeleteForMe);
        }
    }

    [Fact]
    public async Task Flags_NullActions_HideEverythingHostBound()
    {
        Recorder r = new();
        SharedMediaEntryViewModel[] entries =
        [
            r.Entry("a.png", SharedMediaKind.Image, useActions: false),
            r.Entry("https://x.vn", SharedMediaKind.Other, isLink: true, useActions: false),
        ];

        foreach (SharedMediaEntryViewModel e in entries)
        {
            Assert.False(e.CanCopy);
            Assert.False(e.CanForward);
            Assert.False(e.CanSaveToDevice);
            Assert.False(e.CanDeleteForMe);
            Assert.Null(e.L);
            await e.CopyCommand.ExecuteAsync(null);
            e.ForwardCommand.Execute(null);
            await e.SaveToDeviceCommand.ExecuteAsync(null);
            e.DeleteForMeCommand.Execute(null);
        }

        SharedMediaItemActions noClipboard = r.Actions(withClipboard: false);
        SharedMediaEntryViewModel image = r.Entry("a.png", SharedMediaKind.Image, actions: noClipboard);
        SharedMediaEntryViewModel link = r.Entry("https://x.vn", SharedMediaKind.Other, isLink: true, actions: noClipboard);
        Assert.False(image.CanCopy);
        Assert.False(link.CanCopy);
        Assert.True(image.CanForward);
    }

    [Fact]
    public void NotifySharingBlockedChanged_RaisesAllFlagNotifications()
    {
        Recorder r = new();
        SharedMediaEntryViewModel e = r.Entry("a.png", SharedMediaKind.Image);
        List<string?> raised = [];
        e.PropertyChanged += (_, a) => raised.Add(a.PropertyName);

        r.Blocked = true;
        e.NotifySharingBlockedChanged();

        foreach (string name in new[] { "CanDownload", "CanCopy", "CanForward", "CanSaveToDevice", "CanDownloadAttachment" })
        {
            Assert.Contains(name, raised);
        }

        Assert.False(e.CanCopy);
    }

    [Fact]
    public void RoomSharedMedia_NotifySharingBlockedChanged_FlipsCanCopyOnEveryList()
    {
        bool blocked = false;
        Recorder r = new();
        List<ChatMessageItem> messages =
        [
            Msg(1, "xem https://tai-lieu.vn/a", null),
            Msg(2, string.Empty, new ChatAttachmentPreview { ObjectId = Guid.NewGuid(), FileName = "a.png", ContentType = "image/png", IsImage = true, ImageBytes = [1], FileSizeLabel = "1 KB", PreviewTitle = "a.png", PreviewSummary = string.Empty }),
            Msg(3, string.Empty, new ChatAttachmentPreview { ObjectId = Guid.NewGuid(), FileName = "a.pdf", ContentType = "application/pdf", IsImage = false, FileSizeLabel = "1 KB", PreviewTitle = "a.pdf", PreviewSummary = string.Empty }),
        ];

        RoomSharedMediaViewModel vm = new(
            new LocalizationService(),
            new FakeTimeProvider(s_now),
            id => id == s_roomId ? messages : null,
            r.Jumps.Add,
            (o, f) => Task.FromResult(true),
            _ => { },
            _ => { },
            () => blocked,
            r.Actions());
        vm.Rebuild(s_roomId);

        List<SharedMediaEntryViewModel> photos = [.. vm.PhotosVideos];
        List<SharedMediaEntryViewModel> links = [.. vm.Links];
        _ = Assert.Single(photos);
        _ = Assert.Single(links);
        _ = Assert.Single(vm.Files);
        Assert.True(links[0].IsLink);
        Assert.True(photos[0].CanCopy);
        Assert.True(links[0].CanCopy);
        Assert.True(vm.Files[0].CanForward);

        int raised = 0;
        photos[0].PropertyChanged += (_, a) => raised += a.PropertyName == "CanCopy" ? 1 : 0;
        blocked = true;
        vm.NotifySharingBlockedChanged();

        Assert.Equal(1, raised);
        Assert.False(photos[0].CanCopy);
        Assert.False(links[0].CanCopy);
        Assert.False(vm.Files[0].CanForward);
        Assert.False(vm.Files[0].CanDownloadAttachment);
    }

    [Fact]
    public async Task Commands_RouteToTheMatchingDelegate_WithTheRightArguments()
    {
        Recorder r = new();
        SharedMediaEntryViewModel link = r.Entry("https://x.vn", SharedMediaKind.Other, isLink: true);
        SharedMediaEntryViewModel image = r.Entry("a.png", SharedMediaKind.Image);
        SharedMediaEntryViewModel file = r.Entry("a.pdf", SharedMediaKind.Pdf);

        await link.CopyCommand.ExecuteAsync(null);
        await image.CopyCommand.ExecuteAsync(null);
        Assert.Equal(["https://x.vn"], r.Texts);
        Assert.Equal([image.MessageId], r.Images);

        file.ForwardCommand.Execute(null);
        Assert.Equal([file.MessageId], r.Forwards);

        await image.SaveToDeviceCommand.ExecuteAsync(null);
        await file.SaveToDeviceCommand.ExecuteAsync(null);
        Assert.Equal((image.MessageId, image.ObjectId, "a.png", image.ThumbnailBytes), r.Saves[0]);
        Assert.Equal((file.MessageId, file.ObjectId, "a.pdf", null), r.Saves[1]);

        file.DeleteForMeCommand.Execute(null);
        Assert.Equal([file.MessageId], r.Deletes);

        file.JumpToMessageCommand.Execute(null);
        Assert.Equal([file.MessageId], r.Jumps);
        await file.DownloadCommand.ExecuteAsync(null);
        Assert.Equal([(file.ObjectId, "a.pdf")], r.Downloads);
    }

    [Fact]
    public async Task BlockedCommands_DoNotInvokeDelegates()
    {
        Recorder r = new() { Blocked = true };
        SharedMediaEntryViewModel image = r.Entry("a.png", SharedMediaKind.Image);
        SharedMediaEntryViewModel link = r.Entry("https://x.vn", SharedMediaKind.Other, isLink: true);

        await image.CopyCommand.ExecuteAsync(null);
        await link.CopyCommand.ExecuteAsync(null);
        image.ForwardCommand.Execute(null);
        await image.SaveToDeviceCommand.ExecuteAsync(null);
        await image.DownloadCommand.ExecuteAsync(null);

        Assert.Empty(r.Downloads);
        Assert.Empty(r.Texts);
        Assert.Empty(r.Images);
        Assert.Empty(r.Forwards);
        Assert.Empty(r.Saves);
    }

    private static ChatMessageItem Msg(int seq, string body, ChatAttachmentPreview? att)
        => new()
        {
            MessageId = Guid.NewGuid(),
            RoomId = s_roomId,
            RoomSeq = seq,
            SenderId = Guid.NewGuid(),
            SenderName = "Lan",
            Body = body,
            Attachment = att,
            CreatedAtUtc = s_now.AddMinutes(-seq),
        };

    private sealed class Host : IAsyncDisposable
    {
        private readonly ShowcaseWorkspaceSession _session;

        private Host(ShowcaseWorkspaceSession session, WorkspaceViewModel vm, InMemoryFilePickerService picker, List<string> texts, List<byte[]> images)
        {
            _session = session;
            this.Vm = vm;
            this.PickerSource = picker;
            this.TextsSource = texts;
            this.ImagesSource = images;
        }

        public WorkspaceViewModel Vm { get; }

        public List<string> TextsSource { get; }

        public List<byte[]> ImagesSource { get; }

        public InMemoryFilePickerService PickerSource { get; }

        public static async Task<Host> CreateAsync()
        {
            FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 20, 3, 0, 0, TimeSpan.Zero));
#pragma warning disable CA2000 // ownership moves to the returned Host, which disposes both.
            ShowcaseWorkspaceSession session = new(time);
            List<string> texts = [];
            List<byte[]> images = [];
            InMemoryFilePickerService picker = new();
            WorkspaceViewModel vm = new(
                session,
                new SynchronousUIDispatcher(),
                new LocalizationService(),
                picker,
                time,
                clipboardTextWriter: t => { texts.Add(t); return Task.CompletedTask; },
                clipboardImageWriter: b => { images.Add(b); return Task.CompletedTask; });
            await vm.InitializeAsync().ConfigureAwait(true);
            await vm.SelectRoomAsync(s_showcaseRoom).ConfigureAwait(true);
            return new Host(session, vm, picker, texts, images);
#pragma warning restore CA2000
        }

        public async ValueTask DisposeAsync()
        {
            await this.Vm.DisposeAsync().ConfigureAwait(true);
            await _session.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task DeleteForMe_RemovesTheFileFromSharedMediaAndTimeline()
    {
        Host h = await Host.CreateAsync();
        await using (h.ConfigureAwait(true))
        {
            SharedMediaEntryViewModel pdf = h.Vm.MessageTimeline.SharedMedia.Files.Single(f => f.FileName == "Ke_Hoach_Trien_Khai_Dot_2.pdf");
            pdf.DeleteForMeCommand.Execute(null);
            Assert.DoesNotContain(h.Vm.MessageTimeline.SharedMedia.Files, f => f.MessageId == pdf.MessageId);
        }
    }

    [Fact]
    public async Task Forward_OpensTheShareModal_UnlessBlocked()
    {
        Host h = await Host.CreateAsync();
        await using (h.ConfigureAwait(true))
        {
            SharedMediaEntryViewModel pdf = h.Vm.MessageTimeline.SharedMedia.Files[0];
            pdf.ForwardCommand.Execute(null);
            Assert.True(h.Vm.MessageTimeline.ShareModal.IsOpen);
            h.Vm.MessageTimeline.ShareModal.CloseCommand.Execute(null);
            Assert.False(h.Vm.MessageTimeline.ShareModal.IsOpen);

            h.Vm.Room.CanManageActiveRoom = true;
            await h.Vm.Room.RoomActions.SharingBlocked.ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.True(h.Vm.Room.IsActiveRoomSharingBlocked);
            pdf.ForwardCommand.Execute(null);
            Assert.False(h.Vm.MessageTimeline.ShareModal.IsOpen);
        }
    }

    [Fact]
    public async Task CopyLink_WritesTheUrl_ToTheClipboardWriter()
    {
        Host h = await Host.CreateAsync();
        await using (h.ConfigureAwait(true))
        {
            SharedMediaEntryViewModel link = h.Vm.MessageTimeline.SharedMedia.Links.Single(l => l.FileName == "https://tai-lieu.ppnsystems.vn/tien-do-thang");
            await link.CopyCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.Equal(["https://tai-lieu.ppnsystems.vn/tien-do-thang"], h.TextsSource);
        }
    }

    [Fact]
    public async Task CopyImage_WritesNonEmptyBytes_ToTheImageWriter()
    {
        Host h = await Host.CreateAsync();
        await using (h.ConfigureAwait(true))
        {
            SharedMediaEntryViewModel image = h.Vm.MessageTimeline.SharedMedia.PhotosVideos.First(p => p.Kind == SharedMediaKind.Image);
            await image.CopyCommand.ExecuteAsync(null).ConfigureAwait(true);
            _ = Assert.Single(h.ImagesSource);
            Assert.NotEmpty(h.ImagesSource[0]);
        }
    }

    [Fact]
    public async Task SaveToDevice_UsesTheFilePickerSaveToDownloads()
    {
        Host h = await Host.CreateAsync();
        await using (h.ConfigureAwait(true))
        {
            // The seeded PDF has no stored object, so send a real file whose row has bytes to save.
            h.PickerSource.NextFiles.Add(new PickedMediaFile { FileName = "gui-di.pdf", ContentType = "application/pdf", Data = new byte[256] });
            await h.Vm.MessageComposer.Attachments.PickAndSendFileCommand.ExecuteAsync(null).ConfigureAwait(true);
            await h.Vm.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);
            h.Vm.MessageTimeline.SharedMedia.Rebuild(s_showcaseRoom);
            SharedMediaEntryViewModel pdf = h.Vm.MessageTimeline.SharedMedia.Files.Single(f => f.FileName == "gui-di.pdf");

            await pdf.SaveToDeviceCommand.ExecuteAsync(null).ConfigureAwait(true);

            string saved = Assert.Single(h.PickerSource.SavedToDownloads);
            Assert.EndsWith(pdf.FileName, saved, StringComparison.Ordinal);
            Assert.Equal(saved, Assert.Single(h.PickerSource.RevealedFiles));
        }
    }

    [Fact]
    public async Task BlockedRoom_CopyForwardSave_AreNoOps()
    {
        Host h = await Host.CreateAsync();
        await using (h.ConfigureAwait(true))
        {
            SharedMediaEntryViewModel pdf = h.Vm.MessageTimeline.SharedMedia.Files[0];
            SharedMediaEntryViewModel link = h.Vm.MessageTimeline.SharedMedia.Links[0];
            SharedMediaEntryViewModel image = h.Vm.MessageTimeline.SharedMedia.PhotosVideos.First(p => p.Kind == SharedMediaKind.Image);
            h.Vm.Room.CanManageActiveRoom = true;
            await h.Vm.Room.RoomActions.SharingBlocked.ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.True(h.Vm.Room.IsActiveRoomSharingBlocked);

            await link.CopyCommand.ExecuteAsync(null).ConfigureAwait(true);
            await image.CopyCommand.ExecuteAsync(null).ConfigureAwait(true);
            pdf.ForwardCommand.Execute(null);
            await pdf.SaveToDeviceCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Empty(h.TextsSource);
            Assert.Empty(h.ImagesSource);
            Assert.False(h.Vm.MessageTimeline.ShareModal.IsOpen);
            Assert.Empty(h.PickerSource.RevealedFiles);
        }
    }
}

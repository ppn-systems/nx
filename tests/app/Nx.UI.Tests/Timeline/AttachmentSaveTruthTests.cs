// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Contracts.Chat.Rooms;
using Nx.Shell.Platform;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase.Fakes;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.SharedMedia;
using Nx.UI.ViewModels.Workspace.Timeline;
using Xunit;

namespace Nx.UI.Tests.Timeline;

/// <summary>A file is written only from the real bytes of an attachment, and every failure is told.</summary>
public sealed partial class AttachmentSaveTruthTests
{
    private const long Size = 5;

    private static readonly DateTimeOffset s_now = new(2026, 12, 20, 3, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000a464");
    private static readonly Guid s_me = Guid.Parse("01930000-0000-7000-8000-00000000b464");
    private static readonly byte[] s_real = [1, 2, 3, 4, 5];

    public enum Download
    {
        Null,
        Empty,
        Throws,
    }

    public enum FileAction
    {
        Save,
        Open,
        Reveal,
        SharedMediaDownload,
        SharedMediaSaveToDevice,
    }

    public enum SharingAction
    {
        Save,
        Open,
        Reveal,
        SaveToDevice,
        Download,
        ViewerSave,
        ViewerCopy,
    }

    public static TheoryData<Download, FileAction> FailedDownloads()
    {
        TheoryData<Download, FileAction> data = [];
        foreach (Download download in Enum.GetValues<Download>())
        {
            foreach (FileAction action in Enum.GetValues<FileAction>())
            {
                data.Add(download, action);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(FailedDownloads))]
    public async Task FailedDownload_WritesAndRemembersNothing_AndSaysWhy(Download download, FileAction action)
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Downloads(download);

            await h.RunAsync(action).ConfigureAwait(true);

            h.AssertNothingWritten();
            string expected = download == Download.Throws ? h.Loc.AttachmentNoConnectionNotice : h.Loc.AttachmentUnavailableNotice;
            Assert.Equal(expected, h.Vm.ActionBanner.Text);
        }
    }

    [Theory]
    [InlineData(Download.Null)]
    [InlineData(Download.Empty)]
    [InlineData(Download.Throws)]
    public async Task FailedDownload_InThePhotoViewer_IsToldInsideTheViewer(Download download)
    {
        // Failing from the start: otherwise the timeline has already loaded the picture, which the viewer then has.
        Harness h = await Harness.CreateAsync(failing: download).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Vm.MessageTimeline.OpenPhotoViewer(h.PhotoMessageId);
            PhotoViewerViewModel viewer = h.Vm.MessageTimeline.PhotoViewer;
            string expected = download == Download.Throws ? h.Loc.AttachmentNoConnectionNotice : h.Loc.AttachmentUnavailableNotice;

            await viewer.SaveImageCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.Equal(expected, viewer.Notice.Text);

            viewer.Notice.DismissCommand.Execute(null);
            await viewer.CopyImageCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.Equal(expected, viewer.Notice.Text);

            h.AssertNothingWritten();
            Assert.Empty(h.Copied);
        }
    }

    [Fact]
    public async Task RememberedFileThatIsGone_IsDownloadedAgain()
    {
        string gone = Path.Combine(Path.GetTempPath(), "nx-464-" + Guid.NewGuid().ToString("N") + ".pdf");
        Harness h = await Harness.CreateAsync(remembered: gone).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            await h.RunAsync(FileAction.Open).ConfigureAwait(true);

            _ = h.Picker.Received(1).SaveToDownloadsAsync("report.pdf", Arg.Is<byte[]>(b => b.SequenceEqual(s_real)), Arg.Any<CancellationToken>());
            _ = h.Picker.Received(1).OpenInDefaultAppAsync(Harness.Downloaded, Arg.Any<CancellationToken>());
        }
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(10, false)]
    [InlineData((int)Size, true)]
    public async Task RememberedFile_IsUsedOnlyWhenItsSizeIsTheAttachments(int length, bool used)
    {
        string path = Path.Combine(Path.GetTempPath(), "nx-464-" + Guid.NewGuid().ToString("N") + ".pdf");
        await File.WriteAllBytesAsync(path, new byte[length]).ConfigureAwait(true);
        try
        {
            Harness h = await Harness.CreateAsync(remembered: path).ConfigureAwait(true);
            await using (h.Vm.ConfigureAwait(true))
            {
                await h.RunAsync(FileAction.Open).ConfigureAwait(true);

                _ = h.Session.Received(used ? 0 : 1).DownloadObjectBytesAsync(Harness.FileObject, Arg.Any<CancellationToken>());
                _ = h.Picker.Received(1).OpenInDefaultAppAsync(used ? path : Harness.Downloaded, Arg.Any<CancellationToken>());
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task AnAttachmentKnownToBeEmpty_IsSavedEmpty()
    {
        Harness h = await Harness.CreateAsync(fileSize: 0).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Downloads(Download.Empty);

            await h.RunAsync(FileAction.Save).ConfigureAwait(true);

            _ = h.Picker.Received(1).SaveFileWithPathAsync("report.pdf", Arg.Is<byte[]>(b => b.Length == 0), Arg.Any<CancellationToken>());
            Assert.False(h.Vm.ActionBanner.HasText);
        }
    }

    [Theory]
    [InlineData(FileAction.Save)]
    [InlineData(FileAction.SharedMediaDownload)]
    public async Task CancelledDialog_ShowsNoNotice_AndRemembersNothing(FileAction action)
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            _ = h.Picker.SaveFileWithPathAsync(Arg.Any<string>(), Arg.Any<byte[]>(), Arg.Any<CancellationToken>()).Returns((string?)null);
            _ = h.Picker.SaveFileAsync(Arg.Any<string>(), Arg.Any<byte[]>(), Arg.Any<CancellationToken>()).Returns(false);

            await h.RunAsync(action).ConfigureAwait(true);

            Assert.False(h.Vm.ActionBanner.HasText);
            h.AssertNothingRemembered();
        }
    }

    [Fact]
    public async Task SavedWithoutALocalPath_IsNotRemembered()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            _ = h.Picker.SaveFileWithPathAsync(Arg.Any<string>(), Arg.Any<byte[]>(), Arg.Any<CancellationToken>()).Returns(string.Empty);

            await h.RunAsync(FileAction.Save).ConfigureAwait(true);

            Assert.False(h.Vm.ActionBanner.HasText);
            h.AssertNothingRemembered();
        }
    }

    [Theory]
    [InlineData(FileAction.Save)]
    [InlineData(FileAction.Open)]
    [InlineData(FileAction.SharedMediaDownload)]
    public async Task FailedWrite_IsTold_AndNothingIsRemembered(FileAction action)
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            IOException full = new("disk full");
            _ = h.Picker.SaveFileWithPathAsync(Arg.Any<string>(), Arg.Any<byte[]>(), Arg.Any<CancellationToken>()).ThrowsAsync(full);
            _ = h.Picker.SaveToDownloadsAsync(Arg.Any<string>(), Arg.Any<byte[]>(), Arg.Any<CancellationToken>()).ThrowsAsync(full);
            _ = h.Picker.SaveFileAsync(Arg.Any<string>(), Arg.Any<byte[]>(), Arg.Any<CancellationToken>()).ThrowsAsync(full);

            await h.RunAsync(action).ConfigureAwait(true);

            Assert.Equal(h.Loc.AttachmentSaveFailedNotice, h.Vm.ActionBanner.Text);
            h.AssertNothingRemembered();
        }
    }

    [Theory]
    [InlineData(FileAction.Open)]
    [InlineData(FileAction.Reveal)]
    public async Task FailedLaunch_IsTold_AndTheSavedFileIsRemembered(FileAction action)
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            _ = h.Picker.OpenInDefaultAppAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(false);
            _ = h.Picker.RevealInFileManagerAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(false);

            await h.RunAsync(action).ConfigureAwait(true);

            string expected = action == FileAction.Open ? h.Loc.AttachmentOpenFailedNotice : h.Loc.AttachmentRevealFailedNotice;
            Assert.Equal(expected, h.Vm.ActionBanner.Text);
            _ = h.Session.Received(1).SetSavedAttachmentPathAsync(Arg.Any<Guid>(), Harness.Downloaded, Arg.Any<CancellationToken>());
        }
    }

    [Theory]
    [InlineData(SharingAction.Save)]
    [InlineData(SharingAction.Open)]
    [InlineData(SharingAction.Reveal)]
    [InlineData(SharingAction.SaveToDevice)]
    [InlineData(SharingAction.Download)]
    [InlineData(SharingAction.ViewerSave)]
    [InlineData(SharingAction.ViewerCopy)]
    public async Task SharingBlockedWhileDownloading_WritesNothing(SharingAction action)
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.OpenViewerWithoutBytes();
            h.Session.ClearReceivedCalls();
            h.BlockSharingDuringDownload(Harness.RoomA);

            await h.RunAsync(action).ConfigureAwait(true);

            _ = h.Session.Received(1).DownloadObjectBytesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
            h.AssertNothingWritten();
            Assert.Empty(h.Copied);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ViewerCopy_AfterAnotherRoomIsShown_CopiesThePictureItShows(bool viewerHoldsBytes)
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.OpenViewerWithoutBytes();
            h.Downloads(s_real);
            PhotoViewerViewModel viewer = h.Vm.MessageTimeline.PhotoViewer;
            if (viewerHoldsBytes)
            {
                viewer.SelectedPhoto!.ImageBytes = s_real;
                h.Downloads(Download.Null);
            }

            await h.Vm.SelectRoomAsync(Harness.RoomB).ConfigureAwait(true);
            await viewer.CopyImageCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal(s_real, Assert.Single(h.Copied));
            Assert.False(viewer.Notice.HasText);
        }
    }

    [Theory]
    [InlineData(SharingAction.ViewerSave, true)]
    [InlineData(SharingAction.ViewerCopy, true)]
    [InlineData(SharingAction.ViewerSave, false)]
    [InlineData(SharingAction.ViewerCopy, false)]
    public async Task Viewer_FollowsTheSharingBlockOfTheRoomItWasOpenedFrom(SharingAction action, bool viewerRoomBlocked)
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.OpenViewerWithoutBytes();
            h.Downloads(s_real);
            await h.Vm.SelectRoomAsync(Harness.RoomB).ConfigureAwait(true);
            h.BlockSharing(viewerRoomBlocked ? Harness.RoomA : Harness.RoomB);

            await h.RunAsync(action).ConfigureAwait(true);

            Assert.Equal(viewerRoomBlocked, h.Vm.MessageTimeline.PhotoViewer.IsSharingBlocked);
            _ = h.Picker.Received(!viewerRoomBlocked && action == SharingAction.ViewerSave ? 1 : 0)
                .SaveFileAsync("photo.png", Arg.Any<byte[]>(), Arg.Any<CancellationToken>());
            Assert.Equal(!viewerRoomBlocked && action == SharingAction.ViewerCopy ? 1 : 0, h.Copied.Count);
        }
    }

    [Theory]
    [InlineData(SharingAction.ViewerSave)]
    [InlineData(SharingAction.ViewerCopy)]
    public async Task ViewerRoomBlockedWhileDownloading_AndAnotherRoomShown_WritesNothing(SharingAction action)
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.OpenViewerWithoutBytes();
            await h.Vm.SelectRoomAsync(Harness.RoomB).ConfigureAwait(true);
            h.BlockSharingDuringDownload(Harness.RoomA);

            await h.RunAsync(action).ConfigureAwait(true);

            h.AssertNothingWritten();
            Assert.Empty(h.Copied);
        }
    }

    [Fact]
    public async Task BulkDownload_WithOneFailureAmongThree_KeepsItSelected_AndSaysHowMany()
    {
        Harness h = await Harness.CreateAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            _ = h.Session.DownloadObjectBytesAsync(Harness.SecondObject, Arg.Any<CancellationToken>()).Returns(Task.FromResult<byte[]?>(null));
            RoomSharedMediaViewModel media = h.Vm.MessageTimeline.SharedMedia;
            media.Rebuild(s_room);
            media.EnterSelectionCommand.Execute(null);
            foreach (SharedMediaEntryViewModel entry in media.Files)
            {
                entry.ToggleSelectionCommand.Execute(null);
            }

            Assert.Equal(3, media.SelectedCount);

            await media.BulkDownloadCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.True(media.IsSelecting);
            Assert.Equal(Harness.SecondObject, Assert.Single(media.Files, e => e.IsSelected).ObjectId);
            Assert.Equal(1, media.SelectedCount);
            Assert.Equal(h.Loc.Format("AttachmentBulkFailedFormat", 1), h.Vm.ActionBanner.Text);
            _ = h.Picker.Received(2).SaveFileAsync(Arg.Any<string>(), Arg.Any<byte[]>(), Arg.Any<CancellationToken>());
        }
    }

    [Fact]
    public async Task AWriteThatStopsHalfWay_RemovesTheFile()
    {
        string path = Path.Combine(Path.GetTempPath(), "nx-464-" + Guid.NewGuid().ToString("N") + ".bin");
        try
        {
            _ = await Assert.ThrowsAsync<IOException>(() => DesktopFilePickerService.WriteWholeFileAsync(
                () => Task.FromResult<Stream>(new DiskFullStream(path)),
                () =>
                {
                    File.Delete(path);
                    return Task.CompletedTask;
                },
                s_real,
                CancellationToken.None)).ConfigureAwait(true);

            Assert.False(File.Exists(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>Puts the first byte on disk, then fails as a full disk does.</summary>
    private sealed class DiskFullStream(string path) : FileStream(path, FileMode.CreateNew, FileAccess.Write)
    {
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await base.WriteAsync(buffer[..1], cancellationToken).ConfigureAwait(false);
            throw new IOException("disk full");
        }
    }

    private sealed class Harness
    {
        public const string Downloaded = "/downloads/report.pdf";

        public static readonly Guid FileObject = Guid.Parse("01930000-0000-7000-8000-00000000c001");
        public static readonly Guid SecondObject = Guid.Parse("01930000-0000-7000-8000-00000000c002");

        private static readonly Guid s_thirdObject = Guid.Parse("01930000-0000-7000-8000-00000000c003");
        private static readonly Guid s_photoObject = Guid.Parse("01930000-0000-7000-8000-00000000c004");

        public static readonly Guid RoomA = s_room;
        public static readonly Guid RoomB = Guid.Parse("01930000-0000-7000-8000-00000000a465");

        private List<ConversationRoomItem> _rooms = [];

        public IWorkspaceSession Session { get; } = Substitute.For<IWorkspaceSession>();

        public IFilePickerService Picker { get; } = Substitute.For<IFilePickerService>();

        public LocalizationService Loc { get; } = new();

        public List<byte[]> Copied { get; } = [];

        public WorkspaceViewModel Vm { get; private set; } = null!;

        public Guid PhotoMessageId => MessageId(4);

        public static async Task<Harness> CreateAsync(
            string? remembered = null,
            long fileSize = Size,
            Download? failing = null,
            IVideoPlaybackService? phone = null,
            string fileName = "report.pdf",
            string contentType = "application/pdf")
        {
            Harness h = new();
            IWorkspaceSession session = h.Session;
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
            h._rooms = [Room(RoomA, "kênh A"), Room(RoomB, "kênh B")];
            List<ChatMessageItem> messages =
            [
                Message(1, ChatAttachmentPreview.Create(FileObject, fileName, contentType, fileSize)),
                Message(2, ChatAttachmentPreview.Create(SecondObject, "plan.pdf", "application/pdf", Size)),
                Message(3, ChatAttachmentPreview.Create(s_thirdObject, "notes.pdf", "application/pdf", Size)),
                Message(4, ChatAttachmentPreview.Create(s_photoObject, "photo.png", "image/png", Size)),
            ];
            _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([]));
            _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>(h._rooms));
            _ = session.LoadMessagesAsync(s_room, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>(messages));
            _ = session.LoadMessagesAsync(RoomB, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([]));
            _ = session.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(ContactsSnapshot.Empty));
            Dictionary<Guid, string> paths = remembered is null ? [] : new() { [MessageId(1)] = remembered };
            _ = session.LoadSavedAttachmentPathsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyDictionary<Guid, string>>(paths));
            _ = session.DownloadObjectBytesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<byte[]?>(s_real));
            _ = session.TryReadCachedObjectBytesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<byte[]?>(null));

            _ = h.Picker.SaveFileAsync(Arg.Any<string>(), Arg.Any<byte[]>(), Arg.Any<CancellationToken>()).Returns(true);
            _ = h.Picker.SaveFileWithPathAsync(Arg.Any<string>(), Arg.Any<byte[]>(), Arg.Any<CancellationToken>()).Returns(Downloaded);
            _ = h.Picker.SaveToDownloadsAsync(Arg.Any<string>(), Arg.Any<byte[]>(), Arg.Any<CancellationToken>()).Returns(Downloaded);
            _ = h.Picker.OpenInDefaultAppAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(true);
            _ = h.Picker.RevealInFileManagerAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(true);

            // A phone: there is a player or viewer to hand a copy to, and only a package is never opened.
            if (phone is not null)
            {
                _ = h.Picker.IsHandheld.Returns(true);
                _ = h.Picker.MayOpen(Arg.Any<string>()).Returns(call => !call.Arg<string>().EndsWith(".apk", StringComparison.Ordinal));
                _ = h.Picker.SaveFileWithPathAsync(Arg.Any<string>(), Arg.Any<byte[]>(), Arg.Any<CancellationToken>()).Returns(string.Empty);
            }

            if (failing is { } download)
            {
                h.Downloads(download);
            }

            h.Vm = new WorkspaceViewModel(
                session,
                new SynchronousUIDispatcher(),
                h.Loc,
                h.Picker,
                new FakeTimeProvider(s_now),
                clipboardImageWriter: bytes =>
                {
                    h.Copied.Add(bytes);
                    return Task.CompletedTask;
                },
                videoPlayback: phone);
            // No preloading: it loads pictures on a worker thread, which the synchronous dispatcher would let change
            // the timeline under the test.
            h.Vm.ApplyPreferences(new UserPreferences { AutoPreloadMediaOnSync = false });
            await h.Vm.InitializeAsync().ConfigureAwait(true);
            await h.Vm.SelectRoomAsync(s_room).ConfigureAwait(true);
            return h;
        }

        public void Downloads(Download download)
        {
            NSubstitute.Core.ConfiguredCall _ = download switch
            {
                Download.Null => this.Session.DownloadObjectBytesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<byte[]?>(null)),
                Download.Empty => this.Session.DownloadObjectBytesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<byte[]?>([])),
                Download.Throws => this.Session.DownloadObjectBytesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).ThrowsAsync(new TimeoutException()),
                _ => throw new ArgumentOutOfRangeException(nameof(download)),
            };
        }

        public void Downloads(byte[] bytes)
            => _ = this.Session.DownloadObjectBytesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<byte[]?>(bytes));

        public void BlockSharing(Guid roomId)
        {
            IReadOnlyList<ConversationRoomItem> blocked = [_rooms.Single(r => r.RoomId == roomId) with { IsSharingBlocked = true }];
            this.Session.RoomPreferencesChanged += Raise.Event<Action<IReadOnlyList<ConversationRoomItem>>>(blocked);
        }

        public void BlockSharingDuringDownload(Guid roomId)
            => _ = this.Session.DownloadObjectBytesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(_ =>
            {
                this.BlockSharing(roomId);
                return Task.FromResult<byte[]?>(s_real);
            });

        public void OpenViewerWithoutBytes()
        {
            this.Downloads(Download.Null);
            this.Vm.MessageTimeline.OpenPhotoViewer(this.PhotoMessageId);
        }

        public Task RunAsync(SharingAction action) => action switch
        {
            SharingAction.Save => this.RunAsync(FileAction.Save),
            SharingAction.Open => this.RunAsync(FileAction.Open),
            SharingAction.Reveal => this.RunAsync(FileAction.Reveal),
            SharingAction.SaveToDevice => this.RunAsync(FileAction.SharedMediaSaveToDevice),
            SharingAction.Download => this.RunAsync(FileAction.SharedMediaDownload),
            SharingAction.ViewerSave => this.Vm.MessageTimeline.PhotoViewer.SaveImageCommand.ExecuteAsync(null),
            SharingAction.ViewerCopy => this.Vm.MessageTimeline.PhotoViewer.CopyImageCommand.ExecuteAsync(null),
            _ => throw new ArgumentOutOfRangeException(nameof(action)),
        };

        public Task RunAsync(FileAction action)
        {
            MessageEntryViewModel row = this.Vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>()
                .Single(m => m.MessageId == MessageId(1));
            this.Vm.MessageTimeline.SharedMedia.Rebuild(s_room);
            SharedMediaEntryViewModel entry = this.Vm.MessageTimeline.SharedMedia.Files.Single(e => e.MessageId == MessageId(1));
            return action switch
            {
                FileAction.Save => ((IAsyncRelayCommand)row.DownloadAttachmentCommand!).ExecuteAsync(null),
                FileAction.Open => row.PrimaryAttachmentCardActionCommand.ExecuteAsync(null),
                FileAction.Reveal => ((IAsyncRelayCommand)row.OpenAttachmentFolderCommand!).ExecuteAsync(null),
                FileAction.SharedMediaDownload => entry.DownloadCommand.ExecuteAsync(null),
                FileAction.SharedMediaSaveToDevice => entry.SaveToDeviceCommand.ExecuteAsync(null),
                _ => throw new ArgumentOutOfRangeException(nameof(action)),
            };
        }

        public void AssertNothingWritten()
        {
            _ = this.Picker.DidNotReceiveWithAnyArgs().SaveFileAsync(default!, default!, default);
            _ = this.Picker.DidNotReceiveWithAnyArgs().SaveFileWithPathAsync(default!, default!, default);
            _ = this.Picker.DidNotReceiveWithAnyArgs().SaveToDownloadsAsync(default!, default!, default);
            this.AssertNothingRemembered();
        }

        public void AssertNothingRemembered()
            => _ = this.Session.DidNotReceiveWithAnyArgs().SetSavedAttachmentPathAsync(default, default!, default);

        private static ConversationRoomItem Room(Guid roomId, string title)
            => new()
            {
                RoomId = roomId,
                Section = WorkspaceSection.InternalChat,
                Kind = ConversationKind.PublicChannel,
                Title = title,
                MyRole = RoomMemberRole.Owner,
                LastSeq = 4,
                LastReadSeq = 4,
                LastActivityAtUtc = roomId == RoomA ? s_now : s_now.AddMinutes(-1),
            };

        private static Guid MessageId(int seq)
            => Guid.Parse(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"01930000-0000-7000-8000-0000000d{seq:x4}"));

        private static ChatMessageItem Message(int seq, ChatAttachmentPreview attachment)
            => new()
            {
                MessageId = MessageId(seq),
                RoomId = s_room,
                RoomSeq = seq,
                SenderId = s_me,
                SenderName = "Tôi",
                IsMine = true,
                Body = string.Empty,
                CreatedAtUtc = s_now.AddMinutes(seq),
                Attachment = attachment,
            };
    }
}

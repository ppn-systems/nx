// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Components.Services;
using Nx.UI.Components.Views.Shell;
using Nx.UI.Components.Views.Timeline;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Disk;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Scenes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.Tests.Rooms.RoomSettings;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Composer;
using Nx.UI.ViewModels.Workspace.Timeline.MessageActions;
using Xunit;

namespace Nx.UI.Tests.Composer.Attachments;

/// <summary>Files dragged onto a conversation are attached and never sent; pasted files follow the same rules.</summary>
[Collection("Headless")]
public sealed class ComposerDropHeadlessTests : IDisposable
{
    private const long Megabyte = 1024L * 1024L;

    private static readonly bool[] s_dialogs = [true, false];
    private static readonly TimeSpan s_wait = TimeSpan.FromSeconds(30);

    private readonly string _directory = Directory.CreateTempSubdirectory("nx-drop-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public Task TwoFiles_AreAttachedInOrder_NothingIsSent_AndTheTypedTextStays()
        => RunAsync(async h =>
        {
            h.Host.Workspace.MessageComposer.ComposerText = "đang gõ";
            int sent = h.Host.Workspace.MessageTimeline.TimelineEntries.Count;
            using DataTransfer data = await h.DragDataAsync(this.File("một.pdf"), this.File("hai.txt")).ConfigureAwait(true);

            h.Drop(data);
            await h.UntilAsync(() => h.Attached.Count == 2).ConfigureAwait(true);

            Assert.Equal(["một.pdf", "hai.txt"], h.Attached);
            Assert.Equal("đang gõ", h.Host.Workspace.MessageComposer.ComposerText);
            Assert.Equal(sent, h.Host.Workspace.MessageTimeline.TimelineEntries.Count);
        });

    [Fact]
    public Task ADropOverTheTextBox_Attaches_AndPutsNoTextInIt()
        => RunAsync(async h =>
        {
            TextBox input = h.Host.Find<TextBox>("ComposerInput");
            using DataTransfer data = await h.DragDataAsync(this.File("a.pdf")).ConfigureAwait(true);

            h.Drop(data, input);
            await h.UntilAsync(() => h.Attached.Count == 1).ConfigureAwait(true);

            Assert.Equal(DragDropEffects.Copy, h.Effects);
            Assert.True(string.IsNullOrEmpty(input.Text));
        });

    [Theory]
    [InlineData(DragDropEffects.Copy | DragDropEffects.Move, DragDropEffects.Copy)]
    [InlineData(DragDropEffects.Move, DragDropEffects.None)]
    public Task TheAnswerIsCopy_NeverMove(DragDropEffects offered, DragDropEffects answered)
        => RunAsync(async h =>
        {
            using DataTransfer data = await h.DragDataAsync(this.File("a.pdf")).ConfigureAwait(true);

            h.Drag(RawDragEventType.DragEnter, data, null, offered);
            h.Drag(RawDragEventType.DragOver, data, null, offered);
            Assert.Equal(answered, h.Effects);
            Assert.Equal(answered == DragDropEffects.Copy, h.Hint.IsVisible);

            h.Drag(RawDragEventType.Drop, data, null, offered);

            string[] taken = answered == DragDropEffects.Copy ? ["a.pdf"] : [];
            await h.AssertAttachedAfterALaterDropAsync(this.File("sau.pdf"), taken).ConfigureAwait(true);
        });

    [Fact]
    public Task ATextDrag_IsNotHandled_AndTheSourceIsNotToldItWasTaken()
        => RunAsync(async h =>
        {
            using DataTransfer data = new();
            data.Add(DataTransferItem.CreateText("chào"));

            h.Drag(RawDragEventType.DragEnter, data, null, DragDropEffects.Move);
            h.Drag(RawDragEventType.DragOver, data, null, DragDropEffects.Move);

            Assert.False(h.Handled);
            Assert.Equal(DragDropEffects.None, h.Effects);
            Assert.False(h.Hint.IsVisible);

            h.Drag(RawDragEventType.Drop, data, null, DragDropEffects.Move);

            Assert.False(h.Handled);
            await h.AssertAttachedAfterALaterDropAsync(this.File("sau.pdf")).ConfigureAwait(true);
        });

    [Fact]
    public Task TheHint_NamesTheConversation_TakesNoPointer_AndGoesOnLeaveAndDrop()
        => RunAsync(async h =>
        {
            using DataTransfer data = await h.DragDataAsync(this.File("a.pdf")).ConfigureAwait(true);

            h.Drag(RawDragEventType.DragEnter, data);
            h.Drag(RawDragEventType.DragOver, data);

            Assert.True(h.Hint.IsVisible);
            Assert.False(h.Hint.IsHitTestVisible);
            Assert.Contains(h.Host.Workspace.Room.ActiveRoomTitle, h.Host.Find<TextBlock>("DropHintText").Text, StringComparison.Ordinal);
            Assert.DoesNotContain("ComposerDropFilesHintFormat", h.Host.Find<TextBlock>("DropHintText").Text, StringComparison.Ordinal);

            h.Drag(RawDragEventType.DragLeave, data);
            Assert.False(h.Hint.IsVisible);

            h.Drag(RawDragEventType.DragEnter, data);
            Assert.True(h.Hint.IsVisible);
            h.Drag(RawDragEventType.Drop, data);
            Assert.False(h.Hint.IsVisible);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARoomTheMemberMayNotPostIn_RefusesTheDrag_AndStagesNothing(bool closed)
    {
        PostingRestrictionScene scene = await PostingRestrictionScene.CreateAsync().ConfigureAwait(true);
        scene.Push(PostingRestrictionScene.Room(PostingRestrictionScene.RoomId, maySend: false) with { IsClosed = closed });

        await this.AssertRefusedAsync(scene.Vm).ConfigureAwait(true);
    }

    [Fact]
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Reliability",
        "CA2000:Dispose objects before losing scope",
        Justification = "The view host disposes the view model on the headless thread.")]
    public async Task AnOverseenRoom_RefusesTheDrag_AndStagesNothing()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 13, 15, 0, TimeSpan.Zero));
        FakeWorkspaceSession session = new(time);
        session.SetOverseePermission(true);
        await using (session.ConfigureAwait(true))
        {
            WorkspaceViewModel workspace = new(session, new FakeSynchronousUIDispatcher(), new LocalizationService(), new FakeFilePickerService(), time);
            await workspace.InitializeAsync().ConfigureAwait(true);
            // The offline fake already lists its overseen room: closed, then opened as a listing.
            await workspace.Oversee.ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);
            await workspace.Oversee.ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);
            await workspace.SelectRoomAsync(workspace.Oversee.Rooms[0].RoomId).ConfigureAwait(true);
            Assert.True(workspace.Room.IsOverseeReadOnly);

            await this.AssertRefusedAsync(workspace).ConfigureAwait(true);
        }
    }

    [Theory]
    [InlineData("notes.txt", 10L, false, "ComposerAttachmentKindNotAccepted")]
    [InlineData("big.pdf", 26L * Megabyte, false, "ComposerAttachmentTooLarge")]
    [InlineData("huge.pdf", 51L * Megabyte, false, "ComposerAttachmentTooLarge")]
    [InlineData("a.pdf", 10L, true, "ComposerAttachmentNoteNotAllowed")]
    public Task ACustomerConversation_GivesTheChannelsText(string name, long length, bool internalNote, string key)
        => RunAsync(async h =>
        {
            await h.OpenCustomerAsync(internalNote).ConfigureAwait(true);
            using DataTransfer data = await h.DragDataAsync(this.File(name, length)).ConfigureAwait(true);

            h.Drop(data);
            await h.UntilAsync(() => h.Error.Length > 0).ConfigureAwait(true);

            Assert.Equal(h.Host.Workspace.L.Get(key), h.Error);
            Assert.Empty(h.Attached);
        });

    [Fact]
    public Task TwoFilesTheChannelDoesNotTake_GiveItsTextOnce()
        => RunAsync(async h =>
        {
            await h.OpenCustomerAsync(internalNote: false).ConfigureAwait(true);
            using DataTransfer data = await h.DragDataAsync(this.File("a.txt"), this.File("b.txt")).ConfigureAwait(true);

            h.Drop(data);
            await h.UntilAsync(() => h.Error.Length > 0).ConfigureAwait(true);

            Assert.Equal(h.Host.Workspace.L.Get("ComposerAttachmentKindNotAccepted"), h.Error);
        });

    [Fact]
    public Task AFileAbove50Mb_InAnInternalRoom_IsSaid_AndTheGoodOneIsAttached()
        => RunAsync(async h =>
        {
            using DataTransfer data = await h.DragDataAsync(this.File("huge.bin", (50 * Megabyte) + 1), this.File("ok.pdf")).ConfigureAwait(true);

            h.Drop(data);
            await h.UntilAsync(() => h.Error.Length > 0).ConfigureAwait(true);

            Assert.Equal(h.Host.Workspace.L.AttachmentTooLarge, h.Error);
            Assert.Equal(["ok.pdf"], h.Attached);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AFolderBesideAGoodFile_IsSaid_AndTheFileIsAttached(bool paste)
        => RunAsync(async h =>
        {
            string folder = Directory.CreateDirectory(Path.Combine(_directory, "lớp")).FullName;
            using DataTransfer data = await h.DragDataAsync(folder, this.File("ok.pdf")).ConfigureAwait(true);

            await h.GiveAsync(data, paste).ConfigureAwait(true);
            await h.UntilAsync(() => h.Error.Length > 0).ConfigureAwait(true);

            Assert.Equal(h.Host.Workspace.L.Get("AttachmentFolderNotSupported"), h.Error);
            Assert.NotEqual("AttachmentFolderNotSupported", h.Error);
            Assert.Equal(["ok.pdf"], h.Attached);
        });

    [Fact]
    public Task APastedFileAbove50Mb_IsSaid_AndTheGoodOneIsAttached()
        => RunAsync(async h =>
        {
            using DataTransfer data = await h.DragDataAsync(this.File("huge.bin", (50 * Megabyte) + 1), this.File("ok.pdf")).ConfigureAwait(true);

            await h.GiveAsync(data, paste: true).ConfigureAwait(true);
            await h.UntilAsync(() => h.Error.Length > 0).ConfigureAwait(true);

            Assert.Equal(h.Host.Workspace.L.AttachmentTooLarge, h.Error);
            Assert.Equal(["ok.pdf"], h.Attached);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task SeveralRefusals_AreCoveredByOneText(bool paste)
        => RunAsync(async h =>
        {
            string folder = Directory.CreateDirectory(Path.Combine(_directory, "lớp")).FullName;
            using DataTransfer data = await h.DragDataAsync(this.File("huge.bin", (50 * Megabyte) + 1), folder, this.File("hỏng.png")).ConfigureAwait(true);

            await h.GiveAsync(data, paste).ConfigureAwait(true);
            await h.UntilAsync(() => h.Error.Length > 0).ConfigureAwait(true);

            LocalizationService loc = h.Host.Workspace.L;
            Assert.Equal($"{loc.AttachmentTooLarge} {loc.Get("AttachmentFolderNotSupported")} {loc.AttachmentUnreadable}", h.Error);
            Assert.Empty(h.Attached);
        });

    [Fact]
    public Task WhenEveryPastedFileIsRefused_TheBitmapIsNotAttachedInItsPlace()
        => RunAsync(async h =>
        {
            string folder = Directory.CreateDirectory(Path.Combine(_directory, "lớp")).FullName;
            using DataTransfer data = await h.DragDataAsync(folder).ConfigureAwait(true);
            using WriteableBitmap picture = new(new PixelSize(2, 2), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
            data.Add(DataTransferItem.Create(DataFormat.Bitmap, picture));

            await h.GiveAsync(data, paste: true).ConfigureAwait(true);
            await h.UntilAsync(() => h.Error.Length > 0).ConfigureAwait(true);

            Assert.Empty(h.Attached);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task EmptyFiles_AndTheThirtyFirst_AreRefused_AndTheRestAttached(bool paste)
        => RunAsync(async h =>
        {
            List<IStorageItem> items = [FakeStorageFile.File("rỗng.txt", told: 0, actual: 0), FakeStorageFile.File("rỗng-2.txt", told: null, actual: 0)];
            // A provider that does not know the size tells 0: the file is read and attached.
            items.Add(FakeStorageFile.File("1.txt", told: 0, actual: 3));
            items.AddRange(Enumerable.Range(2, 30).Select(static i => FakeStorageFile.File($"{i}.txt", told: 3, actual: 3)));
            using DataTransfer data = new();
            foreach (IStorageItem item in items)
            {
                data.Add(DataTransferItem.Create(DataFormat.File, item));
            }

            await h.GiveAsync(data, paste).ConfigureAwait(true);
            await h.UntilAsync(() => h.Error.Length > 0).ConfigureAwait(true);

            LocalizationService loc = h.Host.Workspace.L;
            Assert.Equal($"{loc.AttachmentEmpty} {loc.AttachmentAddLimit}", h.Error);
            Assert.Equal(Enumerable.Range(1, 30).Select(static i => $"{i}.txt"), h.Attached);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task TheFileThatBreaksTheTotal_IsRefused_AndTheRestAttached(bool paste)
        => RunAsync(async h =>
        {
            using DataTransfer data = new();
            foreach (int number in Enumerable.Range(1, 5))
            {
                data.Add(DataTransferItem.Create(DataFormat.File, FakeStorageFile.File($"{number}.bin", told: 50 * Megabyte, actual: 3)));
            }

            await h.GiveAsync(data, paste).ConfigureAwait(true);
            await h.UntilAsync(() => h.Error.Length > 0).ConfigureAwait(true);

            Assert.Equal(h.Host.Workspace.L.AttachmentAddLimit, h.Error);
            Assert.Equal(["1.bin", "2.bin", "3.bin", "4.bin"], h.Attached);
        });

    [Fact]
    public Task AVideoKeepsItsType_AndAPictureItsSize()
        => RunAsync(async h =>
        {
            using DataTransfer data = await h.DragDataAsync(this.File("bài.mp4"), this.Picture("ảnh.png", 3, 2)).ConfigureAwait(true);

            h.Drop(data);
            await h.UntilAsync(() => h.Attached.Count == 2).ConfigureAwait(true);

            ObservableRangeList<PendingAttachmentItemViewModel> pending = h.Host.Workspace.MessageComposer.Attachments.PendingAttachments;
            Assert.Equal("video/mp4", pending[0].File!.ContentType);
            Assert.False(pending[0].IsImage);
            Assert.True(pending[1].IsImage);
            Assert.Equal((3, 2), (pending[1].File!.ImageWidth, pending[1].File!.ImageHeight));
        });

    [Fact]
    public Task ADialogInsideTheConversation_RefusesTheDrag()
        => RunAsync(async h =>
        {
            using DataTransfer data = await h.DragDataAsync(this.File("a.pdf")).ConfigureAwait(true);
            MessageActionsViewModel actions = h.Host.Workspace.MessageTimeline.MessageActions;

            foreach (bool edit in s_dialogs)
            {
                actions.IsEditOpen = edit;
                actions.IsRecallOpen = !edit;
                h.Host.Pump();

                h.Drop(data);

                Assert.Equal(DragDropEffects.None, h.Effects);
                Assert.False(h.Hint.IsVisible);
            }

            actions.IsEditOpen = false;
            actions.IsRecallOpen = false;
            h.Host.Pump();
            await h.AssertAttachedAfterALaterDropAsync(this.File("sau.pdf")).ConfigureAwait(true);
        });

    [Theory]
    [InlineData("lock")]
    [InlineData("settings")]
    [InlineData("dialog")]
    public async Task ADropOnWhatCoversTheConversation_AttachesNothing(string cover)
    {
        string path = this.File("a.pdf");
        string later = this.File("sau.pdf");
        _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));
                AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), time, startInWorkspace: false);
                await using (shell.ConfigureAwait(true))
                {
                    FakeWorkspaceSession session = new(time);
                    await using (session.ConfigureAwait(true))
                    {
                        await shell.AttachSessionAsync(session).ConfigureAwait(true);
                        WorkspaceViewModel workspace = shell.ActiveWorkspace!;
                        AppShellView view = new() { DataContext = shell };
                        Window window = HeadlessWindows.Track(new Window { Width = 1320, Height = 840, Content = view });
                        window.Show();
                        try
                        {
                            Harness.PumpJobs();
                            ConversationTimelineView conversation = view.GetVisualDescendants().OfType<ConversationTimelineView>().Single();
                            Point centre = conversation.TranslatePoint(new Point(conversation.Bounds.Width / 2, conversation.Bounds.Height / 2), window)!.Value;
                            using IStorageFile file = (await window.StorageProvider.TryGetFileFromPathAsync(path).ConfigureAwait(true))!;
                            using DataTransfer data = new();
                            data.Add(DataTransferItem.CreateFile(file));
                            using IStorageFile second = (await window.StorageProvider.TryGetFileFromPathAsync(later).ConfigureAwait(true))!;
                            using DataTransfer uncovered = new();
                            uncovered.Add(DataTransferItem.CreateFile(second));

                            void DropHere(DataTransfer data)
                            {
                                window.DragDrop(centre, RawDragEventType.DragEnter, data, DragDropEffects.Copy);
                                window.DragDrop(centre, RawDragEventType.DragOver, data, DragDropEffects.Copy);
                                window.DragDrop(centre, RawDragEventType.Drop, data, DragDropEffects.Copy);
                                Harness.PumpJobs();
                            }

                            switch (cover)
                            {
                                case "lock":
                                    shell.IsWorkspaceLocked = true;
                                    break;
                                case "settings":
                                    shell.Settings.IsOpen = true;
                                    break;
                                default:
                                    workspace.Room.MuteDialog.IsOpen = true;
                                    break;
                            }

                            Harness.PumpJobs();
                            DropHere(data);

                            // A drop at the same point attaches once nothing covers the conversation: the point is on it.
                            // Files are added in the order they came, so the covered one would be there before it.
                            shell.IsWorkspaceLocked = false;
                            shell.Settings.IsOpen = false;
                            workspace.Room.MuteDialog.IsOpen = false;
                            Harness.PumpJobs();
                            DropHere(uncovered);
                            ObservableRangeList<PendingAttachmentItemViewModel> pending = workspace.MessageComposer.Attachments.PendingAttachments;
                            Stopwatch waited = Stopwatch.StartNew();
                            while (!pending.Any(static a => a.FileName == "sau.pdf") && waited.Elapsed < s_wait)
                            {
                                await Task.Delay(10).ConfigureAwait(true);
                                Harness.PumpJobs();
                            }

                            Assert.Equal(["sau.pdf"], pending.Select(static a => a.FileName));
                        }
                        finally
                        {
                            window.Close();
                        }
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    private async Task AssertRefusedAsync(WorkspaceViewModel workspace)
    {
        string path = this.File("a.pdf");
        await ConversationViewHost.RunAsync(workspace, async host =>
        {
            Harness h = new(host);
            using DataTransfer data = await h.DragDataAsync(path).ConfigureAwait(true);

            // Nothing to wait for: a conversation that takes no file starts no read.
            h.Drop(data);

            Assert.True(h.Handled);
            Assert.Equal(DragDropEffects.None, h.Effects);
            Assert.False(h.Hint.IsVisible);
            Assert.Empty(h.Attached);
        }).ConfigureAwait(true);
    }

    // A file of the given length that takes no room on disk.
    private string File(string name, long length = 3)
    {
        string path = Path.Combine(_directory, name);
        using FileStream stream = System.IO.File.Create(path);
        stream.SetLength(length);
        return path;
    }

    private string Picture(string name, int width, int height)
    {
        string path = Path.Combine(_directory, name);
        using WriteableBitmap bitmap = new(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        bitmap.Save(path, new PngBitmapEncoderOptions());
        return path;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Reliability",
        "CA2000:Dispose objects before losing scope",
        Justification = "The view host disposes the view model on the headless thread.")]
    private static async Task RunAsync(Func<Harness, Task> body)
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));
        Window? window = null;
        ClipboardService service = new(() => window);
        WorkspaceViewModel workspace = new(
            new FakeWorkspaceSession(time),
            new FakeSynchronousUIDispatcher(),
            new LocalizationService(),
            new FakeFilePickerService(),
            time,
            clipboardMediaProvider: () => service.GetMediaFilesAsync());
        await workspace.InitializeAsync().ConfigureAwait(true);
        await ConversationViewHost.RunAsync(workspace, async host =>
        {
            window = host.Window;
            await host.Window.Clipboard!.ClearAsync().ConfigureAwait(true);
            await body(new Harness(host)).ConfigureAwait(true);
        }).ConfigureAwait(true);
    }

    private sealed class Harness
    {
        public Harness(ConversationViewHost host)
        {
            this.Host = host;

            // After the conversation view has answered: what the source of the drag is told.
            foreach (Avalonia.Interactivity.RoutedEvent<DragEventArgs> routed in new[] { DragDrop.DragEnterEvent, DragDrop.DragOverEvent, DragDrop.DropEvent })
            {
                host.Window.AddHandler(
                    routed,
                    (_, e) =>
                    {
                        this.Effects = e.DragEffects;
                        this.Handled = e.Handled;
                    },
                    handledEventsToo: true);
            }
        }

        public ConversationViewHost Host { get; }

        public DragDropEffects Effects { get; private set; }

        public bool Handled { get; private set; }

        public Border Hint => this.Host.Find<Border>("DropHint");

        public List<string> Attached => [.. this.Host.Workspace.MessageComposer.Attachments.PendingAttachments.Select(static a => a.FileName)];

        public string Error => this.Host.Workspace.CustomerInfo.OmnichannelErrorText;

        public static void PumpJobs() => HeadlessPump.Run(8);

        public async Task<DataTransfer> DragDataAsync(params string[] paths)
        {
            DataTransfer data = new();
            foreach (string path in paths)
            {
                IStorageItem item = Directory.Exists(path)
                    ? (await this.Host.Window.StorageProvider.TryGetFolderFromPathAsync(path).ConfigureAwait(true))!
                    : (await this.Host.Window.StorageProvider.TryGetFileFromPathAsync(path).ConfigureAwait(true))!;
                data.Add(DataTransferItem.Create(DataFormat.File, item));
            }

            return data;
        }

        public void Drag(RawDragEventType type, DataTransfer data, Control? over = null, DragDropEffects offered = DragDropEffects.Copy | DragDropEffects.Move)
        {
            Control target = over ?? this.Host.View;
            Point centre = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), this.Host.Window)!.Value;
            this.Host.Window.DragDrop(centre, type, data, offered);
            this.Host.Pump();
        }

        public void Drop(DataTransfer data, Control? over = null)
        {
            this.Drag(RawDragEventType.DragEnter, data, over);
            this.Drag(RawDragEventType.DragOver, data, over);
            this.Drag(RawDragEventType.Drop, data, over);
        }

        // By a drop, or through the clipboard and the paste of the composer.
        public async Task GiveAsync(DataTransfer data, bool paste)
        {
            if (!paste)
            {
                this.Drop(data);
                return;
            }

            await this.Host.Window.Clipboard!.SetDataAsync(data).ConfigureAwait(true);
            _ = await this.Host.Workspace.MessageComposer.Attachments.TryPasteMediaFromClipboardAsync().ConfigureAwait(true);
            this.Host.Pump();
        }

        public async Task OpenCustomerAsync(bool internalNote)
        {
            WorkspaceViewModel workspace = this.Host.Workspace;
            await workspace.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
            await workspace.SelectRoomAsync(workspace.ConversationList.Conversations[0].RoomId).ConfigureAwait(true);
            if (internalNote)
            {
                workspace.MessageComposer.ActiveComposerMode = ComposerMode.InternalNote;
            }

            this.Host.Pump();
        }

        // Files are added in the order they came: once the later drop is in, whatever an earlier one wrongly started
        // is in too.
        public async Task AssertAttachedAfterALaterDropAsync(string path, params string[] before)
        {
            string name = Path.GetFileName(path);
            using DataTransfer data = await this.DragDataAsync(path).ConfigureAwait(true);
            this.Drop(data);
            await this.UntilAsync(() => this.Attached.Contains(name)).ConfigureAwait(true);
            Assert.Equal([.. before, name], this.Attached);
        }

        // Files are read off the event: what they bring arrives later.
        public async Task UntilAsync(Func<bool> done)
        {
            Stopwatch waited = Stopwatch.StartNew();
            while (!done() && waited.Elapsed < s_wait)
            {
                await Task.Delay(10).ConfigureAwait(true);
                this.Host.Pump();
            }

            Assert.True(done());
        }
    }
}

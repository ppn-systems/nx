// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Components.Services;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Scenes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Composer.Attachments;

/// <summary>Pasting into the composer: the text box pastes text, and files or a picture are attached beside it.</summary>
[Collection("Headless")]
public sealed class ComposerPasteHeadlessTests
{
    [Fact]
    public Task PastedText_ReplacesTheSelection_AndCanBeUndone()
        => RunAsync(async h =>
        {
            await h.Host.Window.Clipboard!.SetTextAsync("chào").ConfigureAwait(true);
            h.Select("Xin abc bạn", 4, 7);

            h.CtrlV();

            Assert.Equal("Xin chào bạn", h.Input.Text);
            Assert.Equal("Xin chào bạn", h.Host.Workspace.MessageComposer.ComposerText);
            Assert.Empty(h.Attached);

            h.Press(Key.Z, PhysicalKey.Z, RawInputModifiers.Control);

            Assert.Equal("Xin abc bạn", h.Input.Text);
        });

    [Fact]
    public Task TheContextMenuAndShiftInsert_PasteTheSameWay()
        => RunAsync(async h =>
        {
            using Bitmap picture = Picture();
            await h.Host.Window.Clipboard!.SetBitmapAsync(picture).ConfigureAwait(true);
            h.Select(string.Empty, 0, 0);

            // The context menu calls Paste on the text box.
            h.Input.Paste();
            await h.UntilAsync(() => h.Attached.Count == 1).ConfigureAwait(true);

            // The headless clipboard hands out its own bitmap, which the read disposes: copy again.
            using Bitmap again = Picture();
            await h.Host.Window.Clipboard!.SetBitmapAsync(again).ConfigureAwait(true);
            h.Press(Key.Insert, PhysicalKey.Insert, RawInputModifiers.Shift);
            await h.UntilAsync(() => h.Attached.Count == 2).ConfigureAwait(true);

            Assert.Equal(2, h.Attached.Count);
        });

    [Fact]
    public Task APictureAlone_IsAttached()
        => RunAsync(async h =>
        {
            using Bitmap picture = Picture();
            await h.Host.Window.Clipboard!.SetBitmapAsync(picture).ConfigureAwait(true);
            h.Select("giữ nguyên", 0, 0);

            h.CtrlV();
            await h.UntilAsync(() => h.Attached.Count > 0).ConfigureAwait(true);

            Assert.EndsWith(".png", Assert.Single(h.Attached), StringComparison.Ordinal);
            Assert.Equal("giữ nguyên", h.Input.Text);
        });

    [Fact]
    public Task TextWithAPicture_IsATextPaste()
        => RunAsync(async h =>
        {
            using Bitmap picture = Picture();
            using DataTransfer data = new();
            DataTransferItem item = new();
            item.SetText("A1\tB1");
            item.SetBitmap(picture);
            data.Add(item);
            await h.Host.Window.Clipboard!.SetDataAsync(data).ConfigureAwait(true);
            h.Select(string.Empty, 0, 0);

            h.CtrlV();

            Assert.Equal("A1\tB1", h.Input.Text);
            Assert.Empty(h.Attached);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AFileWithText_IsAttached_AndARefusalKeepsTheTextAndSaysWhy(bool internalNote)
        => RunAsync(async h =>
        {
            string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".pdf");
            await File.WriteAllBytesAsync(path, [1, 2, 3]).ConfigureAwait(true);
            try
            {
                using IStorageFile file = (await h.Host.Window.StorageProvider.TryGetFileFromPathAsync(path).ConfigureAwait(true))!;
                using DataTransfer data = new();
                DataTransferItem item = new();
                item.SetText("ghi chú");
                item.SetFile(file);
                data.Add(item);
                await h.Host.Window.Clipboard!.SetDataAsync(data).ConfigureAwait(true);
                if (internalNote)
                {
                    await h.OpenCustomerNoteAsync().ConfigureAwait(true);
                }

                h.Select(string.Empty, 0, 0);

                h.CtrlV();
                await h.UntilAsync(() => internalNote
                    ? !string.IsNullOrEmpty(h.Host.Workspace.CustomerInfo.OmnichannelErrorText)
                    : h.Attached.Count > 0).ConfigureAwait(true);

                Assert.Equal("ghi chú", h.Input.Text);
                if (internalNote)
                {
                    Assert.Empty(h.Attached);
                    Assert.NotEmpty(h.Host.Workspace.CustomerInfo.OmnichannelErrorText);
                }
                else
                {
                    Assert.Equal([Path.GetFileName(path)], h.Attached);
                }
            }
            finally
            {
                File.Delete(path);
            }
        });

    [Fact]
    public async Task AMediaReadThatFails_AddsNothing_AndDoesNotThrow()
    {
        WorkspaceViewModel workspace = await CreateAsync(new FakeTimeProvider(), static () => Task.FromException<IReadOnlyList<PickedMediaFile>>(new IOException("locked"))).ConfigureAwait(true);
        await using (workspace.ConfigureAwait(true))
        {
            Assert.False(await workspace.MessageComposer.Attachments.TryPasteMediaFromClipboardAsync().ConfigureAwait(true));
            Assert.Empty(workspace.MessageComposer.Attachments.PendingAttachments);
        }
    }

    [Fact]
    public Task TwoPastes_KeepTheirOrder_AndWhatWasTypedMeanwhile()
    {
        Gate gate = new();
        return RunAsync(
            async h =>
            {
                using Bitmap picture = Picture();
                await h.Host.Window.Clipboard!.SetBitmapAsync(picture).ConfigureAwait(true);
                h.Select(string.Empty, 0, 0);
                h.CtrlV();
                h.CtrlV();
                h.Host.Window.KeyTextInput("gõ tiếp");
                h.Host.Pump();

                gate.Answer(1, "hai.png");
                h.Host.Pump();
                Assert.Empty(h.Attached);
                gate.Answer(0, "một.png");
                // The second paste resumes from a pool thread, so one pump may come before it has posted back.
                await h.UntilAsync(() => h.Attached.Count == 2).ConfigureAwait(true);

                Assert.Equal(["một.png", "hai.png"], h.Attached);
                Assert.Equal("gõ tiếp", h.Input.Text);
            },
            gate.ReadAsync);
    }

    [Fact]
    public Task AMediaReadThatNeverAnswers_HoldsBackNeitherTheTextNorALaterPaste()
    {
        Gate gate = new();
        return RunAsync(
            async h =>
            {
                using Bitmap picture = Picture();
                await h.Host.Window.Clipboard!.SetBitmapAsync(picture).ConfigureAwait(true);
                h.Select(string.Empty, 0, 0);
                h.CtrlV();
                await h.Host.Window.Clipboard!.SetTextAsync("chào").ConfigureAwait(true);
                h.CtrlV();
                Assert.Equal("chào", h.Input.Text);

                await h.Host.Window.Clipboard!.SetBitmapAsync(picture).ConfigureAwait(true);
                h.CtrlV();
                gate.Answer(1, "sau.png");
                h.Host.Pump();

                // It waits its turn, but not for ever; the text paste between them did not let it through.
                Assert.Empty(h.Attached);
                h.Time.Advance(TimeSpan.FromSeconds(6));
                h.Host.Pump();

                Assert.Equal(["sau.png"], h.Attached);
            },
            gate.ReadAsync);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AnAnswerAfterTheRoomOrTheViewModelChanged_PutsNothingIntoTheNewOne(bool otherViewModel)
    {
        Gate gate = new();
        return RunAsync(
            async h =>
            {
                using Bitmap picture = Picture();
                await h.Host.Window.Clipboard!.SetBitmapAsync(picture).ConfigureAwait(true);
                h.Select(string.Empty, 0, 0);
                h.CtrlV();

                WorkspaceViewModel first = h.Host.Workspace;
                WorkspaceViewModel other = await CreateAsync(h.Time, gate.ReadAsync).ConfigureAwait(true);
                await using (other.ConfigureAwait(true))
                {
                    if (otherViewModel)
                    {
                        h.Host.View.DataContext = other;
                    }
                    else
                    {
                        await first.SelectRoomAsync(first.ConversationList.Conversations.First(c => c.RoomId != first.Room.ActiveRoomId).RoomId).ConfigureAwait(true);
                    }

                    gate.Answer(0, "muộn.png");
                    h.Host.Pump();

                    WorkspaceViewModel shown = otherViewModel ? other : first;
                    Assert.Empty(shown.MessageComposer.Attachments.PendingAttachments);
                }
            },
            gate.ReadAsync);
    }

    private static WriteableBitmap Picture() => new(new PixelSize(2, 2), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Reliability",
        "CA2000:Dispose objects before losing scope",
        Justification = "Ownership of the session transfers to the WorkspaceViewModel.")]
    private static async Task<WorkspaceViewModel> CreateAsync(TimeProvider time, Func<Task<IReadOnlyList<PickedMediaFile>>> media)
    {
        WorkspaceViewModel workspace = new(
            new FakeWorkspaceSession(time),
            new FakeSynchronousUIDispatcher(),
            new LocalizationService(),
            new FakeFilePickerService(),
            time,
            clipboardMediaProvider: media);
        await workspace.InitializeAsync().ConfigureAwait(true);
        return workspace;
    }

    // Without a provider of its own, the media is read from the window's clipboard by the real service.
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Reliability",
        "CA2000:Dispose objects before losing scope",
        Justification = "The view host disposes the view model on the headless thread.")]
    private static async Task RunAsync(Func<Harness, Task> body, Func<Task<IReadOnlyList<PickedMediaFile>>>? media = null)
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));
        Window? window = null;
        ClipboardService service = new(() => window);
        WorkspaceViewModel workspace = await CreateAsync(time, media ?? (() => service.GetMediaFilesAsync())).ConfigureAwait(true);
        await ConversationViewHost.RunAsync(workspace, async host =>
        {
            window = host.Window;
            await host.Window.Clipboard!.ClearAsync().ConfigureAwait(true);
            await body(new Harness(host, time)).ConfigureAwait(true);
        }).ConfigureAwait(true);
    }

    private sealed class Gate
    {
        private readonly List<TaskCompletionSource<IReadOnlyList<PickedMediaFile>>> _reads = [];

        public Task<IReadOnlyList<PickedMediaFile>> ReadAsync()
        {
            TaskCompletionSource<IReadOnlyList<PickedMediaFile>> read = new();
            _reads.Add(read);
            return read.Task;
        }

        public void Answer(int index, string fileName)
            => _reads[index].SetResult([new PickedMediaFile { FileName = fileName, ContentType = "image/png", Data = [1], ImageWidth = 2, ImageHeight = 2 }]);
    }

    private sealed class Harness(ConversationViewHost host, FakeTimeProvider time)
    {
        public ConversationViewHost Host => host;

        public FakeTimeProvider Time => time;

        public TextBox Input => host.Find<TextBox>("ComposerInput");

        public List<string> Attached => [.. host.Workspace.MessageComposer.Attachments.PendingAttachments.Select(static a => a.FileName)];

        public async Task OpenCustomerNoteAsync()
        {
            WorkspaceViewModel workspace = host.Workspace;
            await workspace.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
            await workspace.SelectRoomAsync(workspace.ConversationList.Conversations[0].RoomId).ConfigureAwait(true);
            workspace.MessageComposer.ActiveComposerMode = ComposerMode.InternalNote;
            Assert.True(workspace.MessageComposer.IsInternalNoteMode);
            host.Pump();
        }

        public void Select(string text, int start, int end)
        {
            TextBox input = this.Input;
            _ = input.Focus();
            input.Text = text;
            host.Pump();
            input.CaretIndex = end;
            input.SelectionStart = start;
            input.SelectionEnd = end;
            host.Pump();
        }

        // The clipboard is read off the key press: what it brings arrives later.
        public async Task UntilAsync(Func<bool> done)
        {
            for (int i = 0; i < 500 && !done(); i++)
            {
                await Task.Delay(10).ConfigureAwait(true);
                host.Pump();
            }

            Assert.True(done());
        }

        public void CtrlV() => this.Press(Key.V, PhysicalKey.V, RawInputModifiers.Control);

        public void Press(Key key, PhysicalKey physical, RawInputModifiers modifiers)
        {
            host.Window.KeyPress(key, modifiers, physical, null);
            host.Pump();
        }
    }
}

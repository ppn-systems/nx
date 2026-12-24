// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Platform.Storage;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Shell.Platform;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Platform;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Composer;
using Xunit;

namespace Nx.UI.Tests.Composer;

/// <summary>An empty file is refused at once, and one add and one tray take a bounded number of files.</summary>
public sealed class AttachmentAddLimitTests
{
    private const long Megabyte = 1024L * 1024L;

    [Theory]
    [InlineData(AppLocale.Vietnamese, "Tệp trống nên chưa đính kèm.", "Mỗi lần chỉ đính kèm tối đa 30 tệp, tổng cộng 200 MB. Các tệp còn lại chưa được đính kèm.")]
    [InlineData(AppLocale.English, "The file is empty, so it was not attached.", "Each add takes at most 30 files, 200 MB together. The other files were not attached.")]
    public void TheTexts_ExistInBothLanguages_AndNameTheLimits(AppLocale locale, string empty, string limit)
    {
        LocalizationService loc = new() { Locale = locale };

        Assert.Equal(empty, loc.AttachmentEmpty);
        Assert.Equal(limit, loc.AttachmentAddLimit);
    }

    [Fact]
    public async Task ThePicker_RefusesEmptyFiles_AndTheThirtyFirst_InOneNotice_WithoutOpeningThem()
    {
        LocalizationService loc = new();
        List<string> notices = [];
        IStorageFile emptyTold = StorageFake.File("rỗng.txt", told: 0, actual: 0);
        IStorageFile emptyUntold = StorageFake.File("rỗng-2.txt", told: null, actual: 0);
        IStorageFile emptyAfterAll = StorageFake.File("rỗng-3.txt", told: 5, actual: 0);
        List<IStorageFile> files = [emptyTold, emptyUntold, emptyAfterAll];
        files.AddRange(Enumerable.Range(1, 30).Select(static i => StorageFake.File($"{i}.txt", told: 3, actual: 3)));
        IStorageFile extra = StorageFake.File("31.txt", told: 3, actual: 3);
        files.Add(extra);

        IReadOnlyList<PickedMediaFile> result = await DesktopFilePickerService.CreateForShell(() => null, notices.Add, loc)
            .ReadPickedAsync(files, isImage: false, CancellationToken.None)
            .ConfigureAwait(true);

        Assert.Equal(Enumerable.Range(1, 30).Select(static i => $"{i}.txt"), result.Select(static f => f.FileName));
        Assert.Equal([$"{loc.AttachmentEmpty} {loc.AttachmentAddLimit}"], notices);
        _ = await emptyTold.DidNotReceive().OpenReadAsync().ConfigureAwait(true);
        _ = await extra.DidNotReceive().OpenReadAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task ThePicker_SkipsTheFileThatBreaksTheTotal_WithoutOpeningIt_AndTakesALaterOneThatFits()
    {
        LocalizationService loc = new();
        List<string> notices = [];
        IStorageFile over = StorageFake.File("over.bin", told: 20 * Megabyte, actual: 3);
        IStorageFile[] files =
        [
            StorageFake.File("a.bin", told: 50 * Megabyte, actual: 3),
            StorageFake.File("b.bin", told: 50 * Megabyte, actual: 3),
            StorageFake.File("c.bin", told: 50 * Megabyte, actual: 3),
            StorageFake.File("d.bin", told: 40 * Megabyte, actual: 3),
            over,
            StorageFake.File("e.bin", told: 10 * Megabyte, actual: 3),
        ];

        IReadOnlyList<PickedMediaFile> result = await DesktopFilePickerService.CreateForShell(() => null, notices.Add, loc)
            .ReadPickedAsync(files, isImage: false, CancellationToken.None)
            .ConfigureAwait(true);

        Assert.Equal(["a.bin", "b.bin", "c.bin", "d.bin", "e.bin"], result.Select(static f => f.FileName));
        Assert.Equal([loc.AttachmentAddLimit], notices);
        _ = await over.DidNotReceive().OpenReadAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task AFileOfUnknownSize_IsHeldToTheTotalAfterItWasRead()
    {
        List<IStorageFile> files = [.. Enumerable.Range(1, 4).Select(static i => StorageFake.File($"{i}.bin", told: 50 * Megabyte, actual: 3))];
        files.Add(StorageFake.File("one-byte.bin", told: null, actual: 1));
        List<string> notices = [];

        IReadOnlyList<PickedMediaFile> result = await new DesktopFilePickerService(() => null, notices.Add, addLimitMessage: () => "limit")
            .ReadPickedAsync(files, isImage: false, CancellationToken.None)
            .ConfigureAwait(true);

        Assert.Equal(["1.bin", "2.bin", "3.bin", "4.bin"], result.Select(static f => f.FileName));
        Assert.Equal(["limit"], notices);
    }

    [Fact]
    public Task TheTray_HoldsThirtyFiles_AndSaysWhatItLeftOut()
        => RunAsync(async (workspace, picker) =>
        {
            ComposerAttachmentTrayViewModel tray = workspace.MessageComposer.Attachments;
            picker.NextFiles.AddRange(Enumerable.Range(1, 29).Select(Picked));
            await tray.PickAndSendFileCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.Equal(string.Empty, workspace.CustomerInfo.OmnichannelErrorText);

            picker.NextFiles.Clear();
            picker.NextFiles.AddRange([Picked(30), Picked(31), Picked(32)]);
            await tray.PickAndSendFileCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal(30, tray.PendingAttachments.Count);
            Assert.Equal("30.txt", tray.PendingAttachments[^1].FileName);
            Assert.Equal(workspace.L.AttachmentAddLimit, workspace.CustomerInfo.OmnichannelErrorText);
        });

    [Fact]
    public Task WhatThePickerAlreadySaid_IsNotSaidAgainByTheTray()
    {
        IFilePickerService picker = Substitute.For<IFilePickerService>();
        _ = picker.PickAttachmentFilesAsync(Arg.Any<CancellationToken>()).Returns(
            Task.FromResult<IReadOnlyList<PickedMediaFile>>(new AttachmentBatch([.. Enumerable.Range(1, 30).Select(Picked)], AttachmentRefusals.None)),
            Task.FromResult<IReadOnlyList<PickedMediaFile>>(new AttachmentBatch([Picked(31)], AttachmentRefusals.OverLimit)));
        return RunAsync(
            async (workspace, _) =>
            {
                ComposerAttachmentTrayViewModel tray = workspace.MessageComposer.Attachments;
                await tray.PickAndSendFileCommand.ExecuteAsync(null).ConfigureAwait(true);

                await tray.PickAndSendFileCommand.ExecuteAsync(null).ConfigureAwait(true);

                Assert.Equal(30, tray.PendingAttachments.Count);
                Assert.Equal(string.Empty, workspace.CustomerInfo.OmnichannelErrorText);
            },
            picker);
    }

    [Fact]
    public Task AScreenshotIntoAFullTray_IsRefusedWithTheLimitText()
        => RunAsync(async (workspace, picker) =>
        {
            ComposerAttachmentTrayViewModel tray = workspace.MessageComposer.Attachments;
            picker.NextFiles.AddRange(Enumerable.Range(1, 30).Select(Picked));
            await tray.PickAndSendFileCommand.ExecuteAsync(null).ConfigureAwait(true);
            ChatAttachmentPreview preview = ChatAttachmentPreview.Create(Guid.Empty, "shot.png", "image/png", 1, null, 2, 2);

            Assert.False(tray.PrepareScreenshotAttachment()(preview, null));

            Assert.Equal(30, tray.PendingAttachments.Count);
            Assert.Equal(workspace.L.AttachmentAddLimit, workspace.CustomerInfo.OmnichannelErrorText);
        });

    [Fact]
    public Task APasteIntoARoomThatIsNoLongerShown_IsHeldToThatRoomsCount()
        => RunAsync(async (workspace, picker) =>
        {
            ComposerAttachmentTrayViewModel tray = workspace.MessageComposer.Attachments;
            Guid first = workspace.Room.ActiveRoomId;
            picker.NextFiles.AddRange(Enumerable.Range(1, 29).Select(Picked));
            await tray.PickAndSendFileCommand.ExecuteAsync(null).ConfigureAwait(true);
            TaskCompletionSource<IReadOnlyList<PickedMediaFile>> read = new();
            Task<bool> adding = tray.TryAttachAsync(() => read.Task);
            await workspace.SelectRoomAsync(workspace.ConversationList.Conversations.First(c => c.RoomId != first).RoomId).ConfigureAwait(true);

            read.SetResult([Picked(30), Picked(31)]);
            Assert.True(await adding.ConfigureAwait(true));
            await workspace.SelectRoomAsync(first).ConfigureAwait(true);

            Assert.Equal(30, tray.PendingAttachments.Count);
            Assert.Equal("30.txt", tray.PendingAttachments[^1].FileName);
        });

    private static PickedMediaFile Picked(int number) => new()
    {
        FileName = $"{number}.txt",
        ContentType = "text/plain",
        Data = [1],
    };

    private static async Task RunAsync(Func<WorkspaceViewModel, InMemoryFilePickerService, Task> body, IFilePickerService? other = null)
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 13, 15, 0, TimeSpan.Zero));
        InMemoryFilePickerService picker = new();
        ShowcaseWorkspaceSession session = new(time);
        await using (session.ConfigureAwait(true))
        {
            WorkspaceViewModel workspace = new(session, new SynchronousUIDispatcher(), new LocalizationService(), other ?? picker, time);
            await using (workspace.ConfigureAwait(true))
            {
                await workspace.InitializeAsync().ConfigureAwait(true);
                await body(workspace, picker).ConfigureAwait(true);
            }
        }
    }
}

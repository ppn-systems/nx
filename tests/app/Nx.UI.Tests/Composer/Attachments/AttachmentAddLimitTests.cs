// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Platform.Storage;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Shell.Platform.Files;
using Nx.Shell.Platform.Files.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Tests.Fixtures.Disk;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Composer;
using Xunit;

namespace Nx.UI.Tests.Composer.Attachments;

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
    public async Task AFileOfUnknownSize_IsHeldToTheTotalAfterItWasRead()
    {
        List<IStorageFile> files = [.. Enumerable.Range(1, 4).Select(static i => FakeStorageFile.File($"{i}.bin", told: 50 * Megabyte, actual: 3))];
        files.Add(FakeStorageFile.File("one-byte.bin", told: null, actual: 1));

        AttachmentBatch result = await new DesktopFilePickerService(() => null)
            .ReadPickedAsync(files, isImage: false, CancellationToken.None)
            .ConfigureAwait(true);

        Assert.Equal(["1.bin", "2.bin", "3.bin", "4.bin"], result.Select(static f => f.FileName));
        Assert.Equal(AttachmentRefusals.OverLimit, result.Refusals);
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

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task APickOfOnlyRefusedFiles_IsSaidInTheComposer_AndNotInANotice(bool images, bool handheld)
        => RunPickerAsync(handheld, async (workspace, pick, notices) =>
        {
            pick([FakeStorageFile.File("rỗng.txt", told: 0, actual: 0), FakeStorageFile.File("rỗng-2.txt", told: null, actual: 0)]);

            await Pick(workspace, images).ConfigureAwait(true);

            Assert.Empty(workspace.MessageComposer.Attachments.PendingAttachments);
            Assert.Equal(workspace.L.AttachmentEmpty, workspace.CustomerInfo.OmnichannelErrorText);
            Assert.Empty(notices);

            // A pick that was cancelled says nothing and takes nothing away.
            pick([]);
            await Pick(workspace, images).ConfigureAwait(true);
            Assert.Equal(workspace.L.AttachmentEmpty, workspace.CustomerInfo.OmnichannelErrorText);
        });

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task AMixedPick_AttachesWhatFits_AndSaysEachReasonOnce(bool images, bool handheld)
        => RunPickerAsync(handheld, async (workspace, pick, notices) =>
        {
            IStorageFile extra = FakeStorageFile.File("31.txt", told: 3, actual: 3);
            List<IStorageFile> files = [FakeStorageFile.File("rỗng.txt", told: 0, actual: 0), FakeStorageFile.File("1.txt", told: 0, actual: 3)];
            files.AddRange(Enumerable.Range(2, 29).Select(static i => FakeStorageFile.File($"{i}.txt", told: 3, actual: 3)));
            files.Add(extra);
            pick(files);

            await Pick(workspace, images).ConfigureAwait(true);

            Assert.Equal(Enumerable.Range(1, 30).Select(static i => $"{i}.txt"), workspace.MessageComposer.Attachments.PendingAttachments.Select(static a => a.FileName));
            Assert.Equal($"{workspace.L.AttachmentEmpty} {workspace.L.AttachmentAddLimit}", workspace.CustomerInfo.OmnichannelErrorText);
            Assert.Empty(notices);
            _ = await extra.DidNotReceive().OpenReadAsync().ConfigureAwait(true);

            // The tray is full now: the picker takes these, the tray leaves them out and says the same text once.
            pick([FakeStorageFile.File("32.txt", told: 3, actual: 3), FakeStorageFile.File("33.txt", told: 3, actual: 3)]);
            await Pick(workspace, images).ConfigureAwait(true);
            Assert.Equal(30, workspace.MessageComposer.Attachments.PendingAttachments.Count);
            Assert.Equal(workspace.L.AttachmentAddLimit, workspace.CustomerInfo.OmnichannelErrorText);
            Assert.Empty(notices);
        });

    [Fact]
    public Task APickThatBreaksTheTotal_TakesALaterFileThatFits()
        => RunPickerAsync(handheld: false, async (workspace, pick, notices) =>
        {
            IStorageFile over = FakeStorageFile.File("over.bin", told: 20 * Megabyte, actual: 3);
            pick(
            [
                FakeStorageFile.File("a.bin", told: 50 * Megabyte, actual: 3),
                FakeStorageFile.File("b.bin", told: 50 * Megabyte, actual: 3),
                FakeStorageFile.File("c.bin", told: 50 * Megabyte, actual: 3),
                FakeStorageFile.File("d.bin", told: 40 * Megabyte, actual: 3),
                over,
                FakeStorageFile.File("e.bin", told: 10 * Megabyte, actual: 3),
            ]);

            await Pick(workspace, images: false).ConfigureAwait(true);

            Assert.Equal(["a.bin", "b.bin", "c.bin", "d.bin", "e.bin"], workspace.MessageComposer.Attachments.PendingAttachments.Select(static a => a.FileName));
            Assert.Equal(workspace.L.AttachmentAddLimit, workspace.CustomerInfo.OmnichannelErrorText);
            Assert.Empty(notices);
            _ = await over.DidNotReceive().OpenReadAsync().ConfigureAwait(true);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASinglePictureThatIsRefused_IsSaidInANotice(bool handheld)
    {
        LocalizationService loc = new();
        IStorageFile locked = Substitute.For<IStorageFile>();
        _ = locked.Name.Returns("khóa.png");
        _ = locked.GetBasicPropertiesAsync().Returns(Task.FromResult(new StorageItemProperties(3, null, null)));
        _ = locked.OpenReadAsync().Returns(Task.FromException<Stream>(new UnauthorizedAccessException()));
        (IStorageFile File, string Text)[] cases =
        [
            (FakeStorageFile.File("rỗng.png", told: 0, actual: 0), loc.AttachmentEmpty),
            (FakeStorageFile.File("lớn.png", told: (50 * Megabyte) + 1, actual: 3), loc.AttachmentTooLarge),
            (locked, loc.AttachmentUnreadable),
        ];

        foreach ((IStorageFile file, string text) in cases)
        {
            List<string> notices = [];
            (IFilePickerService picker, Action<IReadOnlyList<IStorageFile>> pick) = Picker(loc, notices, handheld);
            pick([file]);

            Assert.Null(await picker.PickImageAsync().ConfigureAwait(true));

            Assert.Equal([text], notices);
        }
    }

    [Fact]
    public Task FilesPutBack_AreAllKept_EvenMoreThanTheTrayTakes()
        => RunAsync((workspace, picker) =>
        {
            Assert.Equal(0, picker.PickAttachmentFilesCalls);
            ComposerAttachmentTrayViewModel tray = workspace.MessageComposer.Attachments;
            IReadOnlyList<PendingAttachmentItemViewModel> items = [.. Enumerable.Range(1, 31).Select(static i => new PendingAttachmentItemViewModel(
                ChatAttachmentPreview.Create(Guid.Empty, $"{i}.txt", "text/plain", 1, null, 0, 0), Picked(i), static _ => { }))];

            // No public path holds more than the tray takes, so the put-back is called as the sender calls it.
            _ = typeof(ComposerAttachmentTrayViewModel).GetMethod("Restore", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(tray, [items]);

            Assert.Equal(31, tray.PendingAttachments.Count);
            return Task.CompletedTask;
        });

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

    private static Task Pick(WorkspaceViewModel workspace, bool images)
        => images
            ? workspace.MessageComposer.Attachments.PickAndSendImageCommand.ExecuteAsync(null)
            : workspace.MessageComposer.Attachments.PickAndSendFileCommand.ExecuteAsync(null);

    // The picker of the running app, or of a phone around it, over a platform dialog that answers what was last set.
    private static (IFilePickerService Picker, Action<IReadOnlyList<IStorageFile>> Pick) Picker(LocalizationService loc, List<string> notices, bool handheld)
    {
        IReadOnlyList<IStorageFile> answer = [];
        IStorageProvider storage = Substitute.For<IStorageProvider>();
        _ = storage.OpenFilePickerAsync(Arg.Any<FilePickerOpenOptions>()).Returns(_ => Task.FromResult(answer));
        DesktopFilePickerService desktop = DesktopFilePickerService.CreateForShell(() => null, notices.Add, loc);
        desktop.Storage = () => storage;
        IFilePickerService picker = handheld ? new PhoneFilePickerService(desktop, Substitute.For<IPhoneFileHandoff>()) : desktop;
        return (picker, files => answer = files);
    }

    private static Task RunPickerAsync(bool handheld, Func<WorkspaceViewModel, Action<IReadOnlyList<IStorageFile>>, List<string>, Task> body)
    {
        List<string> notices = [];
        (IFilePickerService picker, Action<IReadOnlyList<IStorageFile>> pick) = Picker(new LocalizationService(), notices, handheld);
        return RunAsync((workspace, _) => body(workspace, pick, notices), picker);
    }

    private static async Task RunAsync(Func<WorkspaceViewModel, FakeFilePickerService, Task> body, IFilePickerService? other = null)
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 13, 15, 0, TimeSpan.Zero));
        FakeFilePickerService picker = new();
        FakeWorkspaceSession session = new(time);
        await using (session.ConfigureAwait(true))
        {
            WorkspaceViewModel workspace = new(session, new FakeSynchronousUIDispatcher(), new LocalizationService(), other ?? picker, time);
            await using (workspace.ConfigureAwait(true))
            {
                await workspace.InitializeAsync().ConfigureAwait(true);
                await body(workspace, picker).ConfigureAwait(true);
            }
        }
    }
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations;
using Xunit;

namespace Nx.UI.Tests.Composer;

/// <summary>What the composer stages in a customer conversation depends on the channel's capability table; internal chat is unchanged.</summary>
public sealed class ComposerOmnichannelAttachmentTests
{
    private const int MiB = 1024 * 1024;

    private static PickedMediaFile File(string name, string contentType, int size = 1024)
        => new() { FileName = name, ContentType = contentType, Data = new byte[size], ImageWidth = 10, ImageHeight = 10 };

    private static async Task WithWorkspaceAsync(InMemoryFilePickerService picker, bool omnichannel, bool messenger, Func<WorkspaceViewModel, Task> body)
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 13, 15, 0, TimeSpan.Zero));
        ShowcaseWorkspaceSession session = new(time);
        await using (session.ConfigureAwait(true))
        {
            WorkspaceViewModel ws = new(session, new SynchronousUIDispatcher(), new LocalizationService(), picker, time);
            await using (ws.ConfigureAwait(true))
            {
                await ws.InitializeAsync().ConfigureAwait(true);
                if (omnichannel)
                {
                    await ws.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
                    if (messenger)
                    {
                        ConversationListItemViewModel fb = ws.ConversationList.Conversations.First(c => c.ChannelBadgeText == "M");
                        await ws.SelectRoomAsync(fb.RoomId).ConfigureAwait(true);
                    }

                    Assert.True(ws.Room.IsOmnichannelRoom);
                }

                await body(ws).ConfigureAwait(true);
            }
        }
    }

    [Fact]
    public Task ZaloRoom_ImageIsStaged()
    {
        InMemoryFilePickerService picker = new();
        picker.NextImages.Add(File("a.png", "image/png", MiB));
        return WithWorkspaceAsync(picker, true, false, async ws =>
        {
            await ws.MessageComposer.Attachments.PickAndSendImageCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = Assert.Single(ws.MessageComposer.Attachments.PendingAttachments);
            Assert.Equal(string.Empty, ws.CustomerInfo.OmnichannelErrorText);
        });
    }

    [Fact]
    public Task ZaloRoom_PdfIsStaged()
    {
        InMemoryFilePickerService picker = new();
        picker.NextFiles.Add(File("a.pdf", "application/pdf"));
        return WithWorkspaceAsync(picker, true, false, async ws =>
        {
            await ws.MessageComposer.Attachments.PickAndSendFileCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = Assert.Single(ws.MessageComposer.Attachments.PendingAttachments);
        });
    }

    [Fact]
    public Task MessengerRoom_WebpIsRefusedWithErrorText()
    {
        InMemoryFilePickerService picker = new();
        picker.NextImages.Add(File("a.webp", "image/webp"));
        return WithWorkspaceAsync(picker, true, true, async ws =>
        {
            await ws.MessageComposer.Attachments.PickAndSendImageCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Empty(ws.MessageComposer.Attachments.PendingAttachments);
            Assert.Equal(new LocalizationService().Get("ComposerAttachmentKindNotAccepted"), ws.CustomerInfo.OmnichannelErrorText);
        });
    }

    [Fact]
    public Task MessengerRoom_OversizeIsRefused()
    {
        InMemoryFilePickerService picker = new();
        picker.NextImages.Add(File("big.png", "image/png", (20 * MiB) + 1));
        return WithWorkspaceAsync(picker, true, true, async ws =>
        {
            await ws.MessageComposer.Attachments.PickAndSendImageCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Empty(ws.MessageComposer.Attachments.PendingAttachments);
            Assert.Equal(new LocalizationService().Get("ComposerAttachmentTooLarge"), ws.CustomerInfo.OmnichannelErrorText);
        });
    }

    [Fact]
    public Task OmnichannelRoom_VideoIsRefused()
    {
        InMemoryFilePickerService picker = new();
        picker.NextFiles.Add(File("clip.mp4", "video/mp4"));
        return WithWorkspaceAsync(picker, true, false, async ws =>
        {
            await ws.MessageComposer.Attachments.PickAndSendFileCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Empty(ws.MessageComposer.Attachments.PendingAttachments);
            Assert.Equal(new LocalizationService().Get("ComposerAttachmentKindNotAccepted"), ws.CustomerInfo.OmnichannelErrorText);
        });
    }

    [Fact]
    public Task InternalNoteMode_RefusesStaging()
    {
        InMemoryFilePickerService picker = new();
        picker.NextImages.Add(File("a.png", "image/png"));
        return WithWorkspaceAsync(picker, true, false, async ws =>
        {
            ws.MessageComposer.SetInternalNoteModeCommand.Execute(null);
            Assert.True(ws.MessageComposer.IsInternalNoteMode);

            await ws.MessageComposer.Attachments.PickAndSendImageCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Empty(ws.MessageComposer.Attachments.PendingAttachments);
            Assert.Equal(new LocalizationService().Get("ComposerAttachmentNoteNotAllowed"), ws.CustomerInfo.OmnichannelErrorText);
        });
    }

    [Fact]
    public Task StagedThenSwitchedToNote_CannotSend()
    {
        InMemoryFilePickerService picker = new();
        picker.NextImages.Add(File("a.png", "image/png"));
        return WithWorkspaceAsync(picker, true, false, async ws =>
        {
            await ws.MessageComposer.Attachments.PickAndSendImageCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.True(ws.MessageComposer.CanSendMessage);

            ws.MessageComposer.SetInternalNoteModeCommand.Execute(null);

            Assert.False(ws.MessageComposer.CanSendMessage);
            _ = Assert.Single(ws.MessageComposer.Attachments.PendingAttachments);
        });
    }

    [Fact]
    public Task InternalChatRoom_StillStagesAnyFile()
    {
        InMemoryFilePickerService picker = new();
        picker.NextFiles.Add(File("clip.mp4", "video/mp4", 30 * MiB));
        return WithWorkspaceAsync(picker, false, false, async ws =>
        {
            Assert.False(ws.Room.IsOmnichannelRoom);

            await ws.MessageComposer.Attachments.PickAndSendFileCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = Assert.Single(ws.MessageComposer.Attachments.PendingAttachments);
            Assert.Equal(string.Empty, ws.CustomerInfo.OmnichannelErrorText);
        });
    }
}

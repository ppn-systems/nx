// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations;
using Xunit;

namespace Nx.UI.Tests.Composer.Attachments;

/// <summary>What the composer stages in a customer conversation depends on the channel's capability table; internal chat is unchanged.</summary>
public sealed class ComposerOmnichannelAttachmentTests
{
    private const int MiB = 1024 * 1024;

    private static PickedMediaFile File(string name, string contentType, int size = 1024)
        => new() { FileName = name, ContentType = contentType, Data = new byte[size], ImageWidth = 10, ImageHeight = 10 };

    private static async Task WithWorkspaceAsync(FakeFilePickerService picker, bool omnichannel, bool messenger, Func<WorkspaceViewModel, Task> body)
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 13, 15, 0, TimeSpan.Zero));
        FakeWorkspaceSession session = new(time);
        await using (session.ConfigureAwait(true))
        {
            WorkspaceViewModel ws = new(session, new FakeSynchronousUIDispatcher(), new LocalizationService(), picker, time);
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

    [Theory]
    [InlineData(false, "a.png", "image/png", MiB, null)]
    [InlineData(false, "a.pdf", "application/pdf", 1024, null)]
    [InlineData(false, "clip.mp4", "video/mp4", 1024, "ComposerAttachmentKindNotAccepted")]
    [InlineData(true, "a.webp", "image/webp", 1024, "ComposerAttachmentKindNotAccepted")]
    [InlineData(true, "big.png", "image/png", (20 * MiB) + 1, "ComposerAttachmentTooLarge")]
    public Task CustomerRoom_StagesOrRefusesByTheChannelsCapabilities(bool messenger, string name, string contentType, int size, string? refusal)
    {
        FakeFilePickerService picker = new();
        ArgumentNullException.ThrowIfNull(contentType);
        bool image = contentType.StartsWith("image/", StringComparison.Ordinal);
        (image ? picker.NextImages : picker.NextFiles).Add(File(name, contentType, size));
        return WithWorkspaceAsync(picker, true, messenger, async ws =>
        {
            await (image
                ? ws.MessageComposer.Attachments.PickAndSendImageCommand
                : ws.MessageComposer.Attachments.PickAndSendFileCommand).ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal(refusal is null ? 1 : 0, ws.MessageComposer.Attachments.PendingAttachments.Count);
            Assert.Equal(refusal is null ? string.Empty : new LocalizationService().Get(refusal), ws.CustomerInfo.OmnichannelErrorText);
        });
    }

    [Fact]
    public Task InternalNoteMode_RefusesStaging()
    {
        FakeFilePickerService picker = new();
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
        FakeFilePickerService picker = new();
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
        FakeFilePickerService picker = new();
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

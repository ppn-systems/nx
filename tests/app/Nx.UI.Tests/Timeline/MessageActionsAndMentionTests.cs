// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Components.Controls;
using Nx.UI.Components.Services;
using Nx.UI.Components.Views;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.SharedMedia;
using Nx.UI.ViewModels.Workspace.Timeline;
using Xunit;

namespace Nx.UI.Tests.Timeline;

[Collection("Headless")]
public sealed class MessageActionsAndMentionTests
{
    [Fact]
    public void MessageRichTextTokenizer_TokenizesVietnameseMentionAndUrls()
    {
        List<MessageTextSpan> spans = MessageRichTextTokenizer.Tokenize(
            "@Nguyễn Văn Đạt đang làm gì đó https://ppnsystems.vn",
            ["Nguyễn Văn Đạt"]);

        Assert.Equal(3, spans.Count);
        Assert.Equal(new MessageTextSpan(MessageTextSpanKind.Mention, "@Nguyễn Văn Đạt"), spans[0]);
        Assert.Equal(new MessageTextSpan(MessageTextSpanKind.Plain, " đang làm gì đó "), spans[1]);
        Assert.Equal(new MessageTextSpan(MessageTextSpanKind.Link, "https://ppnsystems.vn"), spans[2]);
    }

    [Fact]
    public async Task GroupReplyAutoMentions_ContextMenuActions_AndShareForwarding_Work()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 9, 45, 0, TimeSpan.Zero));
        LocalizationService loc = new();
        InMemoryClipboardService clipboard = new();
        ShowcaseWorkspaceSession session = new(time);
        await using (session.ConfigureAwait(true))
        {
            WorkspaceViewModel ws = new(
                session,
                new SynchronousUIDispatcher(),
                loc,
                new InMemoryFilePickerService(),
                time,
                clipboardTextProvider: () => clipboard.GetTextAsync(),
                clipboardTextWriter: text => clipboard.SetTextAsync(text));

            await using (ws.ConfigureAwait(true))
            {
                await ws.InitializeAsync().ConfigureAwait(true);

                // 1. Group quote-reply pre-fills @SenderName into ComposerText
                MessageEntryViewModel? incomingGroupMsg = ws.MessageTimeline.TimelineEntries
                    .OfType<MessageEntryViewModel>()
                    .FirstOrDefault(static m => m is { IsOutgoing: false, IsInternalNote: false } && !string.IsNullOrWhiteSpace(m.Model.Content.ShownBody));
                Assert.NotNull(incomingGroupMsg);

                incomingGroupMsg.ReplyCommand.Execute(null);
                Assert.True(ws.MessageComposer.HasActiveQuoteReply);
                Assert.StartsWith("@" + incomingGroupMsg.SenderName + " ", ws.MessageComposer.ComposerText, StringComparison.Ordinal);

                // Clear composer/quote before testing 1-1 Direct reply
                ws.MessageComposer.CancelQuoteReplyCommand.Execute(null);
                ws.MessageComposer.ComposerText = string.Empty;

                // 2. CopyTextCommand -> writes to clipboard
                IAsyncRelayCommand copyCmd = Assert.IsType<IAsyncRelayCommand>(incomingGroupMsg.CopyTextCommand, exactMatch: false);
                await copyCmd.ExecuteAsync(null).ConfigureAwait(true);
                Assert.Equal(incomingGroupMsg.Model.Content.ShownBody, clipboard.ClipboardText);

                // 3. ToggleStarCommand -> toggles IsStarred
                Guid targetId = incomingGroupMsg.MessageId;
                Assert.NotNull(incomingGroupMsg.ToggleStarCommand);
                incomingGroupMsg.ToggleStarCommand.Execute(null);
                MessageEntryViewModel? starredEntry = ws.MessageTimeline.TimelineEntries
                    .OfType<MessageEntryViewModel>()
                    .FirstOrDefault(m => m.MessageId == targetId);
                Assert.NotNull(starredEntry);
                Assert.True(starredEntry.IsStarred);

                // 4. ViewDetailsCommand -> opens Message Details modal
                Assert.NotNull(starredEntry.ViewDetailsCommand);
                starredEntry.ViewDetailsCommand.Execute(null);
                Assert.True(ws.MessageTimeline.MessageDetails.IsOpen);
                Assert.Equal(starredEntry.SenderName, ws.MessageTimeline.MessageDetails.SenderName);
                ws.MessageTimeline.MessageDetails.CloseCommand.Execute(null);
                Assert.False(ws.MessageTimeline.MessageDetails.IsOpen);

                // 5. ShareCommand -> opens ShareModal, forwards message + description into target DM room
                Guid groupRoomId = ws.Room.ActiveRoomId;
                Guid dmRoomId = ws.ConversationList.Conversations.First(static c => c.Kind == ConversationKind.Direct).RoomId;
                await ws.SelectRoomAsync(dmRoomId).ConfigureAwait(true);
                await ws.SelectRoomAsync(groupRoomId).ConfigureAwait(true);

                Assert.NotNull(starredEntry.ShareCommand);
                starredEntry.ShareCommand.Execute(null);
                Assert.True(ws.MessageTimeline.ShareModal.IsOpen);

                ShareTargetItemViewModel dmTarget = ws.MessageTimeline.ShareModal.FilteredTargets.First(t => t.RoomId == dmRoomId);
                dmTarget.IsSelected = true;
                ws.MessageTimeline.ShareModal.DescriptionText = "Gửi anh xem qua nhé";
                await ws.MessageTimeline.ShareModal.ConfirmShareCommand.ExecuteAsync(null).ConfigureAwait(true);
                Assert.False(ws.MessageTimeline.ShareModal.IsOpen);

                await ws.SelectRoomAsync(dmRoomId).ConfigureAwait(true);
                MessageEntryViewModel[] dmMessages = [.. ws.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>()];
                Assert.Contains(dmMessages, m => m.Model.Content.ShownBody == starredEntry.Model.Content.ShownBody);
                Assert.Contains(dmMessages, static m => m.Model.Content.ShownBody == "Gửi anh xem qua nhé");

                // 6. In 1-1 Direct chat, quoting peer does NOT pre-fill @SenderName
                MessageEntryViewModel? incomingDmMsg = dmMessages.FirstOrDefault(static m => m is { IsOutgoing: false, IsInternalNote: false });
                Assert.NotNull(incomingDmMsg);
                ws.MessageComposer.ComposerText = string.Empty;
                incomingDmMsg.ReplyCommand.Execute(null);
                Assert.True(ws.MessageComposer.HasActiveQuoteReply);
                Assert.Equal(string.Empty, ws.MessageComposer.ComposerText);

                // 7. DeleteForMeCommand removes the message locally
                Guid dmMsgId = incomingDmMsg.MessageId;
                Assert.NotNull(incomingDmMsg.DeleteForMeCommand);
                incomingDmMsg.DeleteForMeCommand.Execute(null);
                Assert.DoesNotContain(ws.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>(), m => m.MessageId == dmMsgId);
            }
        }
    }

    [Fact]
    [Trait("Category", "Headless")]
    public async Task MessageBubblesShareAndDetailsModals_RenderWithoutBindingErrors()
    {
        HeadlessUnitTestSession headless = SharedHeadlessSession.Instance;
        _ = await headless.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 9, 45, 0, TimeSpan.Zero));
                AppShellViewModel shell = ShowcaseShellFactory.Create(new SynchronousUIDispatcher(), time, startInWorkspace: true);
                await using (shell.ConfigureAwait(true))
                {
                    await shell.ActiveWorkspace!.InitializeAsync().ConfigureAwait(true);
                    WorkspaceViewModel ws = shell.ActiveWorkspace;
                    MessageEntryViewModel msg = ws.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().First();

                    AppShellView view = new() { DataContext = shell };
                    Window window = new()
                    {
                        Width = 1280,
                        Height = 800,
                        Content = view,
                        Styles = { new FluentTheme() },
                    };

                    window.Show();
                    try
                    {
                        window.UpdateLayout();

                        msg.ShareCommand!.Execute(null);
                        Assert.True(ws.MessageTimeline.ShareModal.IsOpen);
                        window.UpdateLayout();
                        ws.MessageTimeline.ShareModal.CloseCommand.Execute(null);

                        msg.ViewDetailsCommand!.Execute(null);
                        Assert.True(ws.MessageTimeline.MessageDetails.IsOpen);
                        window.UpdateLayout();
                        ws.MessageTimeline.MessageDetails.CloseCommand.Execute(null);

                        ws.MessageComposer.Formatting.ToggleFormattingToolbarCommand.Execute(null);
                        Assert.True(ws.MessageComposer.Formatting.IsFormattingToolbarOpen);
                        ws.MessageComposer.PollModal.Open();
                        Assert.True(ws.MessageComposer.PollModal.IsOpen);
                        window.UpdateLayout();
                        ws.MessageComposer.PollModal.CloseCommand.Execute(null);

                        _ = ws.MessageComposer.Attachments.PrepareScreenshotAttachment()(
                            ChatAttachmentPreview.Create(Guid.Empty, "clip.png", "image/png", 8, [1, 2, 3, 4], 10, 10),
                            null);
                        Assert.True(ws.MessageComposer.Attachments.HasPendingAttachment);
                        window.UpdateLayout();
                        ws.MessageComposer.Attachments.ClearPendingAttachmentCommand.Execute(null);

                        await ws.MessageComposer.SendContactModal.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
                        Assert.True(ws.MessageComposer.SendContactModal.IsOpen);
                        window.UpdateLayout();
                        ws.MessageComposer.SendContactModal.CloseCommand.Execute(null);

                        Assert.True(view.Bounds.Width > 0);
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    [Fact]
    public void MessageRichTextTokenizer_ParsesInlineMarkdownStyles()
    {
        List<MessageTextSpan> spans = MessageRichTextTokenizer.Tokenize(
            "**bold** *italic* __under__ ~~strike~~ `code`");

        Assert.Contains(spans, static s => s.Text == "bold" && s.Style == MessageTextStyle.Bold);
        Assert.Contains(spans, static s => s.Text == "italic" && s.Style == MessageTextStyle.Italic);
        Assert.Contains(spans, static s => s.Text == "under" && s.Style == MessageTextStyle.Underline);
        Assert.Contains(spans, static s => s.Text == "strike" && s.Style == MessageTextStyle.Strikethrough);
        Assert.Contains(spans, static s => s.Text == "code" && s.Style == MessageTextStyle.Code);
    }

    [Fact]
    public async Task ComposerMediaPaste_Poll_QuickBoard_And_ContactCard_Work()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 10, 0, 0, TimeSpan.Zero));
        LocalizationService loc = new();
        InMemoryClipboardService clipboard = new();
        clipboard.ClipboardMediaFiles.Add(new PickedMediaFile
        {
            FileName = "pasted1.png",
            ContentType = "image/png",
            Data = [1, 2, 3, 4],
            ImageWidth = 100,
            ImageHeight = 80,
        });
        clipboard.ClipboardMediaFiles.Add(new PickedMediaFile
        {
            FileName = "pasted2.png",
            ContentType = "image/png",
            Data = [5, 6, 7, 8],
            ImageWidth = 120,
            ImageHeight = 90,
        });

        ShowcaseWorkspaceSession session = new(time);
        await using (session.ConfigureAwait(true))
        {
            WorkspaceViewModel ws = new(
                session,
                new SynchronousUIDispatcher(),
                loc,
                new InMemoryFilePickerService(),
                time,
                clipboardMediaProvider: () => clipboard.GetMediaFilesAsync());

            await using (ws.ConfigureAwait(true))
            {
                await ws.InitializeAsync().ConfigureAwait(true);

                // 1. Ctrl+V paste adds 2 queued images, individual remove drops to 1, send uploads & clears
                Assert.True(await ws.MessageComposer.Attachments.TryPasteMediaFromClipboardAsync().ConfigureAwait(true));
                Assert.True(ws.MessageComposer.Attachments.HasPendingAttachment);
                Assert.Equal(2, ws.MessageComposer.Attachments.PendingAttachments.Count);

                ws.MessageComposer.Attachments.PendingAttachments[0].RemoveCommand.Execute(null);
                _ = Assert.Single(ws.MessageComposer.Attachments.PendingAttachments);

                await ws.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);
                Assert.False(ws.MessageComposer.Attachments.HasPendingAttachment);
                Assert.Contains(
                    ws.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>(),
                    static m => m.AttachmentFileName == "pasted2.png");

                // 2. Poll creation sends formatted poll message
                ws.MessageComposer.OpenCreatePollCommand.Execute(null);
                Assert.True(ws.MessageComposer.PollModal.IsOpen);
                ws.MessageComposer.PollModal.Question = "Họp tuần mấy giờ?";
                ws.MessageComposer.PollModal.Options[0].Text = "09:00";
                ws.MessageComposer.PollModal.Options[1].Text = "14:00";
                await ws.MessageComposer.PollModal.ConfirmCreateCommand.ExecuteAsync(null).ConfigureAwait(true);
                Assert.False(ws.MessageComposer.PollModal.IsOpen);
                Assert.Contains(
                    ws.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>(),
                    static m => m.Model.Content.ShownBody.Contains("Họp tuần mấy giờ?", StringComparison.Ordinal));

                // 3. Quick board reminder creates board item + posts summary
                ws.MessageComposer.QuickBoardModal.OpenReminderCommand.Execute(null);
                Assert.True(ws.MessageComposer.QuickBoardModal.IsOpen);
                ws.MessageComposer.QuickBoardModal.Title = "Kiểm tra server";
                ws.MessageComposer.QuickBoardModal.Content = "Trước 17:00";
                await ws.MessageComposer.QuickBoardModal.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);
                Assert.False(ws.MessageComposer.QuickBoardModal.IsOpen);
                Assert.Contains(ws.Room.Board.Items, static b => b.Title == "Kiểm tra server");

                // 4. Send Contact Card posts formatted contact card
                await ws.MessageComposer.SendContactModal.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
                Assert.True(ws.MessageComposer.SendContactModal.IsOpen);
                Assert.NotEmpty(ws.MessageComposer.SendContactModal.Candidates);
                ws.MessageComposer.SendContactModal.Candidates[0].StartChatCommand.Execute(null);
                Assert.False(ws.MessageComposer.SendContactModal.IsOpen);
                Assert.Contains(
                    ws.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>(),
                    m => m.Model.Content.ShownBody.StartsWith(loc.ContactCardPrefix, StringComparison.Ordinal));
            }
        }
    }

    [Fact]
    public void ExternalLinkValidator_NormalizesSafeLinks_AndBlocksUnsafeSchemes()
    {
        Assert.True(ExternalLinkValidator.TryNormalizeExternalUri("https://tai-lieu.ppnsystems.vn/tien-do-thang", out Uri? httpsUri));
        Assert.Equal("https://tai-lieu.ppnsystems.vn/tien-do-thang", httpsUri?.AbsoluteUri);

        Assert.True(ExternalLinkValidator.TryNormalizeExternalUri("www.ppnsystems.vn/tien-do.", out Uri? wwwUri));
        Assert.Equal("https://www.ppnsystems.vn/tien-do", wwwUri?.AbsoluteUri);

        Assert.True(ExternalLinkValidator.TryNormalizeExternalUri("contact@ppnsystems.vn", out Uri? mailUri));
        Assert.Equal("mailto:contact@ppnsystems.vn", mailUri?.AbsoluteUri);

        Assert.False(ExternalLinkValidator.TryNormalizeExternalUri("javascript:alert(1)", out _));
        Assert.False(ExternalLinkValidator.TryNormalizeExternalUri("file:///C:/Windows/win.ini", out _));
        Assert.False(ExternalLinkValidator.TryNormalizeExternalUri("cmd://calc", out _));
    }

    [Fact]
    public async Task RichMessageTextControl_AndSharedLinks_ClickOpensExternalUri_WhilePlainTextDoesNot()
    {
        HeadlessUnitTestSession session = SharedHeadlessSession.Instance;

        _ = await session.Dispatch(
            async () =>
            {
                List<Uri> launched = [];
                ExternalUriLauncher.LaunchOverride = uri =>
                {
                    launched.Add(uri);
                    return Task.FromResult(true);
                };

                try
                {
                    FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 13, 0, 0, TimeSpan.Zero));
                    AppShellView view = new();
                    AppShellViewModel shell = ShowcaseShellFactory.Create(
                        new SynchronousUIDispatcher(),
                        time,
                        startInWorkspace: true);
                    await using (shell.ConfigureAwait(true))
                    {
                        view.DataContext = shell;
                        Window window = new()
                        {
                            Width = 1280,
                            Height = 800,
                            Content = view,
                        };
                        window.Show();
                        try
                        {
                            Dispatcher.UIThread.RunJobs();

                            WorkspaceViewModel? ws = shell.ActiveWorkspace;
                            Assert.NotNull(ws);
                            ws.MessageComposer.ComposerText = "Check https://tai-lieu.ppnsystems.vn/tien-do-thang";
                            await ws.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);
                            Dispatcher.UIThread.RunJobs();
                            AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
                            window.UpdateLayout();

                            RichMessageTextControl? richCtrl = view.GetVisualDescendants()
                                .OfType<RichMessageTextControl>()
                                .FirstOrDefault(static c => c.Spans is not null
                                    && c.Spans.Any(static s => s.Kind == MessageTextSpanKind.Link
                                        && s.Text.Contains("tai-lieu.ppnsystems.vn/tien-do-thang", StringComparison.Ordinal)));
                            Assert.NotNull(richCtrl);

                            SelectableTextBlock? textHost = richCtrl.FindControl<SelectableTextBlock>("TextHost");
                            Assert.NotNull(textHost);

                            // Derive the probe position from the link span itself so the hit-test follows the rendered wrapping at any pane width.
                            int linkStart = 0;
                            foreach (MessageTextSpan span in richCtrl.Spans!)
                            {
                                if (span.Kind == MessageTextSpanKind.Link)
                                {
                                    break;
                                }

                                linkStart += span.Text.Length;
                            }

                            Rect linkRect = textHost.TextLayout.HitTestTextPosition(linkStart + 5);
                            Point linkPoint = new(
                                linkRect.X + Math.Max(2.0, linkRect.Width * 0.5) + textHost.Padding.Left,
                                linkRect.Y + (linkRect.Height * 0.5) + textHost.Padding.Top);

                            Point linkRootPoint = textHost.TranslatePoint(linkPoint, window) ?? linkPoint;
                            Pointer pointer = new(1, PointerType.Mouse, isPrimary: true);
                            textHost.RaiseEvent(new PointerEventArgs(
                                InputElement.PointerMovedEvent,
                                textHost,
                                pointer,
                                window,
                                linkRootPoint,
                                timestamp: 1,
                                new PointerPointProperties(),
                                KeyModifiers.None));
                            Assert.Equal(StandardCursorType.Hand.ToString(), textHost.Cursor?.ToString());

                            textHost.RaiseEvent(new PointerPressedEventArgs(
                                textHost,
                                pointer,
                                window,
                                linkRootPoint,
                                timestamp: 2,
                                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed),
                                KeyModifiers.None,
                                clickCount: 1));
                            textHost.RaiseEvent(new PointerReleasedEventArgs(
                                textHost,
                                pointer,
                                window,
                                linkRootPoint,
                                timestamp: 3,
                                new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased),
                                KeyModifiers.None,
                                MouseButton.Left));

                            _ = Assert.Single(launched);
                            Assert.Equal("https://tai-lieu.ppnsystems.vn/tien-do-thang", launched[0].AbsoluteUri);

                            // Clicking plain prefix character 0 must not launch a link.
                            Rect plainRect = textHost.TextLayout.HitTestTextPosition(0);
                            Point plainPoint = new(
                                plainRect.X + 1.0 + textHost.Padding.Left,
                                plainRect.Y + (plainRect.Height * 0.5) + textHost.Padding.Top);
                            Point plainRootPoint = textHost.TranslatePoint(plainPoint, window) ?? plainPoint;
                            textHost.RaiseEvent(new PointerPressedEventArgs(
                                textHost,
                                pointer,
                                window,
                                plainRootPoint,
                                timestamp: 4,
                                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed),
                                KeyModifiers.None,
                                clickCount: 1));
                            textHost.RaiseEvent(new PointerReleasedEventArgs(
                                textHost,
                                pointer,
                                window,
                                plainRootPoint,
                                timestamp: 5,
                                new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased),
                                KeyModifiers.None,
                                MouseButton.Left));
                            _ = Assert.Single(launched);

                            // SharedLinks drawer item opens external link via OpenExternalLinkCommand.
                            SharedMediaEntryViewModel? sharedLink = ws.MessageTimeline.SharedMedia.LinksPreview
                                .FirstOrDefault(static l => l.FileName.Contains("tai-lieu.ppnsystems.vn", StringComparison.Ordinal));
                            Assert.NotNull(sharedLink);
                            sharedLink.OpenExternalLinkCommand.Execute(null);
                            Assert.Equal(2, launched.Count);
                        }
                        finally
                        {
                            window.Close();
                        }
                    }
                }
                finally
                {
                    ExternalUriLauncher.LaunchOverride = null;
                }

                return true;
            },
            default);
    }

    [Fact]
    public async Task AttachmentBubble_HidesRedundantAutoCaption_FormatsMiddleEllipsis_AndSupportsDownloadAndReveal()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 13, 15, 0, TimeSpan.Zero));
        LocalizationService loc = new();
        InMemoryFilePickerService picker = new();
        ShowcaseWorkspaceSession session = new(time);
        await using (session.ConfigureAwait(true))
        {
            WorkspaceViewModel ws = new(
                session,
                new SynchronousUIDispatcher(),
                loc,
                picker,
                time);

            await using (ws.ConfigureAwait(true))
            {
                await ws.InitializeAsync().ConfigureAwait(true);

                // 1. Send a long-named PDF file with empty composer text -> no redundant auto-caption.
                picker.NextFiles.Add(new PickedMediaFile
                {
                    FileName = "Hop_Dong_Dich_Vu_PPN_BV_Phuong_Dong_Thanh_Thai.pdf",
                    ContentType = "application/pdf",
                    Data = [0x25, 0x50, 0x44, 0x46, 0x2D],
                });
                await ws.MessageComposer.Attachments.PickAndSendFileCommand.ExecuteAsync(null).ConfigureAwait(true);
                await ws.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);

                MessageEntryViewModel pdfMsg = ws.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Last();
                Assert.False(pdfMsg.HasVisibleBodyText);
                Assert.True(pdfMsg.IsAttachmentOnlyBubble);
                Assert.Equal(0, pdfMsg.AttachmentBadgeKind);
                Assert.Equal("PDF", pdfMsg.AttachmentExtensionBadgeText);
                Assert.Contains("...", pdfMsg.AttachmentDisplayFileName, StringComparison.Ordinal);
                Assert.EndsWith(".pdf", pdfMsg.AttachmentDisplayFileName, StringComparison.Ordinal);
                Assert.Equal(loc.AttachmentOnCloudStatus, pdfMsg.AttachmentStorageStatusText);
                Assert.True(pdfMsg.HasBottomDeliveryPill);

                // 2. Open/reveal folder marks the attachment available locally.
                Assert.NotNull(pdfMsg.OpenAttachmentFolderCommand);
                await ((IAsyncRelayCommand)pdfMsg.OpenAttachmentFolderCommand).ExecuteAsync(null).ConfigureAwait(true);
                Assert.True(pdfMsg.IsAttachmentSavedLocally);
                Assert.Equal(loc.AttachmentOnDeviceStatus, pdfMsg.AttachmentStorageStatusText);
                _ = Assert.Single(picker.RevealedFiles);

                // 3. Send an image file -> badge kind 7 (IMG), bottom pill shifts to latest outgoing message.
                picker.NextImages.Add(new PickedMediaFile
                {
                    FileName = "1796359425729_86674800161655724_g7726d1.jpg",
                    ContentType = "image/jpeg",
                    Data = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A],
                    ImageWidth = 760,
                    ImageHeight = 480,
                });
                await ws.MessageComposer.Attachments.PickAndSendImageCommand.ExecuteAsync(null).ConfigureAwait(true);
                await ws.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);

                MessageEntryViewModel imgMsg = ws.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Last();
                Assert.False(imgMsg.HasVisibleBodyText);
                Assert.Equal(7, imgMsg.AttachmentBadgeKind);
                Assert.Equal("IMG", imgMsg.AttachmentExtensionBadgeText);
                Assert.True(imgMsg.ShowRenderedImagePreview);
                Assert.True(imgMsg.HasBottomDeliveryPill);
            }
        }
    }
}

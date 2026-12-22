// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.UI.Core.Localization;
using Nx.UI.Showcase;
using Nx.UI.Core.Models;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Timeline;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline;
using Xunit;

namespace Nx.UI.Tests.Composer;

/// <summary>What the composer input does when the view model, the keyboard or the clipboard asks something of it.</summary>
[Collection("Headless")]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2012:Use ValueTasks correctly", Justification = "NSubstitute arranges Task-returning calls.")]
public sealed class ComposerInputWiringHeadlessTests
{
    [Fact]
    public Task ReplyingToAMessage_FocusesTheComposer_WithTheCaretAtTheEnd()
        => RunAsync((host, clipboard) =>
        {
            TextBox input = Input(host);
            input.Text = "Xin chào";
            input.CaretIndex = 0;
            FocusElsewhere(host);

            host.Workspace.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Last().ReplyCommand.Execute(null);
            host.Pump();

            Assert.True(input.IsFocused);
            Assert.NotEmpty(input.Text!);
            Assert.Equal(input.Text!.Length, input.CaretIndex);
            return Task.CompletedTask;
        });

    [Fact]
    public Task FormatButtons_ChangeTheSelectedText_Once_AfterTheViewModelWasReplaced()
        => RunAsync(async (host, clipboard) =>
        {
            TextBox input = Input(host);
            WorkspaceViewModel other = await CreateAsync(new InMemoryClipboardService()).ConfigureAwait(true);
            await using (other.ConfigureAwait(true))
            {
                host.View.DataContext = other;
                host.Pump();
            }

            host.View.DataContext = host.Workspace;
            host.Pump();

            Select(host, "Xin chào bạn", 4, 8);
            host.Workspace.MessageComposer.Formatting.FormatBoldCommand.Execute(null);
            host.Pump();

            Assert.Equal("Xin **chào** bạn", input.Text);
            Assert.True(input.IsFocused);
            Assert.Equal("Xin **chào**".Length, input.CaretIndex);

            Select(host, "một\nhai", 5, 5);
            host.Workspace.MessageComposer.Formatting.FormatBulletListCommand.Execute(null);
            host.Pump();

            Assert.Equal("một\n- hai", input.Text);
        });

    [Fact]
    public Task AReplacedViewModel_NoLongerReachesTheTextBox()
        => RunAsync(async (host, clipboard) =>
        {
            TextBox input = Input(host);
            WorkspaceViewModel old = host.Workspace;
            WorkspaceViewModel other = await CreateAsync(new InMemoryClipboardService()).ConfigureAwait(true);
            await using (other.ConfigureAwait(true))
            {
                host.View.DataContext = other;
                host.Pump();
                Select(host, "mới", 0, 3);
                FocusElsewhere(host);

                old.MessageComposer.ComposerText = "cũ";
                old.MessageComposer.Formatting.FormatBoldCommand.Execute(null);
                old.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Last().ReplyCommand.Execute(null);
                host.Pump();

                Assert.Equal("mới", input.Text);
                Assert.False(input.IsFocused);
            }
        });

    [Fact]
    public Task ReplacingTheViewModel_EndsItsComposition()
        => RunAsync(async (host, clipboard) =>
        {
            _ = Input(host).Focus();
            Input(host).FindDescendantOfType<TextPresenter>()!.PreeditText = "chào";
            host.Pump();
            WorkspaceViewModel old = host.Workspace;
            Assert.Equal("chào", old.MessageComposer.ComposerPreeditText);
            Assert.True(old.MessageComposer.Autocomplete.ChannelMentionPicker.IsComposing);

            WorkspaceViewModel other = await CreateAsync(new InMemoryClipboardService()).ConfigureAwait(true);
            await using (other.ConfigureAwait(true))
            {
                host.View.DataContext = other;

                Assert.Equal(string.Empty, old.MessageComposer.ComposerPreeditText);
                Assert.False(old.MessageComposer.Autocomplete.ChannelMentionPicker.IsComposing);
            }
        });

    [Fact]
    public Task TheViewShownAgain_StillReportsTheCaret()
        => RunAsync((host, clipboard) =>
        {
            object? content = host.Window.Content;
            host.Window.Content = null;
            host.Pump();
            host.Window.Content = content;
            host.Pump();

            TextBox input = Input(host);
            input.Text = "Xin chào";
            input.CaretIndex = 3;
            host.Pump();

            Assert.Equal(3, host.Workspace.MessageComposer.ComposerCaretIndex);
            return Task.CompletedTask;
        });

    [Fact]
    public Task CtrlShiftX_ShowsAndHidesTheFormattingToolbar()
        => RunAsync((host, clipboard) =>
        {
            _ = Input(host).Focus();

            Press(host, Key.X, PhysicalKey.X, RawInputModifiers.Control | RawInputModifiers.Shift);
            Assert.True(host.Workspace.MessageComposer.Formatting.IsFormattingToolbarOpen);

            Press(host, Key.X, PhysicalKey.X, RawInputModifiers.Control | RawInputModifiers.Shift);
            Assert.False(host.Workspace.MessageComposer.Formatting.IsFormattingToolbarOpen);
            return Task.CompletedTask;
        });

    [Theory]
    [InlineData("image/png", "anh.png")]
    [InlineData("application/pdf", "ke-hoach.pdf")]
    public Task PastingAPictureOrAFile_AddsItToTheComposer(string contentType, string fileName)
        => RunAsync(async (host, clipboard) =>
        {
            clipboard.ClipboardMediaFiles.Add(new PickedMediaFile { FileName = fileName, ContentType = contentType, Data = [1, 2, 3], ImageWidth = 4, ImageHeight = 4 });
            await host.Window.Clipboard!.SetTextAsync("không được dán").ConfigureAwait(true);
            Select(host, "giữ nguyên", 0, 0);

            Press(host, Key.V, PhysicalKey.V, RawInputModifiers.Control);

            Assert.Equal([fileName], host.Workspace.MessageComposer.Attachments.PendingAttachments.Select(static a => a.FileName));
            Assert.Equal("giữ nguyên", Input(host).Text);
        });

    [Fact]
    public Task PastingPlainText_ReplacesTheSelectionInTheTextBox_AndAddsNoAttachment()
        => RunAsync(async (host, clipboard) =>
        {
            await host.Window.Clipboard!.SetTextAsync("chào").ConfigureAwait(true);
            Select(host, "Xin abc bạn", 4, 7);

            Press(host, Key.V, PhysicalKey.V, RawInputModifiers.Control);

            Assert.Equal("Xin chào bạn", Input(host).Text);
            Assert.Equal("Xin chào bạn", host.Workspace.MessageComposer.ComposerText);
            Assert.Equal("Xin chào".Length, Input(host).CaretIndex);
            Assert.Empty(host.Workspace.MessageComposer.Attachments.PendingAttachments);
        });

    [Fact]
    public Task FocusingTheComposer_OffersTheLinkOnTheClipboard()
        => RunAsync((host, clipboard) =>
        {
            host.Workspace.ApplyPreferences(new UserPreferences { SuggestClipboardLinks = true });
            FocusElsewhere(host);
            clipboard.ClipboardText = "xem https://example.com/a nhé";
            host.Pump();
            Assert.False(host.Workspace.MessageComposer.ClipboardLink.HasSuggestedClipboardLink);

            _ = Input(host).Focus();
            host.Pump();

            Assert.Contains(
                host.View.GetVisualDescendants().OfType<TextBlock>(),
                static t => t.IsEffectivelyVisible && t.Text == "https://example.com/a");
            return Task.CompletedTask;
        });

    [Fact]
    public async Task ArrowKeys_ScrollTheMentionList_ToTheHighlightedMember()
    {
        ChannelRecallMenuTimelineTests.Harness harness = await ChannelRecallMenuTimelineTests.Harness
            .CreateAsync(ChannelRecallMenuTimelineTests.Own(), ChannelKind.ZaloPersonal, group: true).ConfigureAwait(true);
        List<GroupParticipantItem> members = [.. Enumerable.Range(0, 30).Select(static i => new GroupParticipantItem("uid-" + i, "Thành viên " + i, DateTimeOffset.UnixEpoch.AddMinutes(-i)))];
        _ = harness.Session.GroupParticipantClient!.GetAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new GroupParticipantList(OpStatus.Ok, members.Count, false, members)));
        await ConversationViewHost.RunAsync(harness.Vm, host =>
        {
            _ = Input(host).Focus();
            host.Window.KeyTextInput("@");
            host.Pump();
            ListBox list = host.Find<ListBox>("ChannelMentionList");
            int count = harness.Vm.MessageComposer.Autocomplete.ChannelMentionPicker.Candidates.Count;

            // Up from the first row wraps to the last, which starts out of sight.
            Press(host, Key.Up, PhysicalKey.ArrowUp, RawInputModifiers.None);

            ScrollViewer scroll = list.GetVisualDescendants().OfType<ScrollViewer>().First();
            Control row = Assert.IsType<ListBoxItem>(list.ContainerFromIndex(count - 1));
            double top = row.TranslatePoint(default, scroll)!.Value.Y;
            Assert.True(scroll.Extent.Height > scroll.Viewport.Height);
            Assert.InRange(top, -1, scroll.Viewport.Height - row.Bounds.Height + 1);
            return Task.CompletedTask;
        }).ConfigureAwait(true);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Reliability",
        "CA2000:Dispose objects before losing scope",
        Justification = "The view host disposes the view model on the headless thread.")]
    private static async Task RunAsync(Func<ConversationViewHost, InMemoryClipboardService, Task> body)
    {
        InMemoryClipboardService clipboard = new();
        WorkspaceViewModel workspace = await CreateAsync(clipboard).ConfigureAwait(true);
        await ConversationViewHost.RunAsync(workspace, host => body(host, clipboard)).ConfigureAwait(true);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Reliability",
        "CA2000:Dispose objects before losing scope",
        Justification = "Ownership of the session transfers to the WorkspaceViewModel.")]
    private static async Task<WorkspaceViewModel> CreateAsync(InMemoryClipboardService clipboard)
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));
        WorkspaceViewModel workspace = new(
            new ShowcaseWorkspaceSession(time),
            new SynchronousUIDispatcher(),
            new LocalizationService(),
            new InMemoryFilePickerService(),
            time,
            clipboardTextProvider: () => clipboard.GetTextAsync(),
            clipboardMediaProvider: () => clipboard.GetMediaFilesAsync());
        await workspace.InitializeAsync().ConfigureAwait(true);
        return workspace;
    }

    private static TextBox Input(ConversationViewHost host) => host.Find<TextBox>("ComposerInput");

    private static void Select(ConversationViewHost host, string text, int start, int end)
    {
        TextBox input = Input(host);
        _ = input.Focus();
        input.Text = text;
        host.Pump();
        input.CaretIndex = end;
        input.SelectionStart = start;
        input.SelectionEnd = end;
        host.Pump();
    }

    private static void FocusElsewhere(ConversationViewHost host)
    {
        Button button = host.View.GetVisualDescendants().OfType<Button>().First(static b => b.IsEffectivelyVisible && b.IsEffectivelyEnabled && b.Focusable);
        _ = button.Focus();
        host.Pump();
        Assert.False(Input(host).IsFocused);
    }

    private static void Press(ConversationViewHost host, Key key, PhysicalKey physical, RawInputModifiers modifiers)
    {
        host.Window.KeyPress(key, modifiers, physical, null);
        host.Pump();
    }
}

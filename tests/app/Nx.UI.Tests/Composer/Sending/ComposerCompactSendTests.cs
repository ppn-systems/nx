// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Reactive;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Components.Views.Shell;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Composer;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Composer.Sending;

/// <summary>The compact composer row, and Send while the IME still holds the last word as preedit.</summary>
[Collection("Headless")]
public sealed class ComposerCompactSendTests
{
    [Theory]
    [InlineData(360)]
    [InlineData(540)]
    public Task CompactComposer_Empty_ShowsMoreAndPhotoOnly(int width)
        => RunAsync(width, c =>
        {
            Assert.True(c.Workspace.Navigation.IsCompactLayout);
            Assert.True(c.More.IsVisible);
            Assert.True(c.Photo.IsVisible);
            Assert.False(c.CompactSend.IsVisible);
            Assert.DoesNotContain(
                c.CompactSend.GetVisualParent()!.GetVisualDescendants().OfType<Button>(),
                b => ReferenceEquals(b.Command, c.Workspace.MessageComposer.Attachments.PickAndSendFileCommand));
            c.Capture("empty");
            return Task.CompletedTask;
        });

    [Theory]
    [InlineData(360)]
    [InlineData(540)]
    public Task CompactComposer_WithText_ShowsOnlySend(int width)
        => RunAsync(width, c =>
        {
            c.Workspace.MessageComposer.ComposerText = "Xin chào";
            c.Render();

            Assert.False(c.More.IsVisible);
            Assert.False(c.Photo.IsVisible);
            Assert.True(c.CompactSend.IsVisible);
            Assert.True(c.CompactSend.IsEffectivelyEnabled);
            c.Capture("text");
            return Task.CompletedTask;
        });

    [Theory]
    [InlineData(360)]
    [InlineData(540)]
    public Task CompactComposer_WithPreeditOnly_ShowsEnabledSend(int width)
        => RunAsync(width, c =>
        {
            c.Compose("chào");

            Assert.False(c.More.IsVisible);
            Assert.False(c.Photo.IsVisible);
            Assert.True(c.CompactSend.IsVisible);
            Assert.True(c.CompactSend.IsEffectivelyEnabled);
            Assert.True(string.IsNullOrEmpty(c.Input.Text));
            c.Capture("preedit");
            return Task.CompletedTask;
        });

    [Fact]
    public Task CompactComposer_TextTooLong_ShowsDisabledSend()
        => RunAsync(360, c =>
        {
            c.Workspace.MessageComposer.ComposerText = new string('a', ComposerLimits.ChatBodyUtf8Bytes);
            c.Render();
            Assert.True(c.CompactSend.IsEffectivelyEnabled);

            c.Compose("b");

            Assert.False(c.More.IsVisible);
            Assert.False(c.Photo.IsVisible);
            Assert.True(c.CompactSend.IsVisible);
            Assert.False(c.CompactSend.IsEffectivelyEnabled);
            return Task.CompletedTask;
        });

    [Fact]
    public Task CompactComposer_TypingClosesToolPanel()
        => RunAsync(360, c =>
        {
            c.Workspace.MessageComposer.Panels.ToggleMobileToolsCommand.Execute(null);
            c.Render();
            Assert.True(c.Workspace.MessageComposer.Panels.IsMobileToolsPanelVisible);

            c.Compose("x");
            Assert.False(c.Workspace.MessageComposer.Panels.IsMobileToolsPanelVisible);

            c.Compose(string.Empty);
            c.Workspace.MessageComposer.Panels.ToggleMobileStickerCommand.Execute(null);
            c.Workspace.MessageComposer.ComposerText = "🙂";
            c.Render();
            Assert.True(c.Workspace.MessageComposer.Panels.IsMobileStickerPanelVisible);
            return Task.CompletedTask;
        });

    [Theory]
    [InlineData(360, "Xin ", 4, 4, "chào", "Xin chào")]
    [InlineData(360, "Xin bạn", 4, 4, "chào ", "Xin chào bạn")]
    [InlineData(360, "Xin abc bạn", 4, 7, "chào", "Xin chào bạn")]
    [InlineData(360, "", 0, 0, "chào", "chào")]
    [InlineData(1100, "Xin bạn", 4, 4, "chào ", "Xin chào bạn")]
    public Task Send_WithPreedit_SendsCommittedTextOnce_AndLeavesComposerEmpty(
        int width, string text, int selectionStart, int selectionEnd, string preedit, string expected)
        => RunAsync(width, c =>
        {
            _ = c.Input.Focus();
            c.Workspace.MessageComposer.ComposerText = text;
            c.Render();
            c.Input.CaretIndex = selectionEnd;
            c.Input.SelectionStart = selectionStart;
            c.Input.SelectionEnd = selectionEnd;
            c.Compose(preedit);

            // The input method keeps its own copy of the composition while the composer has focus, so the
            // committed text must be written only after focus has left it (which ends that copy).
            List<bool> focusedAtCommit = [];
            using IDisposable watch = c.Input.GetObservable(TextBox.TextProperty).Subscribe(new AnonymousObserver<string?>(value =>
            {
                if (value == expected)
                {
                    focusedAtCommit.Add(c.Input.IsFocused);
                }
            }));

            c.Click(width < 700 ? c.CompactSend : c.DesktopSend);

            Assert.Equal([false], focusedAtCommit);
            Assert.Equal(1, c.SentCount(expected));
            Assert.True(string.IsNullOrEmpty(c.Input.Text));
            Assert.True(string.IsNullOrEmpty(c.Presenter.PreeditText));
            Assert.False(c.Workspace.MessageComposer.HasComposerContent);
            Assert.True(c.Input.IsFocused);
            return Task.CompletedTask;
        });

    [Fact]
    public Task Send_WithoutPreedit_KeepsFocusInComposer()
        => RunAsync(360, c =>
        {
            _ = c.Input.Focus();
            c.Workspace.MessageComposer.ComposerText = "Xin chào";
            c.Render();

            c.Click(c.CompactSend);

            Assert.Equal(1, c.SentCount("Xin chào"));
            Assert.True(c.Input.IsFocused);
            return Task.CompletedTask;
        });

    [Theory]
    [InlineData("CompactReplyModeNote", "chào")]
    [InlineData("CompactReplyModeCustomer", "chào")]
    [InlineData("BackToNewestButton", "chào")]
    // The photo button is there only while nothing is written or composed.
    [InlineData("CompactPhotoButton", "")]
    public Task ATapBesideTheInput_KeepsFocusAndTheWordBeingComposed(string name, string preedit)
        => RunAsync(360, c =>
        {
            c.Workspace.SwitchSectionCommand.Execute(WorkspaceSection.Omnichannel);
            c.Render();
            c.Workspace.ConversationList.SelectedConversation = c.Workspace.ConversationList.Conversations[0];
            c.Render();
            c.Workspace.MessageTimeline.UpdateScrollAtBottom(isAtBottom: false, isFar: true);
            _ = c.Input.Focus();
            c.Render();
            c.Compose(preedit);

            Button button = c.Named(name);
            Assert.True(button.IsEffectivelyVisible, $"{name} is not on screen.");
            c.Click(button);

            Assert.True(c.Input.IsFocused, $"{name} took the focus.");
            Assert.Equal(preedit, c.Presenter.PreeditText ?? string.Empty);
            return Task.CompletedTask;
        });

    [Fact]
    public Task DesktopSend_WithPreeditOnly_IsEnabled()
        => RunAsync(1100, c =>
        {
            Assert.False(c.Workspace.Navigation.IsCompactLayout);
            Assert.False(c.DesktopSend.IsEffectivelyEnabled);

            c.Compose("chào");

            Assert.True(c.DesktopSend.IsEffectivelyEnabled);
            return Task.CompletedTask;
        });

    [Theory]
    [InlineData(360)]
    [InlineData(1100)]
    public Task Composer_InBothLayouts_ShowsWhatItsPartsHold(int width)
        => RunAsync(width, c =>
        {
            MessageComposerViewModel composer = c.Workspace.MessageComposer;
            Assert.False(c.IsShown(composer.Formatting.FormatBoldCommand));
            Assert.False(c.IsShown(composer.Attachments.ClearPendingAttachmentCommand));

            composer.Formatting.ToggleFormattingToolbarCommand.Execute(null);
            ChatAttachmentPreview preview = ChatAttachmentPreview.Create(Guid.Empty, "plan.pdf", "application/pdf", 10);
            Assert.True(composer.Attachments.PrepareScreenshotAttachment()(preview, null));
            c.Render();

            Assert.True(c.IsShown(composer.Formatting.FormatBoldCommand));
            Assert.True(c.IsShown(composer.Attachments.ClearPendingAttachmentCommand));
            return Task.CompletedTask;
        });

    private static async Task RunAsync(int width, Func<Context, Task> body)
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));
                AppShellView view = new();
                AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), time, startInWorkspace: true);
                await using (shell.ConfigureAwait(true))
                {
                    view.DataContext = shell;
                    Window window = HeadlessWindows.Track(new Window
                    {
                        Width = width,
                        Height = 780,
                        Content = view,
                        RequestedThemeVariant = ThemeVariant.Light,
                    });
                    window.Show();
                    try
                    {
                        AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
                        await body(new Context(window, view, shell.ActiveWorkspace!)).ConfigureAwait(true);
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            default).ConfigureAwait(true);

    private sealed class Context(Window window, AppShellView view, WorkspaceViewModel workspace)
    {
        public WorkspaceViewModel Workspace => workspace;

        public TextBox Input => this.Find<TextBox>("ComposerInput");

        public TextPresenter Presenter => this.Input.FindDescendantOfType<TextPresenter>()!;

        public Button More => this.Find<Button>("MobileMoreToolsButton");

        public Button Photo => this.Find<Button>("CompactPhotoButton");

        public Button CompactSend => this.Find<Button>("CompactSendButton");

        public Button DesktopSend => this.Find<Button>("DesktopSendButton");

        public Button Named(string name) => this.Find<Button>(name);

        public bool IsShown(ICommand command)
            => view.GetVisualDescendants().OfType<Button>().Any(b => ReferenceEquals(b.Command, command) && b.IsEffectivelyVisible);

        public void Render()
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
            window.UpdateLayout();
        }

        /// <summary>Sets the preedit the way an input method does, without touching <see cref="TextBox.Text"/>.</summary>
        public void Compose(string preedit)
        {
            this.Presenter.PreeditText = preedit;
            this.Render();
        }

        /// <summary>A real pointer click, so focus moves (or not) exactly as it would for a user.</summary>
        public void Click(Button button)
        {
            Point centre = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
            window.MouseDown(centre, MouseButton.Left);
            window.MouseUp(centre, MouseButton.Left);
            this.Render();
        }

        public int SentCount(string body)
            => workspace.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Count(m => m.Model.Content.ShownBody == body);

        /// <summary>Writes the frame for review when <c>NX_UI_SCREENSHOT_DIR</c> is set.</summary>
        public void Capture(string state)
        {
            string? directory = Environment.GetEnvironmentVariable("NX_UI_SCREENSHOT_DIR");
            if (string.IsNullOrEmpty(directory))
            {
                return;
            }

            using WriteableBitmap? frame = window.CaptureRenderedFrame();
            frame?.Save(System.IO.Path.Combine(directory, $"composer-{state}-{(int)window.Width}.png"), PngBitmapEncoderOptions.Default);
        }

        private T Find<T>(string name)
            where T : Control
            => view.GetVisualDescendants().OfType<T>().First(c => c.Name == name);
    }
}

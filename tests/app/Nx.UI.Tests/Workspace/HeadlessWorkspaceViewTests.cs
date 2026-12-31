// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Components.Behaviors;
using Nx.UI.Components.Controls;
using Nx.UI.Components.Services;
using Nx.UI.Components.Views;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace.Timeline;
using Xunit;

namespace Nx.UI.Tests.Workspace;

[Collection("Headless")]
public sealed class HeadlessWorkspaceViewTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 17, 13, 30, 0, TimeSpan.Zero);

    [Fact]
    public async Task CaptureShortcuts_StagePngSnapshots_AndTheCleanOneCloaksTheWindow()
    {
        string captureDir = Path.Combine(Path.GetTempPath(), $"nx-captures-{Guid.NewGuid():N}");
        VisualScreenCaptureService? captureService = null;
        try
        {
            await RunAsync(
                view => captureService = new VisualScreenCaptureService(view, captureDir, new FakeTimeProvider(s_now)),
                async (view, shell) =>
                {
                    WorkspaceView workspaceView = view.GetVisualDescendants().OfType<WorkspaceView>().First();

                    workspaceView.RaiseEvent(Press(Key.S, KeyModifiers.Control | KeyModifiers.Alt));
                    await UntilAsync(() => shell.ActiveWorkspace!.MessageComposer.Attachments.HasPendingAttachment).ConfigureAwait(true);
                    shell.ActiveWorkspace!.MessageComposer.Attachments.ClearPendingAttachmentCommand.Execute(null);

                    workspaceView.RaiseEvent(Press(Key.A, KeyModifiers.Control | KeyModifiers.Alt));
                    await UntilAsync(() => shell.ActiveWorkspace!.MessageComposer.Attachments.HasPendingAttachment).ConfigureAwait(true);
                    Assert.Equal(1, captureService!.CleanCaptureWindowCloakCount);
                    Assert.Equal(2, Directory.GetFiles(captureDir, "*.png").Length);
                }).ConfigureAwait(true);
        }
        finally
        {
            if (Directory.Exists(captureDir))
            {
                Directory.Delete(captureDir, recursive: true);
            }
        }
    }

    [Fact]
    public Task RoomSwitching_FollowsTheList_KeepsTheDraft_AndTheRailHoldsTheOrganization()
        => RunAsync(null, (view, shell) =>
        {
            ConversationListView list = view.GetVisualDescendants().OfType<ConversationListView>().First();
            ListBox rooms = list.GetVisualDescendants().OfType<ListBox>().First();

            Guid firstRoomId = shell.ActiveWorkspace!.Room.ActiveRoomId;
            shell.ActiveWorkspace.MessageComposer.ComposerText = "Draft test";
            for (int idx = 1; idx < shell.ActiveWorkspace.ConversationList.Conversations.Count; idx++)
            {
                rooms.SelectedIndex = idx;
                Pump(2);
                Assert.Equal(shell.ActiveWorkspace.ConversationList.Conversations[idx].RoomId, shell.ActiveWorkspace.Room.ActiveRoomId);
                Assert.Contains(shell.ActiveWorkspace.Room.ActiveRoomTitle, shell.ActiveWorkspace.MessageComposer.ComposerWatermark, StringComparison.Ordinal);
            }

            rooms.SelectedIndex = 0;
            Pump(2);
            Assert.Equal(firstRoomId, shell.ActiveWorkspace.Room.ActiveRoomId);
            Assert.Equal("Draft test", shell.ActiveWorkspace.MessageComposer.ComposerText);

            // The theme is set by DynamicResource: a renamed or missing resource leaves null without an error.
            Button avatarButton = view.GetVisualDescendants().OfType<Button>().First(static b => b.Name == "AvatarMenuButton");
            Assert.NotNull(avatarButton.GetVisualDescendants().OfType<AvatarBadgeControl>().FirstOrDefault());
            Assert.NotNull(Assert.IsType<Flyout>(avatarButton.Flyout).FlyoutPresenterTheme);

            Assert.DoesNotContain(
                list.GetVisualDescendants().OfType<TextBlock>(),
                tb => string.Equals(tb.Text, shell.ActiveOrganizationName, StringComparison.Ordinal));
            Assert.Equal(
                [ConversationFilterKind.All, ConversationFilterKind.Unread],
                shell.ActiveWorkspace.ConversationList.FilterTabs.Select(static t => t.Kind));
            return Task.CompletedTask;
        });

    [Fact]
    public Task Composer_EnterWhileTheInputMethodComposes_DoesNotSend()
        => RunAsync(null, (view, shell) =>
        {
            TextBox composerInput = view.GetVisualDescendants().OfType<TextBox>().First(static tb => tb.Name == "ComposerInput");
            TextPresenter presenter = composerInput.FindDescendantOfType<TextPresenter>()!;
            int Sent() => shell.ActiveWorkspace!.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Count();
            KeyEventArgs Enter()
            {
                KeyEventArgs enter = Press(Key.Enter, KeyModifiers.None);
                ComposerKeyboardBehavior.HandleComposerKeyDown(
                    composerInput,
                    enter,
                    shell.ActiveWorkspace!.MessageComposer.SendMessageCommand,
                    shell.ActiveWorkspace.MessageComposer.CancelQuoteReplyCommand);
                return enter;
            }

            int beforeCount = Sent();
            shell.ActiveWorkspace!.MessageComposer.ComposerText = "Tieng Viet";
            presenter.PreeditText = "viê";
            Assert.False(Enter().Handled);
            Assert.Equal(beforeCount, Sent());

            presenter.PreeditText = string.Empty;
            Assert.True(Enter().Handled);
            Assert.Equal(beforeCount + 1, Sent());
            return Task.CompletedTask;
        });

    private static KeyEventArgs Press(Key key, KeyModifiers modifiers)
        => new() { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers };

    // The shell on the Showcase workspace, shown in a wide window.
    private static async Task RunAsync(Func<AppShellView, IScreenCaptureService>? capture, Func<AppShellView, AppShellViewModel, Task> body)
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                AppShellView view = new();
                AppShellViewModel shell = ShowcaseShellFactory.Create(
                    new SynchronousUIDispatcher(),
                    new FakeTimeProvider(s_now),
                    screenCaptureService: capture?.Invoke(view));
                await using (shell.ConfigureAwait(true))
                {
                    view.DataContext = shell;
                    Window window = HeadlessWindows.Track(new Window { Width = 1320, Height = 840, Content = view });
                    try
                    {
                        window.Show();
                        Pump(3);
                        await body(view, shell).ConfigureAwait(true);
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            System.Threading.CancellationToken.None).ConfigureAwait(true);
    }

    // A screen capture writes a real file, so what it leaves behind is waited for, within a bound.
    private static async Task UntilAsync(Func<bool> done)
    {
        Stopwatch waited = Stopwatch.StartNew();
        Pump(2);
        while (!done() && waited.Elapsed < TimeSpan.FromSeconds(10))
        {
            await Task.Delay(10).ConfigureAwait(true);
            Pump(1);
        }

        Assert.True(done());
    }

    // A render tick alone does not run the posted layout and binding jobs.
    private static void Pump(int frames)
    {
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(frames);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    }
}

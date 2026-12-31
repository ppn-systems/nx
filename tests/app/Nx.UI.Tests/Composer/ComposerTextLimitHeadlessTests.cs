// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Components.Views.Shell;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Composer;
using Nx.UI.ViewModels.Workspace.Composer.Panels;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Composer;

/// <summary>A reply longer than the platform of the conversation takes is refused in the composer, before it is sent.</summary>
[Collection("Headless")]
public sealed class ComposerTextLimitHeadlessTests
{
    private static readonly Guid s_zalo = Guid.Parse("01930000-0000-7000-8000-000000002001");
    private static readonly Guid s_facebook = Guid.Parse("01930000-0000-7000-8000-000000002002");

    private const string TwoThousandNotice = "Tin nhắn quá dài: tối đa 2000 ký tự.";

    [Fact]
    public Task Facebook_SendsTwoThousandCharacters_AndRefusesOneMore_ByButtonAndEnter()
        => RunAsync(s_facebook, async c =>
        {
            string fits = new('a', 2000);
            c.Type(fits);
            Assert.True(c.Send.IsEffectivelyEnabled);
            Assert.False(c.Notice.IsEffectivelyVisible);

            string tooLong = fits + "b";
            c.Type(tooLong);
            Assert.False(c.Send.IsEffectivelyEnabled);
            Assert.True(c.Notice.IsEffectivelyVisible);
            Assert.Equal(TwoThousandNotice, c.Notice.Text);

            c.PressEnter();
            await c.Composer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);
            c.Render();
            Assert.Equal(tooLong, c.Input.Text);
            Assert.Equal(0, c.SentCount(tooLong));

            c.Type(fits);
            c.PressEnter();
            Assert.Equal(1, c.SentCount(fits));
            Assert.True(string.IsNullOrEmpty(c.Input.Text));
        });

    [Fact]
    public Task Zalo_KeepsTheGeneralLimit()
        => RunAsync(s_zalo, c =>
        {
            c.Type(new string('a', 4000));
            Assert.True(c.Send.IsEffectivelyEnabled);
            Assert.False(c.Notice.IsEffectivelyVisible);

            c.Type(new string('a', 4001));
            Assert.False(c.Send.IsEffectivelyEnabled);
            Assert.Equal("Tin nhắn quá dài: tối đa 4000 ký tự.", c.Notice.Text);
            return Task.CompletedTask;
        });

    [Fact]
    public Task AnExpandedEmojiShortcut_IsHeldToTheSameBounds()
        => RunAsync(s_facebook, c =>
        {
            c.Composer.SendOnEnter = true;
            c.Workspace.ApplyPreferences(new UserPreferences { EnableEmojiShortcuts = true });

            string tooLong = new string('a', 1999) + ":)";
            c.Type(tooLong);
            Assert.False(c.Send.IsEffectivelyEnabled);
            c.PressEnter();
            Assert.Equal(tooLong, c.Input.Text);

            c.Type(new string('a', 1998) + ":)");
            Assert.True(c.Send.IsEffectivelyEnabled);
            c.PressEnter();
            Assert.Equal(1, c.SentCount(new string('a', 1998) + "\U0001F60A"));
            return Task.CompletedTask;
        });

    [Fact]
    public Task AQuickReplyThatDoesNotFit_GoesInWhole_AndIsRefusedThere()
        => RunAsync(s_facebook, c =>
        {
            string reply = new('q', 2001);
            QuickReplyLibraryViewModel library = c.Composer.QuickReplyLibrary;
            library.Rebuild([new QuickReplyTemplate("/dai", "Dài", reply)]);

            library.QuickReplyEntries[0].InsertCommand.Execute(null);
            c.Render();

            Assert.Equal(reply, c.Input.Text);
            Assert.False(c.Send.IsEffectivelyEnabled);
            Assert.Equal(TwoThousandNotice, c.Notice.Text);
            return Task.CompletedTask;
        });

    [Fact]
    public Task ANoteKeepsTheGeneralLimit_AndEachSwitchJudgesTheTextAgain()
        => RunAsync(s_facebook, c =>
        {
            string text = new('n', 3000);
            c.Type(text);
            Assert.False(c.Send.IsEffectivelyEnabled);
            Assert.True(c.Notice.IsEffectivelyVisible);

            c.Composer.SetInternalNoteModeCommand.Execute(null);
            c.Render();
            Assert.True(c.Send.IsEffectivelyEnabled);
            Assert.False(c.Notice.IsEffectivelyVisible);

            c.Composer.SetPublicReplyModeCommand.Execute(null);
            c.Render();
            Assert.False(c.Send.IsEffectivelyEnabled);
            Assert.True(c.Notice.IsEffectivelyVisible);

            c.Composer.SetInternalNoteModeCommand.Execute(null);
            c.Render();
            c.PressEnter();
            Assert.Equal(1, c.SentCount(text));
            return Task.CompletedTask;
        });

    [Fact]
    public Task AnotherConversationWithAShorterLimit_JudgesTheSameTextAgain()
        => RunAsync(s_zalo, async c =>
        {
            // Both conversations hold the same draft, so nothing about the text changes with the room.
            string text = new('t', 3000);
            c.Type(text);
            await c.OpenAsync(s_facebook).ConfigureAwait(true);
            c.Type(text);

            await c.OpenAsync(s_zalo).ConfigureAwait(true);
            Assert.Equal(text, c.Input.Text);
            Assert.True(c.Send.IsEffectivelyEnabled);
            Assert.False(c.Notice.IsEffectivelyVisible);

            await c.OpenAsync(s_facebook).ConfigureAwait(true);
            Assert.Equal(text, c.Input.Text);
            Assert.False(c.Send.IsEffectivelyEnabled);
            Assert.True(c.Notice.IsEffectivelyVisible);
            Assert.Equal(TwoThousandNotice, c.Notice.Text);
        });

    [Fact]
    public Task AWordBeingComposed_CountsTowardsTheLimit()
        => RunAsync(s_facebook, c =>
        {
            c.Type(new string('a', 2000));
            _ = c.Input.Focus();
            c.Input.CaretIndex = 2000;

            c.Compose("b");

            Assert.False(c.Send.IsEffectivelyEnabled);
            Assert.True(c.Notice.IsEffectivelyVisible);
            return Task.CompletedTask;
        });

    private static async Task RunAsync(Guid room, Func<Context, Task> body)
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
                        Width = 1100,
                        Height = 780,
                        Content = view,
                        RequestedThemeVariant = ThemeVariant.Light,
                    });
                    window.Show();
                    try
                    {
                        AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
                        Context context = new(window, view, shell.ActiveWorkspace!);
                        await context.Workspace.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
                        await context.OpenAsync(room).ConfigureAwait(true);
                        await body(context).ConfigureAwait(true);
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

        public MessageComposerViewModel Composer => workspace.MessageComposer;

        public TextBox Input => this.Find<TextBox>("ComposerInput");

        public Button Send => this.Find<Button>("DesktopSendButton");

        public TextBlock Notice => this.Find<TextBlock>("TextLimitNotice");

        public async Task OpenAsync(Guid room)
        {
            await workspace.SelectRoomAsync(room).ConfigureAwait(true);
            this.Render();
        }

        public void Type(string text)
        {
            this.Input.Text = text;
            this.Render();
        }

        public void Compose(string preedit)
        {
            this.Input.FindDescendantOfType<TextPresenter>()!.PreeditText = preedit;
            this.Render();
        }

        public void PressEnter()
        {
            this.Input.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            this.Render();
        }

        public void Render()
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
            window.UpdateLayout();
        }

        public int SentCount(string body)
            => workspace.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Count(m => m.Model.Content.ShownBody == body);

        private T Find<T>(string name)
            where T : Control
            => view.GetVisualDescendants().OfType<T>().First(c => c.Name == name);
    }
}

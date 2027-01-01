// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Components.Views.Timeline;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Timeline;

[Collection("Headless")]
public sealed class HeadlessTypingLabelViewTests
{
    [Fact]
    public async Task ConversationTimelineView_ShowsTypingLabel_WhenPeerTypes_AndHidesItAfterStop()
    {
        HeadlessUnitTestSession headless = SharedHeadlessSession.Instance;
        (bool shown, string? text, string expected, bool hidden) = await headless.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero));
                AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), time, startInWorkspace: false);
                await using (shell.ConfigureAwait(true))
                {
                    FakeWorkspaceSession session = new(time);
                    await using (session.ConfigureAwait(true))
                    {
                        await shell.AttachSessionAsync(session).ConfigureAwait(true);
                        WorkspaceViewModel vm = shell.ActiveWorkspace!;
                        Guid room = vm.ConversationList.Conversations.First(static c => c.RoomId != Guid.Empty).RoomId;
                        await vm.SelectRoomAsync(room).ConfigureAwait(true);
                        Guid peer = vm.Room.RoomMembers.Entries.First(m => m.MemberId != vm.Account.MemberId).MemberId;

                        ConversationTimelineView view = new() { DataContext = vm };
                        Window window = HeadlessWindows.Track(new Window { Width = 900, Height = 700, Content = view, RequestedThemeVariant = ThemeVariant.Light });
                        window.Show();

                        session.FakePresence.RaiseTyping(room, peer, true);
                        Dispatcher.UIThread.RunJobs();
                        TextBlock label = view.GetVisualDescendants().OfType<TextBlock>().First(static t => t.Name == "TypingIndicatorLabel");
                        bool visible = label.IsVisible && !string.IsNullOrEmpty(label.Text);
                        string? value = label.Text;
                        string expectedText = vm.Room.Presence.TypingLabel;

                        session.FakePresence.RaiseTyping(room, peer, false);
                        Dispatcher.UIThread.RunJobs();
                        return (visible, value, expectedText, !label.IsVisible);
                    }
                }
            },
            CancellationToken.None).ConfigureAwait(true);

        Assert.True(shown);
        Assert.False(string.IsNullOrEmpty(expected));
        Assert.Equal(expected, text);
        Assert.True(hidden);
    }
}

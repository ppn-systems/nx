// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NSubstitute;
using Nx.UI.Components.Views;
using Nx.UI.Core.Models;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Composer;

/// <summary>A workspace already on screen with no room open, as a new account sees it, then gets its first chat.</summary>
[Collection("Headless")]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2012:Use ValueTasks correctly", Justification = "NSubstitute arranges Task-returning calls.")]
public sealed class FirstChatComposerHeadlessTests
{
    [Fact]
    public async Task TheFirstDirectChat_ShowsTheMessageBox_AndClosingTheLastRoomHidesIt()
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                Guid peer = Guid.Parse("01930000-0000-7000-8000-000000000009");
                ConversationRoomItem direct = EmptyListSession.Chat("Lan", 1) with { Kind = ConversationKind.Direct, PeerMemberId = peer };
                EmptyListSession session = new();
                _ = session.Session.OpenDirectConversationAsync(peer, Arg.Any<CancellationToken>())
                    .Returns(Task.FromResult<ConversationRoomItem?>(direct));
                AppShellViewModel shell = ShowcaseShellFactory.Create(new SynchronousUIDispatcher(), startInWorkspace: false);
                await using (shell.ConfigureAwait(true))
                {
                    await shell.AttachSessionAsync(session.Session).ConfigureAwait(true);
                    WorkspaceViewModel workspace = Assert.IsType<WorkspaceViewModel>(shell.ActiveWorkspace);
                    AppShellView view = new() { DataContext = shell };
                    Window window = HeadlessWindows.Track(new Window { Width = 1320, Height = 840, Content = view });
                    window.Show();
                    try
                    {
                        Pump();
                        Assert.False(workspace.Room.HasSelectedRoom);
                        Assert.False(Input(view)?.IsEffectivelyVisible ?? false);

                        await workspace.OpenDirectConversationWithMemberAsync(peer).ConfigureAwait(true);
                        Pump();

                        TextBox input = Assert.IsType<TextBox>(Input(view));
                        Assert.True(input.IsEffectivelyVisible);
                        _ = input.Focus();
                        window.KeyTextInput("xin chào");
                        Pump();
                        Assert.Equal("xin chào", workspace.MessageComposer.ComposerText);

                        session.Session.RoomRemoved += Raise.Event<Action<Guid, bool>>(direct.RoomId, false);
                        Pump();

                        Assert.False(workspace.Room.HasSelectedRoom);
                        Assert.False(input.IsEffectivelyVisible);
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            CancellationToken.None);

    private static TextBox? Input(Control view)
        => view.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(static t => t.Name == "ComposerInput");

    private static void Pump()
    {
        for (int i = 0; i < 8; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        }
    }
}

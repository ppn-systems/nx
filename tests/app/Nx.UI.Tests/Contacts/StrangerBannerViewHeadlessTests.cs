// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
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
using Nx.UI.Core.Rooms;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Contacts;

[Collection("Headless")]
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "The shell and the fake session are disposed via await using.")]
public sealed class StrangerBannerViewHeadlessTests
{
    [Theory]
    [InlineData(ConversationKind.PrivateChannel)]
    [InlineData(ConversationKind.ExternalCustomer)]
    public async Task OpeningAChatWithAStranger_ShowsTheBanner(ConversationKind openFrom)
    {
        HeadlessUnitTestSession headless = SharedHeadlessSession.Instance;
        (bool before, bool inStrangerChat, bool after) = await headless.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero));
                AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), time, startInWorkspace: false);
                await using (shell.ConfigureAwait(true))
                {
                    FakeWorkspaceSession session = new(time);
                    await using (session.ConfigureAwait(true))
                    {
                        IReadOnlyList<ConversationRoomItem> rooms = await session.LoadRoomsAsync().ConfigureAwait(true);
                        Guid origin = rooms.First(r => r.Kind == openFrom).RoomId;
                        Guid stranger = rooms.Single(static r => r.Title == "Vương Bảo").PeerMemberId;
                        await shell.AttachSessionAsync(session).ConfigureAwait(true);
                        WorkspaceViewModel vm = shell.ActiveWorkspace!;
                        await vm.SelectRoomAsync(origin).ConfigureAwait(true);

                        ConversationTimelineView view = new() { DataContext = vm };
                        Window window = HeadlessWindows.Track(new Window { Width = 900, Height = 700, Content = view, RequestedThemeVariant = ThemeVariant.Light });
                        window.Show();
                        Dispatcher.UIThread.RunJobs();
                        bool shownBefore = IsBannerShown(view, vm);

                        await vm.OpenDirectConversationWithMemberAsync(stranger).ConfigureAwait(true);
                        Dispatcher.UIThread.RunJobs();
                        bool shownInStrangerChat = IsBannerShown(view, vm);

                        await vm.SelectRoomAsync(origin).ConfigureAwait(true);
                        Dispatcher.UIThread.RunJobs();
                        return (shownBefore, shownInStrangerChat, IsBannerShown(view, vm));
                    }
                }
            },
            CancellationToken.None).ConfigureAwait(true);

        Assert.False(before);
        Assert.True(inStrangerChat);
        Assert.False(after);
    }

    [Fact]
    public async Task StrangerBanner_FollowsTheOmnichannelFlag_WhenItChangesLast()
    {
        HeadlessUnitTestSession headless = SharedHeadlessSession.Instance;
        (bool asDirect, bool asOmnichannel, bool asDirectAgain) = await headless.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero));
                AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), time, startInWorkspace: false);
                await using (shell.ConfigureAwait(true))
                {
                    FakeWorkspaceSession session = new(time);
                    await using (session.ConfigureAwait(true))
                    {
                        IReadOnlyList<ConversationRoomItem> rooms = await session.LoadRoomsAsync().ConfigureAwait(true);
                        Guid stranger = rooms.Single(static r => r.Title == "Vương Bảo").PeerMemberId;
                        await shell.AttachSessionAsync(session).ConfigureAwait(true);
                        WorkspaceViewModel vm = shell.ActiveWorkspace!;
                        await vm.OpenDirectConversationWithMemberAsync(stranger).ConfigureAwait(true);

                        ConversationTimelineView view = new() { DataContext = vm };
                        Window window = HeadlessWindows.Track(new Window { Width = 900, Height = 700, Content = view, RequestedThemeVariant = ThemeVariant.Light });
                        window.Show();
                        Dispatcher.UIThread.RunJobs();
                        bool shownAsDirect = IsBannerShown(view, vm);

                        vm.Room.IsOmnichannelRoom = true;
                        Dispatcher.UIThread.RunJobs();
                        bool shownAsOmnichannel = IsBannerShown(view, vm);

                        vm.Room.IsOmnichannelRoom = false;
                        Dispatcher.UIThread.RunJobs();
                        return (shownAsDirect, shownAsOmnichannel, IsBannerShown(view, vm));
                    }
                }
            },
            CancellationToken.None).ConfigureAwait(true);

        Assert.True(asDirect);
        Assert.False(asOmnichannel);
        Assert.True(asDirectAgain);
    }

    private static bool IsBannerShown(ConversationTimelineView view, WorkspaceViewModel vm)
        => view.GetVisualDescendants()
            .OfType<TextBlock>()
            .Any(t => t.Text == vm.Room.Relationship.StrangerBannerText && t.IsEffectivelyVisible);
}

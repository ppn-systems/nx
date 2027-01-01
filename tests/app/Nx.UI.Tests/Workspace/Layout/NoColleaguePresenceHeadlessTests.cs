// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Components.Controls;
using Nx.UI.Components.Views.Conversations;
using Nx.UI.Components.Views.Details.Groups;
using Nx.UI.Components.Views.Details.Omnichannel;
using Nx.UI.Components.Views.Settings;
using Nx.UI.Components.Views.Shell;
using Nx.UI.Components.Views.Timeline;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Workspace.Layout;

/// <summary>The client has no source for a colleague's online state, so no screen states one.</summary>
[Collection("Headless")]
public sealed class NoColleaguePresenceHeadlessTests
{
    [Fact]
    public async Task AssigneeSection_ShowsTheNames_AndNoOnlineOrOfflineText()
    {
        await RunAsync(async (shell, _, window) =>
        {
            WorkspaceViewModel vm = shell.ActiveWorkspace!;
            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
            Guid me = vm.Account.MemberId;
            IReadOnlyList<ConversationRoomItem> rooms = await vm.Session.LoadRoomsAsync().ConfigureAwait(true);
            ConversationRoomItem room = rooms.First(r => r.Section == WorkspaceSection.Omnichannel && r.AssigneeMemberIds.Count == 2 && r.AssigneeMemberIds.Contains(me));
            await vm.SelectRoomAsync(room.RoomId).ConfigureAwait(true);
            await vm.CustomerInfo.OmnichannelAssignment.NamesResolved.ConfigureAwait(true);

            AssigneeSectionView section = new() { DataContext = vm, Width = 320 };
            window.Content = section;
            Settle();

            List<string> texts = [.. section.GetVisualDescendants().OfType<TextBlock>()
                .Where(static t => t.IsEffectivelyVisible)
                .Select(static t => t.Text ?? string.Empty)];
            Assert.Contains(vm.Account.DisplayName, texts);
            Assert.Contains("Nguyễn Minh Anh", texts);
            Assert.DoesNotContain("Ngoại tuyến", texts);
            Assert.DoesNotContain("Đang trực tuyến", texts);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task PrivacySettings_HasExactlyTwoSwitches()
    {
        await RunAsync(async (shell, view, _) =>
        {
            await shell.Settings.LoadAsync().ConfigureAwait(true);
            shell.OpenSettingsSectionCommand.Execute(SettingsSection.Privacy);
            Settle();

            PrivacySettingsView privacy = Assert.Single(view.GetVisualDescendants().OfType<PrivacySettingsView>(), static v => v.IsEffectivelyVisible);
            Assert.Equal(2, privacy.GetVisualDescendants().OfType<ToggleSwitch>().Count());
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task ConversationList_Header_AndMemberList_DrawNoOnlineDot()
    {
        await RunAsync(async (shell, view, _) =>
        {
            WorkspaceViewModel vm = shell.ActiveWorkspace!;
            IReadOnlyList<ConversationRoomItem> rooms = await vm.Session.LoadRoomsAsync().ConfigureAwait(true);
            ConversationRoomItem direct = rooms.First(static r => r.Section == WorkspaceSection.InternalChat && r.Kind == ConversationKind.Direct);
            await vm.SelectRoomAsync(direct.RoomId).ConfigureAwait(true);
            vm.Room.DetailsDrawer.OpenMembersCommand.Execute(null);
            Settle();

            AssertNoDot<ConversationListView>(view);
            AssertNoDot<TimelineHeaderView>(view);
            AssertNoDot<MembersPaneView>(view);
        }).ConfigureAwait(true);
    }

    private static void AssertNoDot<TArea>(Control root)
        where TArea : Control
    {
        TArea area = Assert.Single(root.GetVisualDescendants().OfType<TArea>(), static a => a.IsEffectivelyVisible);

        // The area must draw avatars, or "no dot" would say nothing.
        Assert.Contains(area.GetVisualDescendants().OfType<AvatarBadgeControl>(), static a => a.IsEffectivelyVisible);
        Assert.DoesNotContain(area.GetVisualDescendants().OfType<Border>(), static b => b.Name == "OnlineDot" && b.IsEffectivelyVisible);
    }

    private static void Settle()
    {
        for (int i = 0; i < 4; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        }
    }

    private static async Task RunAsync(Func<AppShellViewModel, AppShellView, Window, Task> body)
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 24, 3, 0, 0, TimeSpan.Zero));
                AppShellView view = new();
                AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), time, startInWorkspace: true);
                await using (shell.ConfigureAwait(true))
                {
                    view.DataContext = shell;
                    Window window = HeadlessWindows.Track(new Window { Width = 1400, Height = 900, Content = view });
                    window.Show();
                    try
                    {
                        Settle();
                        await body(shell, view, window).ConfigureAwait(true);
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
}

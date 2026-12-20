// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Components.Views;
using Nx.UI.Core.Localization;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests;

/// <summary>The details-pane "block sharing" toggle follows the server-computed organization Admin flag.</summary>
[Collection("Headless")]
public sealed class RoomSharingBlockedOrganizationAdminHeadlessTests
{
    [Fact]
    public async Task SharingBlockedToggle_FollowsOrganizationAdminFlag_WhenCallerIsNotRoomModerator()
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 20, 3, 0, 0, TimeSpan.Zero));
                ShowcaseWorkspaceSession showcase = new(time);
                await using (showcase.ConfigureAwait(true))
                {
                    WorkspaceViewModel vm = new(showcase, new SynchronousUIDispatcher(), new LocalizationService(), new InMemoryFilePickerService(), time);
                    await using (vm.ConfigureAwait(true))
                    {
                        await vm.InitializeAsync().ConfigureAwait(true);
                        await vm.CreateGroupModal.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
                        vm.CreateGroupModal.Candidates[0].IsSelected = true;
                        vm.CreateGroupModal.Name = "Nhóm kiểm thử";
                        await vm.CreateGroupModal.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);

                        // The caller is not a room moderator; only the organization flag can enable the toggle.
                        vm.CanManageActiveRoom = false;
                        showcase.SetOrganizationAdmin(true);
                        vm.RoomActions.SharingBlocked.Refresh();

                        ConversationDetailsView view = new() { DataContext = vm, Width = 292 };
                        Window window = HeadlessWindows.Track(new Window { Width = 292, Height = 900, Content = view });
                        window.Show();
                        try
                        {
                            Pump();
                            ToggleSwitch toggle = view.GetVisualDescendants().OfType<ToggleSwitch>().Single(t => t.Name == "SharingBlockedToggle");
                            Assert.True(toggle.IsEnabled);

                            showcase.SetOrganizationAdmin(false);
                            vm.RoomActions.SharingBlocked.Refresh();
                            Pump();
                            Assert.False(toggle.IsEnabled);
                        }
                        finally
                        {
                            window.Close();
                        }
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    private static void Pump()
    {
        for (int i = 0; i < 12; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        }
    }
}

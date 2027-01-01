// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Components.Views.Details;
using Nx.UI.Core.Localization;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Rooms.RoomSettings;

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
                FakeWorkspaceSession fake = new(time);
                await using (fake.ConfigureAwait(true))
                {
                    WorkspaceViewModel vm = new(fake, new FakeSynchronousUIDispatcher(), new LocalizationService(), new FakeFilePickerService(), time);
                    await using (vm.ConfigureAwait(true))
                    {
                        await vm.InitializeAsync().ConfigureAwait(true);
                        await vm.CreateGroupDialog.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
                        vm.CreateGroupDialog.Candidates[0].IsSelected = true;
                        vm.CreateGroupDialog.Name = "Nhóm kiểm thử";
                        await vm.CreateGroupDialog.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);

                        // The caller is not a room moderator; only the organization flag can enable the toggle.
                        vm.Room.CanManageActiveRoom = false;
                        fake.SetOrganizationAdmin(true);

                        ConversationDetailsView view = new() { DataContext = vm, Width = 292 };
                        Window window = HeadlessWindows.Track(new Window { Width = 292, Height = 900, Content = view });
                        window.Show();
                        try
                        {
                            HeadlessViews.Pump();
                            ToggleSwitch toggle = view.GetVisualDescendants().OfType<ToggleSwitch>().Single(t => t.Name == "SharingBlockedToggle");
                            Assert.True(toggle.IsEnabled);

                            fake.SetOrganizationAdmin(false);
                            HeadlessViews.Pump();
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
}

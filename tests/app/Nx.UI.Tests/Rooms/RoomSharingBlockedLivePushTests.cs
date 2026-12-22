// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Core.Localization;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Rooms;
using Xunit;

namespace Nx.UI.Tests.Rooms;

/// <summary>The open room's "block sharing" toggle follows the organization-admin push without a room change.</summary>
public sealed class RoomSharingBlockedLivePushTests
{
    [Fact]
    public async Task CanToggle_FollowsAdminDemotionPush_WithoutRoomChange()
    {
        await WithGroupRoomAsync((showcase, vm) =>
        {
            showcase.SetOrganizationAdmin(true);
            Assert.True(vm.Room.RoomActions.SharingBlocked.CanToggle);

            // CanToggle is computed on read; bound UI only re-reads it when the change is notified.
            int notifications = 0;
            vm.Room.RoomActions.SharingBlocked.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(RoomSharingBlockedViewModel.CanToggle))
                {
                    notifications++;
                }
            };

            showcase.SetOrganizationAdmin(false);
            Assert.False(vm.Room.RoomActions.SharingBlocked.CanToggle);
            Assert.Equal(1, notifications);
            return Task.CompletedTask;
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task CanToggle_FollowsAdminPromotionPush_WithoutRoomChange()
    {
        await WithGroupRoomAsync((showcase, vm) =>
        {
            Assert.False(vm.Room.RoomActions.SharingBlocked.CanToggle);

            showcase.SetOrganizationAdmin(true);
            Assert.True(vm.Room.RoomActions.SharingBlocked.CanToggle);
            return Task.CompletedTask;
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task AdminPush_RaisesCanToggleChangeNotification()
    {
        await WithGroupRoomAsync((showcase, vm) =>
        {
            List<string?> raised = [];
            vm.Room.RoomActions.SharingBlocked.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

            showcase.SetOrganizationAdmin(true);

            Assert.Contains(nameof(RoomSharingBlockedViewModel.CanToggle), raised);
            return Task.CompletedTask;
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task AdminPush_AfterDisposal_DoesNotThrow()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 20, 3, 0, 0, TimeSpan.Zero));
        ShowcaseWorkspaceSession showcase = new(time);
        await using (showcase.ConfigureAwait(true))
        {
            WorkspaceViewModel vm = new(showcase, new SynchronousUIDispatcher(), new LocalizationService(), new InMemoryFilePickerService(), time);
            await vm.InitializeAsync().ConfigureAwait(true);
            await vm.DisposeAsync().ConfigureAwait(true);

            Exception? error = Record.Exception(() => showcase.SetOrganizationAdmin(true));

            Assert.Null(error);
        }
    }

    private static async Task WithGroupRoomAsync(Func<ShowcaseWorkspaceSession, WorkspaceViewModel, Task> body)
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
                Assert.NotNull(vm.ConversationList.SelectedConversation);

                // The caller is not a room moderator; only the organization flag can enable the toggle.
                vm.Room.CanManageActiveRoom = false;
                await body(showcase, vm).ConfigureAwait(true);
            }
        }
    }
}

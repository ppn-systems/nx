// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Core.Localization;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Rooms.RoomSettings;
using Xunit;

namespace Nx.UI.Tests.Rooms.RoomSettings;

/// <summary>The open room's "block sharing" toggle follows the organization-admin push without a room change.</summary>
public sealed class RoomSharingBlockedLivePushTests
{
    [Fact]
    public async Task CanToggle_FollowsAdminPromotionAndDemotionPushes_WithoutRoomChange()
    {
        await WithGroupRoomAsync((fake, vm) =>
        {
            Assert.False(vm.Room.RoomActions.SharingBlocked.CanToggle);

            // CanToggle is computed on read; bound UI only re-reads it when the change is notified.
            int notifications = 0;
            vm.Room.RoomActions.SharingBlocked.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(RoomSharingBlockedViewModel.CanToggle))
                {
                    notifications++;
                }
            };

            fake.SetOrganizationAdmin(true);
            Assert.True(vm.Room.RoomActions.SharingBlocked.CanToggle);
            Assert.Equal(1, notifications);

            fake.SetOrganizationAdmin(false);
            Assert.False(vm.Room.RoomActions.SharingBlocked.CanToggle);
            Assert.Equal(2, notifications);
            return Task.CompletedTask;
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task AdminPush_AfterDisposal_DoesNotThrow()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 20, 3, 0, 0, TimeSpan.Zero));
        FakeWorkspaceSession fake = new(time);
        await using (fake.ConfigureAwait(true))
        {
            WorkspaceViewModel vm = new(fake, new FakeSynchronousUIDispatcher(), new LocalizationService(), new FakeFilePickerService(), time);
            await vm.InitializeAsync().ConfigureAwait(true);
            await vm.DisposeAsync().ConfigureAwait(true);

            Exception? error = Record.Exception(() => fake.SetOrganizationAdmin(true));

            Assert.Null(error);
        }
    }

    private static async Task WithGroupRoomAsync(Func<FakeWorkspaceSession, WorkspaceViewModel, Task> body)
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
                Assert.NotNull(vm.ConversationList.SelectedConversation);

                // The caller is not a room moderator; only the organization flag can enable the toggle.
                vm.Room.CanManageActiveRoom = false;
                await body(fake, vm).ConfigureAwait(true);
            }
        }
    }
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Omnichannel;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.Timeline;
using Xunit;

namespace Nx.UI.Tests.Workspace;

/// <summary>Facade-level wiring of the details-drawer navigation and of the photo-viewer adapter.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources; sessions are disposed via await using.")]
public sealed class WorkspaceDetailsDrawerWiringTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_designRoomId = Guid.Parse("01930000-0000-7000-8000-000000001004");

    private static ConversationListItemViewModel[] Groups(WorkspaceViewModel vm)
        => [.. vm.ConversationList.Conversations.Where(static c => c.Kind != ConversationKind.Direct)];

    private static async Task RunShowcaseAsync(Func<WorkspaceViewModel, LocalizationService, Task> body)
    {
        FakeTimeProvider time = new(s_now);
        LocalizationService loc = new();
        ShowcaseWorkspaceSession session = new(time);
        await using (session.ConfigureAwait(true))
        {
            WorkspaceViewModel vm = new(session, new SynchronousUIDispatcher(), loc, new InMemoryFilePickerService(), time);
            await using (vm.ConfigureAwait(true))
            {
                await vm.InitializeAsync().ConfigureAwait(true);
                await body(vm, loc).ConfigureAwait(true);
            }
        }
    }

    private static async Task CreateOwnedGroupAsync(WorkspaceViewModel vm)
    {
        await vm.CreateGroupModal.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
        vm.CreateGroupModal.Candidates[0].IsSelected = true;
        vm.CreateGroupModal.Name = "Nhóm kiểm thử";
        await vm.CreateGroupModal.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);
    }

    [Fact]
    public async Task SelectRoom_ResetsTheOpenSubPaneToOverview()
    {
        await RunShowcaseAsync(async (vm, _) =>
        {
            ConversationListItemViewModel[] groups = Groups(vm);
            await vm.SelectRoomAsync(groups[0].RoomId).ConfigureAwait(true);
            vm.Room.DetailsDrawer.OpenBoardCommand.Execute(null);
            Assert.True(vm.Room.DetailsDrawer.IsBoard);

            await vm.SelectRoomAsync(groups[1].RoomId).ConfigureAwait(true);

            Assert.True(vm.Room.DetailsDrawer.IsOverview);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task SyncWorkspace_AfterReconnect_ResetsTheOpenSubPaneToOverview()
    {
        await RunShowcaseAsync(async (vm, _) =>
        {
            await vm.SelectRoomAsync(Groups(vm)[0].RoomId).ConfigureAwait(true);
            vm.Room.DetailsDrawer.OpenFilesCommand.Execute(null);
            Assert.True(vm.Room.DetailsDrawer.IsFiles);

            await vm.SyncWorkspaceAsync().ConfigureAwait(true);

            Assert.True(vm.Room.DetailsDrawer.IsOverview);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task ToggleDetailsPane_WhenCompact_ResetsTheSubPaneAndTogglesMobileDetails()
    {
        await RunShowcaseAsync((vm, _) =>
        {
            vm.SetCompactLayout(true);
            vm.Room.DetailsDrawer.OpenBoardCommand.Execute(null);
            Assert.True(vm.Room.DetailsDrawer.IsBoard);
            bool before = vm.Navigation.IsMobileDetailsOpen;

            vm.ToggleDetailsPaneCommand.Execute(null);

            Assert.True(vm.Room.DetailsDrawer.IsOverview);
            Assert.Equal(!before, vm.Navigation.IsMobileDetailsOpen);
            return Task.CompletedTask;
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task OpenMembers_WhenCompact_ShowsThePaneAndOpensMobileDetails()
    {
        await RunShowcaseAsync((vm, _) =>
        {
            vm.SetCompactLayout(true);
            vm.Navigation.IsDetailsPaneOpen = false;
            vm.Navigation.IsMobileDetailsOpen = false;

            vm.Room.DetailsDrawer.OpenMembersCommand.Execute(null);

            Assert.True(vm.Navigation.IsDetailsPaneOpen);
            Assert.True(vm.Navigation.IsMobileDetailsOpen);
            Assert.True(vm.Room.DetailsDrawer.IsMembers);
            return Task.CompletedTask;
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task OpenManageGroup_FollowsCanManageActiveRoom_ForAdminAndMember()
    {
        await RunShowcaseAsync(async (vm, _) =>
        {
            await CreateOwnedGroupAsync(vm).ConfigureAwait(true);
            Assert.True(vm.Room.CanManageActiveRoom);

            vm.Room.DetailsDrawer.OpenManageGroupCommand.Execute(null);
            Assert.True(vm.Room.DetailsDrawer.IsManageGroup);

            vm.Room.DetailsDrawer.BackCommand.Execute(null);
            vm.Room.CanManageActiveRoom = false;
            vm.Room.DetailsDrawer.OpenManageGroupCommand.Execute(null);

            Assert.True(vm.Room.DetailsDrawer.IsOverview);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task BeginEditCustomerInfo_ShowsTheOverviewOnTheDrawer()
    {
        LocalizationService loc = new();
        IWorkspaceSession session = ChannelVmFixture.CreateSession(OmnichannelPermissionSet.All);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, loc).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            vm.Room.DetailsDrawer.OpenBoardCommand.Execute(null);
            Assert.True(vm.Room.DetailsDrawer.IsBoard);

            vm.CustomerInfo.BeginEditCustomerInfoCommand.Execute(null);

            Assert.True(vm.CustomerInfo.IsEditingCustomerInfo);
            Assert.True(vm.Room.DetailsDrawer.IsOverview);
        }
    }

    [Fact]
    public async Task CompactLayoutChange_RaisesTheDrawerNotificationsWithFreshValues()
    {
        await RunShowcaseAsync((vm, _) =>
        {
            List<string> order = [];
            bool backButtonInHandler = false;
            vm.Navigation.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(WorkspaceNavigationViewModel.IsCompactLayout) or nameof(WorkspaceNavigationViewModel.IsMobileBottomBarVisible))
                {
                    order.Add("navigation:" + e.PropertyName);
                }
            };
            vm.Room.DetailsDrawer.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(DetailsDrawerViewModel.HasBackButton) or nameof(DetailsDrawerViewModel.HeaderTitle))
                {
                    order.Add("drawer:" + e.PropertyName);
                    if (e.PropertyName == nameof(DetailsDrawerViewModel.HasBackButton))
                    {
                        backButtonInHandler = vm.Room.DetailsDrawer.HasBackButton;
                    }
                }
            };

            vm.SetCompactLayout(true);

            Assert.True(backButtonInHandler);
            Assert.Equal(
                ["drawer:HasBackButton", "drawer:HeaderTitle", "navigation:IsCompactLayout", "navigation:IsMobileBottomBarVisible"],
                order);
            return Task.CompletedTask;
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task RoomKindChange_RaisesHeaderTitleOnTheDrawer_AndTheTitleFollowsTheRoom()
    {
        await RunShowcaseAsync(async (vm, loc) =>
        {
            int raised = 0;
            vm.Room.DetailsDrawer.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(DetailsDrawerViewModel.HeaderTitle))
                {
                    raised++;
                }
            };

            await vm.SelectRoomAsync(Groups(vm)[0].RoomId).ConfigureAwait(true);
            Assert.Equal(loc.GroupInfoHeaderTitle, vm.Room.DetailsDrawer.HeaderTitle);

            raised = 0;
            ConversationListItemViewModel direct = vm.ConversationList.Conversations.First(static c => c.Kind == ConversationKind.Direct);
            await vm.SelectRoomAsync(direct.RoomId).ConfigureAwait(true);
            Assert.Equal(loc.ConversationInfoHeaderTitle, vm.Room.DetailsDrawer.HeaderTitle);
            Assert.Equal(1, raised);

            raised = 0;
            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
            Assert.True(vm.Room.IsOmnichannelRoom);
            Assert.Equal(loc.OmnichannelCustomerInfoHeaderTitle, vm.Room.DetailsDrawer.HeaderTitle);
            Assert.True(raised >= 1);

            raised = 0;
            loc.ToggleLocale();
            Assert.Equal(0, raised);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task PhotoViewer_ShareFromTheViewer_OpensTheShareModalForThatMessage()
    {
        await RunShowcaseAsync(async (vm, _) =>
        {
            await vm.SelectRoomAsync(s_designRoomId).ConfigureAwait(true);
            MessageEntryViewModel[] images =
            [
                .. vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Where(static m => m.IsImageAttachment),
            ];
            images[^1].OpenImagePreviewCommand!.Execute(null);
            Assert.True(vm.MessageTimeline.PhotoViewer.IsOpen);
            Assert.False(vm.MessageTimeline.ShareModal.IsOpen);

            vm.MessageTimeline.PhotoViewer.SharePhotoCommand.Execute(null);

            Assert.True(vm.MessageTimeline.ShareModal.IsOpen);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task PhotoViewer_Like_RebuildsTheTimelineWithTheNewReactions()
    {
        await RunShowcaseAsync(async (vm, _) =>
        {
            await vm.SelectRoomAsync(s_designRoomId).ConfigureAwait(true);
            MessageEntryViewModel[] images =
            [
                .. vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Where(static m => m.IsImageAttachment),
            ];
            Guid messageId = images[^1].MessageId;
            images[^1].OpenImagePreviewCommand!.Execute(null);

            await vm.MessageTimeline.PhotoViewer.ToggleLikeCommand.ExecuteAsync(null).ConfigureAwait(true);

            MessageEntryViewModel entry = vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().First(m => m.MessageId == messageId);
            ReactionChipViewModel like = Assert.Single(entry.Reactions, static r => r.Emoji == "👍");
            Assert.Equal(1, like.Count);
            Assert.True(like.ReactedByMe);
        }).ConfigureAwait(true);
    }
}

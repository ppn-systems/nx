// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Operations;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Core.Workspace.Omnichannel;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Omnichannel.Groups;
using Xunit;

namespace Nx.UI.Tests.Omnichannel.Groups;

public sealed class ChannelGroupViewModelTests
{
    private static readonly DateTimeOffset s_now = new(2027, 1, 2, 12, 0, 0, TimeSpan.Zero);

    [SingleThreadFact]
    public async Task OpeningZaloGroup_HidesLegacyParticipants_RefreshesChannelTools_AndFiltersUnaccented()
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);
        await using (session.ConfigureAwait(true))
        {
            ConversationRoomItem zaloGroup = ZaloGroupRoom(Guid.CreateVersion7());
            _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([zaloGroup]));
            _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([zaloGroup]));

            _ = session.ChannelTools.RunOperationAsync(Arg.Any<ChannelToolExecutionRequest>(), Arg.Any<CancellationToken>())
                .Returns(call =>
                {
                    ChannelToolExecutionRequest req = call.Arg<ChannelToolExecutionRequest>();
                    if (req.Kind == ChannelWorkspaceOperationKind.GetGroupInfo)
                    {
                        return Task.FromResult(new ChannelToolResult(
                            OpStatus.Ok,
                            Guid.CreateVersion7(),
                            ChannelOperationState.Succeeded,
                            string.Empty,
                            zaloGroup.Title,
                            1 | 16,
                            zaloGroup.ChannelAccountId,
                            string.Empty,
                            [
                                new ChannelToolItem(
                                    "grp-1",
                                    string.Empty,
                                    zaloGroup.Title,
                                    string.Empty,
                                    string.Empty,
                                    nameof(ChannelGroupMemberRole.Owner),
                                    2,
                                    1 | 16,
                                    false),
                            ]));
                    }

                    if (req.Kind == ChannelWorkspaceOperationKind.ListGroupMembers)
                    {
                        return Task.FromResult(new ChannelToolResult(
                            OpStatus.Ok,
                            Guid.CreateVersion7(),
                            ChannelOperationState.Succeeded,
                            string.Empty,
                            string.Empty,
                            2,
                            zaloGroup.ChannelAccountId,
                            string.Empty,
                            [
                                new ChannelToolItem("u1", string.Empty, "Phương Đông", string.Empty, string.Empty, nameof(ChannelGroupMemberRole.Owner), 0, 0, true),
                                new ChannelToolItem("u2", string.Empty, "Tiến Hữu", string.Empty, string.Empty, nameof(ChannelGroupMemberRole.Member), 0, 0, false),
                            ]));
                    }

                    return Task.FromResult(new ChannelToolResult(OpStatus.Ok, Guid.CreateVersion7(), ChannelOperationState.Succeeded, string.Empty, string.Empty, 0, zaloGroup.ChannelAccountId, string.Empty, []));
                });

            WorkspaceViewModel vm = new(session, new SingleThreadUIDispatcher(), new LocalizationService(), new FakeFilePickerService(), new FakeTimeProvider(s_now));
            await using (vm.ConfigureAwait(true))
            {
                await vm.InitializeAsync().ConfigureAwait(true);
                Assert.False(vm.CustomerInfo.ChannelToolsDialog.CanOpen);

                await vm.SelectRoomAsync(zaloGroup.RoomId).ConfigureAwait(true);

                Assert.True(vm.CustomerInfo.ChannelToolsDialog.CanOpen);
                Assert.True(vm.Room.ChannelGroup.IsSupported);
                Assert.False(vm.Room.ShowLegacyGroupParticipants);
                Assert.True(vm.Room.ChannelGroup.IsOwner);
                Assert.True(vm.Room.ChannelGroup.SettingBlockName);
                Assert.True(vm.Room.ChannelGroup.SettingJoinApproval);
                Assert.Equal(2, vm.Room.ChannelGroup.FilteredMembers.Count);

                vm.Room.ChannelGroup.SearchQuery = "phuong";
                ChannelGroupMemberItemViewModel match = Assert.Single(vm.Room.ChannelGroup.FilteredMembers);
                Assert.Equal("Phương Đông", match.DisplayName);
            }
        }
    }

    [SingleThreadFact]
    public async Task OfflineZaloAccount_EntersFallback_AndClearsMembersWhenDetailsClose()
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);
        await using (session.ConfigureAwait(true))
        {
            ConversationRoomItem zaloGroup = ZaloGroupRoom(Guid.CreateVersion7());
            _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([zaloGroup]));
            _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([zaloGroup]));
            _ = session.GroupParticipantClient.GetAsync(zaloGroup.RoomId, Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new GroupParticipantList(OpStatus.Ok, 10, false, [new GroupParticipantItem("p1", "Nguyễn An", s_now)])));
            _ = session.ChannelTools.RunOperationAsync(Arg.Any<ChannelToolExecutionRequest>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new ChannelToolResult(OpStatus.Conflict, Guid.Empty, ChannelOperationState.Failed, string.Empty, string.Empty, 0, Guid.Empty, "account_not_active", [])));

            WorkspaceViewModel vm = new(session, new SingleThreadUIDispatcher(), new LocalizationService(), new FakeFilePickerService(), new FakeTimeProvider(s_now));
            await using (vm.ConfigureAwait(true))
            {
                await vm.InitializeAsync().ConfigureAwait(true);
                await vm.SelectRoomAsync(zaloGroup.RoomId).ConfigureAwait(true);

                Assert.True(vm.Room.ChannelGroup.IsAccountOffline);
                ChannelGroupMemberItemViewModel fallback = Assert.Single(vm.Room.ChannelGroup.FilteredMembers);
                Assert.Equal("Nguyễn An", fallback.DisplayName);

                vm.Navigation.IsDetailsPaneOpen = false;
                Assert.Empty(vm.Room.ChannelGroup.FilteredMembers);
            }
        }
    }

    [SingleThreadFact]
    public async Task GroupHub_And_EditProfile_DispatchExpectedWorkspaceOperations()
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);
        await using (session.ConfigureAwait(true))
        {
            ConversationRoomItem zaloGroup = ZaloGroupRoom(Guid.CreateVersion7());
            _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([zaloGroup]));
            _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([zaloGroup]));

            List<ChannelToolExecutionRequest> sent = [];
            _ = session.ChannelTools.RunOperationAsync(Arg.Any<ChannelToolExecutionRequest>(), Arg.Any<CancellationToken>())
                .Returns(call =>
                {
                    ChannelToolExecutionRequest req = call.Arg<ChannelToolExecutionRequest>();
                    sent.Add(req);
                    if (req.Kind == ChannelWorkspaceOperationKind.ListAllFriends)
                    {
                        return Task.FromResult(new ChannelToolResult(
                            OpStatus.Ok,
                            Guid.CreateVersion7(),
                            ChannelOperationState.Succeeded,
                            string.Empty,
                            string.Empty,
                            1,
                            zaloGroup.ChannelAccountId,
                            string.Empty,
                            [new ChannelToolItem("friend-1", string.Empty, "Nguyễn Văn A", string.Empty, string.Empty, string.Empty, 0, 0, false)]));
                    }

                    return Task.FromResult(new ChannelToolResult(OpStatus.Ok, Guid.CreateVersion7(), ChannelOperationState.Succeeded, string.Empty, string.Empty, 0, zaloGroup.ChannelAccountId, string.Empty, []));
                });

            WorkspaceViewModel vm = new(session, new SingleThreadUIDispatcher(), new LocalizationService(), new FakeFilePickerService(), new FakeTimeProvider(s_now));
            await using (vm.ConfigureAwait(true))
            {
                await vm.InitializeAsync().ConfigureAwait(true);
                await vm.SelectRoomAsync(zaloGroup.RoomId).ConfigureAwait(true);

                vm.CustomerInfo.ChannelGroupHubDialog.OpenFromListCommand.Execute(null);
                Assert.True(vm.CustomerInfo.ChannelGroupHubDialog.IsOpen);
                vm.CustomerInfo.ChannelGroupHubDialog.GroupNameInput = "Nhóm Mới";
                vm.CustomerInfo.ChannelGroupHubDialog.Friends[0].IsSelected = true;
                await vm.CustomerInfo.ChannelGroupHubDialog.PrimarySubmitCommand.ExecuteAsync(null).ConfigureAwait(true);

                Assert.Contains(sent, static r => r.Kind == ChannelWorkspaceOperationKind.CreateGroup && r.TextValue == "Nhóm Mới" && r.Items is ["friend-1"]);

                await vm.HeaderEditOrProfileCommand.ExecuteAsync(null).ConfigureAwait(true);
                Assert.True(vm.Room.EditRoomProfileDialog.IsOpen);
                vm.Room.EditRoomProfileDialog.Name = "Tên Mới";
                await vm.Room.EditRoomProfileDialog.SaveCommand.ExecuteAsync(null).ConfigureAwait(true);

                Assert.Contains(sent, static r => r.Kind == ChannelWorkspaceOperationKind.ChangeGroupName && r.TextValue == "Tên Mới");
            }
        }
    }

    private static ConversationRoomItem ZaloGroupRoom(Guid roomId)
        => new()
        {
            RoomId = roomId,
            Title = "Nhóm Dự Án",
            Kind = ConversationKind.ExternalCustomer,
            Section = WorkspaceSection.Omnichannel,
            ChannelAccountId = Guid.Parse("01930000-0000-7000-8000-00000000b001"),
            ExternalChannel = ChannelKind.ZaloPersonal,
            IsGroup = true,
            GroupMemberCount = 2,
        };
}

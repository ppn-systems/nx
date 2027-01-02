// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

/// <summary>What the parts of the workspace take from the omnichannel actions: the rights and the error.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class OmnichannelActionsTests
{
    private static readonly Guid s_other = Guid.Parse("01930000-0000-7000-8000-00000000e2fe");

    [Fact]
    public async Task ARightTakenWhileTheInboxTheCustomerListAndTheComposerAreOpen_IsFollowedByEach()
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Assert.True(vm.ConversationList.Inbox.IsOffered);
            Assert.True(vm.ConversationList.Inbox.Assignee.CanChooseMember);
            Assert.True(vm.ConversationList.OmnichannelLabels.CanManage);
            Assert.True(vm.Customers.IsAvailable);
            Assert.True(vm.Customers.CanMove);
            Assert.True(vm.MessageComposer.QuickReplyLibrary.ShowQuickReplyScopeToggle);
            Assert.True(vm.CustomerInfo.CanHandleOmnichannel);
            await vm.AgentAvailability.StartCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.True(vm.AgentAvailability.CanViewTeam);

            // The value at the moment the team is said to have changed: the rights are taken before it is told.
            List<bool> team = [];
            vm.AgentAvailability.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(vm.AgentAvailability.CanViewTeam))
                {
                    team.Add(vm.AgentAvailability.CanViewTeam);
                }
            };
            List<string?> inbox = [];
            vm.ConversationList.Inbox.Assignee.PropertyChanged += (_, e) => inbox.Add(e.PropertyName);
            List<string?> library = [];
            vm.MessageComposer.QuickReplyLibrary.PropertyChanged += (_, e) => library.Add(e.PropertyName);

            Take(session, OmnichannelPermissions.Read);

            // Choosing a member is what the right to assign adds to the inbox filters.
            Assert.False(vm.ConversationList.Inbox.Assignee.CanChooseMember);
            Assert.Contains(nameof(vm.ConversationList.Inbox.Assignee.CanChooseMember), inbox);
            Assert.False(vm.ConversationList.OmnichannelLabels.CanManage);
            Assert.True(vm.Customers.IsAvailable);
            Assert.False(vm.Customers.CanMove);
            Assert.False(vm.MessageComposer.QuickReplyLibrary.ShowQuickReplyScopeToggle);
            Assert.Contains(nameof(vm.MessageComposer.QuickReplyLibrary.ShowQuickReplyScopeToggle), library);
            Assert.False(vm.CustomerInfo.CanHandleOmnichannel);
            Assert.False(vm.AgentAvailability.CanViewTeam);
            Assert.Equal([false], team);

            Take(session);

            Assert.False(vm.ConversationList.Inbox.IsOffered);
            Assert.False(vm.Customers.IsAvailable);
            Assert.False(vm.CanReadCustomerConversations);
            Assert.False(vm.AgentAvailability.CanUse);
        }
    }

    [Fact]
    public async Task TheErrorOfOneConversation_IsNotShownInAnother()
    {
        LocalizationService loc = new();
        IWorkspaceSession session = await TwoConversationsAsync().ConfigureAwait(true);
        _ = session.CustomerContacts.UpdateOmnichannelCustomerInfoAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(OpStatus.Fault));
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, loc).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            vm.CustomerInfo.BeginEditCustomerInfoCommand.Execute(null);
            await vm.CustomerInfo.SaveCustomerInfoCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.Equal(loc.OmnichannelErrorGeneric, vm.CustomerInfo.ContactErrorText);
            Assert.Equal(loc.OmnichannelErrorGeneric, vm.CustomerInfo.OmnichannelErrorText);

            await vm.SelectRoomAsync(s_other).ConfigureAwait(true);

            Assert.Equal(s_other, vm.Room.ActiveRoomId);
            Assert.Empty(vm.CustomerInfo.ContactErrorText);
            Assert.Empty(vm.CustomerInfo.OmnichannelErrorText);
        }
    }

    [Fact]
    public async Task AnErrorThatHadNoPlaceOnScreen_IsKeptInTheNextConversationAndSaysItIsAnothers()
    {
        LocalizationService loc = new();
        IWorkspaceSession session = await TwoConversationsAsync().ConfigureAwait(true);
        TaskCompletionSource<OpStatus> late = new();
        _ = session.Tags.SetRoomLabelsAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).Returns(late.Task);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, loc).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Task saving = vm.Room.QuickLabels.Items[0].ToggleCommand.ExecuteAsync(null);

            // The contacts section shows no error line, so nobody has seen this one.
            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Contacts).ConfigureAwait(true);
            late.SetResult(OpStatus.Fault);
            await saving.ConfigureAwait(true);
            await vm.SelectRoomAsync(s_other).ConfigureAwait(true);

            Assert.Equal(s_other, vm.Room.ActiveRoomId);
            Assert.Equal(
                loc.Format("OmnichannelErrorOtherConversationFormat", loc.OmnichannelErrorGeneric),
                vm.CustomerInfo.OmnichannelErrorText);
        }
    }

    private static async Task<IWorkspaceSession> TwoConversationsAsync()
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(
            FakeWorkspaceData.AllPermissions,
            labels: [new ConversationLabelItem { LabelId = Guid.Parse("01930000-0000-7000-8000-00000000f4fe"), Name = "VIP", RoomIds = [] }]);
        IReadOnlyList<ConversationRoomItem> first = await session.LoadRoomsAsync(CancellationToken.None).ConfigureAwait(true);
        IReadOnlyList<ConversationRoomItem> rooms =
            [first.Single(), first.Single() with { RoomId = s_other, Title = "Hoa", ChannelContactId = Guid.Parse("01930000-0000-7000-8000-00000000e3fe") }];
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
        return session;
    }

    // As an admin would while the app is open.
    private static void Take(IWorkspaceSession session, params string[] left)
    {
        OmnichannelPermissionSet permissions = OmnichannelPermissionSet.Create(left);
        _ = session.OmnichannelPermissions.Returns(permissions);
        session.OmnichannelPermissionsChanged += Raise.Event<Action<OmnichannelPermissionSet>>(permissions);
    }
}

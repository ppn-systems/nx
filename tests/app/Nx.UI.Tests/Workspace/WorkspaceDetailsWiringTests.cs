// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Omnichannel;
using Nx.UI.ViewModels.Abstractions;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Omnichannel;
using Xunit;

namespace Nx.UI.Tests.Workspace;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class WorkspaceDetailsWiringTests
{
    [Fact]
    public async Task ActiveRoomContext_ReflectsTheSelectedRoom()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));
        ShowcaseWorkspaceSession session = new(time);
        await using (session.ConfigureAwait(true))
        {
            WorkspaceViewModel vm = new(session, new SynchronousUIDispatcher(), new LocalizationService(), new InMemoryFilePickerService(), time);
            await using (vm.ConfigureAwait(true))
            {
                await vm.InitializeAsync().ConfigureAwait(true);
                IActiveRoomContext context = vm.Room;

                Assert.NotEqual(Guid.Empty, context.ActiveRoomId);
                Assert.Equal(vm.Room.ActiveRoomTitle, context.ActiveRoom?.Title);
                Assert.False(context.IsOmnichannelRoom);

                await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);

                Assert.Equal(vm.Room.ActiveRoomId, context.ActiveRoomId);
                Assert.Equal(vm.Room.ActiveRoomTitle, context.ActiveRoom?.Title);
                Assert.True(context.IsOmnichannelRoom);
            }
        }
    }

    [Fact]
    public async Task OmnichannelAssignment_RaisesCanAssignToSelfWhenTheRoomKindChanges()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));
        ShowcaseWorkspaceSession session = new(time);
        await using (session.ConfigureAwait(true))
        {
            WorkspaceViewModel vm = new(session, new SynchronousUIDispatcher(), new LocalizationService(), new InMemoryFilePickerService(), time);
            await using (vm.ConfigureAwait(true))
            {
                await vm.InitializeAsync().ConfigureAwait(true);
                List<string?> raised = [];
                vm.CustomerInfo.OmnichannelAssignment.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

                await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);

                Assert.Contains(nameof(OmnichannelAssignmentViewModel.CanAssignToSelf), raised);
            }
        }
    }

    [Fact]
    public async Task OmnichannelAssignment_ConversationPushForTheActiveRoom_RefreshesAgentsAndKeepsTheSendGuard()
    {
        Guid other = Guid.Parse("01930000-0000-7000-8000-00000000a0a1");
        IWorkspaceSession session = ChannelVmFixture.CreateSession(OmnichannelPermissionSet.Create(
            new HashSet<string> { "omnichannel.conversation.read", "omnichannel.conversation.handle", "omnichannel.note.write" }));
        _ = session.LoadOrganizationDirectoryAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>(
            [new ConversationMemberItem { MemberId = other, DisplayName = "Tùng", RoleLabel = "Agent" }]));
        LocalizationService loc = new();
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, loc).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Assert.Empty(vm.CustomerInfo.OmnichannelAssignment.AssignedAgents);
            Assert.False(vm.MessageComposer.IsSendBlocked);
            ConversationRoomItem pushed = vm.ActiveRoom() with
            {
                AssigneeMemberIds = [other],
                AssigneeName = "Tùng",
                IsExternalSendUnavailable = true,
            };

            session.OmnichannelConversationChanged += Raise.Event<Action<ConversationRoomItem>>(pushed);

            OmnichannelAssignedAgentItemViewModel agent = Assert.Single(vm.CustomerInfo.OmnichannelAssignment.AssignedAgents);
            Assert.Equal(other, agent.MemberId);
            Assert.True(vm.MessageComposer.IsSendBlocked);
            Assert.Equal(loc.Get("OmnichannelSendUnavailableText"), vm.MessageComposer.SendUnavailableText);
        }
    }
}

internal static class WorkspaceDetailsWiringExtensions
{
    public static ConversationRoomItem ActiveRoom(this WorkspaceViewModel vm)
        => ((IActiveRoomContext)vm.Room).ActiveRoom ?? throw new InvalidOperationException("No active room.");
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Composer;
using Xunit;

namespace Nx.UI.Tests.Omnichannel.Assignment;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources; view models are disposed via await using.")]
public sealed class OmnichannelAssigneeBoundTests
{
    private static IWorkspaceSession CreateSession(int existingAssignees)
    {
        List<Guid> existing = [];
        for (int i = 0; i < existingAssignees; i++)
        {
            existing.Add(Guid.CreateVersion7());
        }

        IWorkspaceSession session = ChannelVmFixture.CreateSession(
            OmnichannelPermissionSet.Create(new HashSet<string> { OmnichannelPermissions.Read, OmnichannelPermissions.Assign }));
        ConversationRoomItem room = new()
        {
            RoomId = ChannelVmFixture.Room,
            Section = WorkspaceSection.Omnichannel,
            Kind = ConversationKind.ExternalCustomer,
            ExternalChannel = ChannelKind.ZaloPersonal,
            Title = "Lan",
            ChannelContactId = ChannelVmFixture.Contact,
            AssigneeMemberIds = existing,
            LastSeq = 1,
            LastActivityAtUtc = new DateTimeOffset(2026, 12, 18, 13, 0, 0, TimeSpan.Zero),
        };
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([room]));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([room]));
        _ = session.CustomerConversations.SetOmnichannelAssigneesAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult((OpStatus.Ok, call.Arg<IReadOnlyList<Guid>>(), "Tôi")));
        return session;
    }

    [Fact]
    public async Task OmnichannelAssignment_AssignToMe_WhenListAlreadyAtMaxAssignees_IsBlockedBeforeAnyPacket()
    {
        IWorkspaceSession session = CreateSession(ComposerLimits.MaxAssignees);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            await vm.CustomerInfo.OmnichannelAssignment.AssignToMeCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = session.CustomerConversations.DidNotReceiveWithAnyArgs().SetOmnichannelAssigneesAsync(default, default!, default);
        }
    }

    [Fact]
    public async Task OmnichannelAssignment_AssignToMe_WhenOneBelowMax_SendsTwentyIds()
    {
        IWorkspaceSession session = CreateSession(ComposerLimits.MaxAssignees - 1);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            await vm.CustomerInfo.OmnichannelAssignment.AssignToMeCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = session.CustomerConversations.Received(1).SetOmnichannelAssigneesAsync(
                ChannelVmFixture.Room,
                Arg.Is<IReadOnlyList<Guid>>(ids => ids.Count == ComposerLimits.MaxAssignees),
                Arg.Any<CancellationToken>());
        }
    }
}

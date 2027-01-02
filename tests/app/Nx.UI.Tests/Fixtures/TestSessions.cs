// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.UI.Core.Contacts.Abstractions;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Rooms.Abstractions;
using Nx.UI.Core.Storage.Abstractions;
using Nx.UI.Core.Workspace.Abstractions;

namespace Nx.UI.Tests.Fixtures;

/// <summary>
/// A substitute session as the app's own session is: it has every port, its local data is open and its
/// connection is there. A test changes what it is about.
/// </summary>
internal static class TestSessions
{
    public static IWorkspaceSession Substitute()
    {
        IWorkspaceSession session = (IWorkspaceSession)NSubstitute.Substitute.For(
            [
                typeof(IWorkspaceSession),
                typeof(ISessionConnectionWorkspaceSession),
                typeof(ILocalDataWorkspaceSession),
                typeof(IConnectionCheckWorkspaceSession),
                typeof(IPushRegistrationWorkspaceSession),
                typeof(IRateLimitWorkspaceSession),
                typeof(IRoomHistoryWorkspaceSession),
                typeof(IRoomMembersWorkspaceSession),
                typeof(IMemberNameWorkspaceSession),
                typeof(ICustomerAccessWorkspaceSession),
                typeof(IChannelFriendInviteWorkspaceSession),
                typeof(ICustomerExportSource),
            ],
            []);

        ILocalDataWorkspaceSession data = (ILocalDataWorkspaceSession)session;
        _ = data.IsLocalDataOpen.Returns(true);
        _ = data.HasAuthenticatedConnection.Returns(true);
        _ = data.OpenLocalDataAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(true));

        // No name has been learnt: every row stays as it is.
        IMemberNameWorkspaceSession names = (IMemberNameWorkspaceSession)session;
        _ = names.WithMemberName(Arg.Any<ChatMessageItem>()).Returns(static call => call.Arg<ChatMessageItem>());
        _ = names.WithMemberName(Arg.Any<ConversationRoomItem>()).Returns(static call => call.Arg<ConversationRoomItem>());
        _ = names.WithMemberName(Arg.Any<ConversationMemberItem>()).Returns(static call => call.Arg<ConversationMemberItem>());

        // The server's answer is what a test gave LoadMembersAsync.
        _ = ((IRoomMembersWorkspaceSession)session).ReloadMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(async call => (true, await session.LoadMembersAsync(call.Arg<Guid>(), call.Arg<CancellationToken>()).ConfigureAwait(false)));

        _ = ((IChannelFriendInviteWorkspaceSession)session).CanAnswerChannelFriendInvites.Returns((bool?)null);
        return session;
    }
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures.Fakes;

namespace Nx.UI.Tests.Fixtures;

/// <summary>
/// A substitute session as the app's own session is: it has every port, its local data is open and its
/// connection is there. A test changes what it is about.
/// </summary>
internal static class TestSessions
{
    public static IWorkspaceSession Substitute()
    {
        IWorkspaceSession session = NSubstitute.Substitute.For<IWorkspaceSession>();

        _ = session.IsLocalDataOpen.Returns(true);
        _ = session.HasAuthenticatedConnection.Returns(true);
        _ = session.OpenLocalDataAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(true));

        // The inbox, the book and customer care answer empty.
        _ = session.InboxClient.Returns(new FakeInboxClient());
        _ = session.CustomerBook.Returns(new FakeCustomerBook
        {
            Contact = new(OpStatus.NotFound, string.Empty, string.Empty),
            Details = new(OpStatus.NotFound, null),
        });
        _ = session.CustomerCareClient.Returns(new FakeCustomerCareClient());

        // No name has been learnt: every row stays as it is.
        _ = session.WithMemberName(Arg.Any<ChatMessageItem>()).Returns(static call => call.Arg<ChatMessageItem>());
        _ = session.WithMemberName(Arg.Any<ConversationRoomItem>()).Returns(static call => call.Arg<ConversationRoomItem>());
        _ = session.WithMemberName(Arg.Any<ConversationMemberItem>()).Returns(static call => call.Arg<ConversationMemberItem>());

        // The server's answer is what a test gave LoadMembersAsync.
        _ = session.ReloadMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(async call => (true, await session.LoadMembersAsync(call.Arg<Guid>(), call.Arg<CancellationToken>()).ConfigureAwait(false)));

        _ = session.FriendInvites.CanAnswerChannelFriendInvites.Returns((bool?)null);
        _ = session.ChannelTools.Returns(NSubstitute.Substitute.For<IChannelToolsWorkspaceSession>());
        return session;
    }
}

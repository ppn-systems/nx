// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Chat.Rooms;
using Nx.UI.Core.Rooms;
using Xunit;

namespace Nx.UI.Tests.Workspace.Notifications;

/// <summary>What arrives while nobody can see the app is not read.</summary>
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class WorkspaceAppInFrontTests
{
    private static readonly Guid s_active = NotifyLevelWorkspaceHarness.ActiveRoom;

    [Fact]
    public async Task APushIntoTheOpenRoom_WhileNotInFront_IsUnreadAndAnnounced_UntilTheAppComesBack()
    {
        NotifyLevelWorkspaceHarness h = new([NotifyLevelWorkspaceHarness.Room(s_active, ConversationKind.PrivateChannel, NotifyLevel.All)]);
        await using (h.Vm.ConfigureAwait(true))
        {
            await h.Vm.InitializeAsync().ConfigureAwait(true);
            Assert.Equal(s_active, h.Vm.Room.ActiveRoomId);
            Assert.True(h.Vm.MessageTimeline.IsAtBottom);
            h.Session.ClearReceivedCalls();

            h.Vm.Navigation.IsInView = false;
            h.Push(NotifyLevelWorkspaceHarness.Incoming(s_active, 2));

            Assert.Equal(1, h.Vm.ConversationList.Conversations.Single(c => c.RoomId == s_active).UnreadCount);
            Assert.Equal([s_active], h.Candidates);
            _ = await h.Session.DidNotReceive().MarkReadAsync(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);

            h.Vm.Navigation.IsInView = true;

            _ = await h.Session.Received(1).MarkReadAsync(s_active, 2, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }
}

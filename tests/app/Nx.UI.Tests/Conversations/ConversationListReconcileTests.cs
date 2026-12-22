// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Chat.Rooms;
using Nx.UI.Core.Models;
using Nx.UI.Tests.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations;
using Xunit;

namespace Nx.UI.Tests.Conversations;

public sealed class ConversationListReconcileTests
{
    private static readonly Guid s_top = Guid.Parse("01930000-0000-7000-8000-00000000d003");
    private static readonly Guid s_middle = Guid.Parse("01930000-0000-7000-8000-00000000d002");
    private static readonly Guid s_bottom = Guid.Parse("01930000-0000-7000-8000-00000000d001");

    private static ConversationRoomItem Make(Guid id, int hoursAgo)
        => NotifyLevelWorkspaceHarness.Room(id, ConversationKind.PublicChannel, NotifyLevel.Default) with
        {
            LastActivityAtUtc = NotifyLevelWorkspaceHarness.Now.AddHours(-hoursAgo),
        };

    private static async Task<NotifyLevelWorkspaceHarness> StartAsync()
    {
        NotifyLevelWorkspaceHarness h = new([Make(s_bottom, 3), Make(s_middle, 2), Make(s_top, 1)]);
        await h.Vm.InitializeAsync().ConfigureAwait(true);
        return h;
    }

    [Fact]
    public async Task IncomingMessageInLowerRoom_ReordersWithSingleMove_AndKeepsEveryRowInstance()
    {
        NotifyLevelWorkspaceHarness h = await StartAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Dictionary<Guid, ConversationListItemViewModel> before = h.Vm.ConversationList.Conversations.ToDictionary(c => c.RoomId);
            Assert.Equal(3, before.Count);
            Assert.NotEqual(s_bottom, h.Vm.Room.ActiveRoomId);
            List<NotifyCollectionChangedEventArgs> events = [];
            h.Vm.ConversationList.Conversations.CollectionChanged += (_, e) => events.Add(e);

            h.Push(NotifyLevelWorkspaceHarness.Incoming(s_bottom, 2));

            NotifyCollectionChangedEventArgs only = Assert.Single(events);
            Assert.Equal(NotifyCollectionChangedAction.Move, only.Action);
            Assert.Equal(3, h.Vm.ConversationList.Conversations.Count);
            foreach (ConversationListItemViewModel row in h.Vm.ConversationList.Conversations)
            {
                Assert.Same(before[row.RoomId], row);
            }

            Assert.Equal(s_bottom, h.Vm.ConversationList.Conversations[0].RoomId);
            Assert.Equal(1, h.Vm.ConversationList.Conversations[0].UnreadCount);
        }
    }

    [Fact]
    public async Task RoomWhoseImmutableFieldChanged_GetsFreshRow()
    {
        NotifyLevelWorkspaceHarness h = await StartAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Dictionary<Guid, ConversationListItemViewModel> before = h.Vm.ConversationList.Conversations.ToDictionary(c => c.RoomId);
            Assert.False(before[s_middle].IsPinned);

            // RoomPreferencesChanged (IWorkspaceSession) -> RoomMuteCoordinator.OnPreferencesChanged -> RefreshConversationList.
            IReadOnlyList<ConversationRoomItem> fresh = [Make(s_middle, 2) with { IsPinned = true }];
            h.Session.RoomPreferencesChanged += Raise.Event<Action<IReadOnlyList<ConversationRoomItem>>>(fresh);

            ConversationListItemViewModel middle = h.Vm.ConversationList.Conversations.Single(c => c.RoomId == s_middle);
            Assert.NotSame(before[s_middle], middle);
            Assert.True(middle.IsPinned);
            Assert.Same(before[s_top], h.Vm.ConversationList.Conversations.Single(c => c.RoomId == s_top));
            Assert.Same(before[s_bottom], h.Vm.ConversationList.Conversations.Single(c => c.RoomId == s_bottom));
        }
    }

    [Fact]
    public async Task SelectedConversation_StaysOnActiveRoom_AfterReorder()
    {
        NotifyLevelWorkspaceHarness h = await StartAsync().ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Guid active = h.Vm.Room.ActiveRoomId;
            Assert.NotNull(h.Vm.ConversationList.SelectedConversation);
            Assert.Equal(active, h.Vm.ConversationList.SelectedConversation!.RoomId);

            h.Push(NotifyLevelWorkspaceHarness.Incoming(s_bottom, 2));

            Assert.NotNull(h.Vm.ConversationList.SelectedConversation);
            Assert.Equal(active, h.Vm.ConversationList.SelectedConversation!.RoomId);
            Assert.True(h.Vm.ConversationList.SelectedConversation.IsSelected);
        }
    }
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Nx.Contracts.Chat.Rooms;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Workspace.Notifications;
using Nx.UI.ViewModels.Workspace.Conversations;
using Xunit;

namespace Nx.UI.Tests.Conversations;

public sealed class ConversationListLabelColorTests
{
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000e001");

    private static ConversationLabelItem Label(string name, byte color, int order, IEnumerable<Guid> rooms)
        => new() { LabelId = Guid.CreateVersion7(), Name = name, ColorIndex = color, SortOrder = order, RoomIds = [.. rooms] };

    private static async Task<NotifyLevelWorkspaceHarness> StartAsync(params ConversationRoomItem[] rooms)
    {
        NotifyLevelWorkspaceHarness h = new(rooms);
        await h.Vm.InitializeAsync().ConfigureAwait(true);
        return h;
    }

    private static ConversationRoomItem PublicRoom(Guid id)
        => NotifyLevelWorkspaceHarness.Room(id, ConversationKind.PublicChannel, NotifyLevel.Default);

    [Fact]
    public async Task RoomInTwoLabels_UsesFirstLabelInItemsOrder()
    {
        NotifyLevelWorkspaceHarness h = await StartAsync(PublicRoom(s_room)).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Vm.ConversationList.Labels.ApplyLabels([Label("A", 2, 0, [s_room]), Label("B", 5, 1, [s_room])]);

            ConversationListItemViewModel row = Assert.Single(h.Vm.ConversationList.Conversations);
            Assert.True(row.HasPrimaryLabel);
            Assert.Equal(2, row.PrimaryLabelColorIndex);
        }
    }

    [Fact]
    public async Task UnlabelledRoom_HasNoPrimaryLabel()
    {
        NotifyLevelWorkspaceHarness h = await StartAsync(PublicRoom(s_room)).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Vm.ConversationList.Labels.ApplyLabels([Label("A", 2, 0, [Guid.CreateVersion7()])]);

            ConversationListItemViewModel row = Assert.Single(h.Vm.ConversationList.Conversations);
            Assert.False(row.HasPrimaryLabel);
        }
    }

    [Fact]
    public async Task ManyRoomsAndLabels_EveryRowGetsFirstLabelColour()
    {
        Guid[] ids = [.. Enumerable.Range(0, 1200).Select(static _ => Guid.CreateVersion7())];
        NotifyLevelWorkspaceHarness h = await StartAsync([.. ids.Select(PublicRoom)]).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            List<ConversationLabelItem> labels = [];
            for (int i = 0; i < 12; i++)
            {
                labels.Add(Label("L" + i, (byte)(i % 8), i, ids));
            }

            h.Vm.ConversationList.Labels.ApplyLabels(labels);

            int expected = h.Vm.ConversationList.Labels.Items[0].ColorIndex;
            Assert.Equal(1200, h.Vm.ConversationList.Conversations.Count);
            foreach (ConversationListItemViewModel row in h.Vm.ConversationList.Conversations)
            {
                Assert.True(row.HasPrimaryLabel);
                Assert.Equal(expected, row.PrimaryLabelColorIndex);
            }
        }
    }

    [Fact]
    public async Task OmnichannelRoom_UsesOmnichannelLabelsNotPersonalLabels()
    {
        ConversationRoomItem room = PublicRoom(s_room) with { Section = WorkspaceSection.Omnichannel };
        NotifyLevelWorkspaceHarness h = await StartAsync(room).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Vm.ConversationList.Labels.ApplyLabels([Label("Personal", 1, 0, [s_room])]);
            h.Vm.ConversationList.OmnichannelLabels.ApplyLabels([Label("Organization", 6, 0, [s_room])]);

            await h.Vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);

            ConversationListItemViewModel row = Assert.Single(h.Vm.ConversationList.Conversations);
            Assert.True(row.HasPrimaryLabel);
            Assert.Equal(6, row.PrimaryLabelColorIndex);
        }
    }

    [Fact]
    public async Task ColorEditedBetweenRefreshes_IsPickedUp()
    {
        NotifyLevelWorkspaceHarness h = await StartAsync(PublicRoom(s_room)).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Vm.ConversationList.Labels.ApplyLabels([Label("A", 2, 0, [s_room])]);
            Assert.Equal(2, Assert.Single(h.Vm.ConversationList.Conversations).PrimaryLabelColorIndex);

            h.Vm.ConversationList.Labels.Items[0].ColorIndex = 7;
            h.Push(NotifyLevelWorkspaceHarness.Incoming(s_room, 2));

            Assert.Equal(7, Assert.Single(h.Vm.ConversationList.Conversations).PrimaryLabelColorIndex);
        }
    }
}

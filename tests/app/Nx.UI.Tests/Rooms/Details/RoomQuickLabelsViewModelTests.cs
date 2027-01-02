// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace.Composer;
using Nx.UI.ViewModels.Workspace.Conversations.Labels;
using Nx.UI.ViewModels.Workspace.Rooms.Details;
using Xunit;

namespace Nx.UI.Tests.Rooms.Details;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class RoomQuickLabelsViewModelTests
{
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000e701");

    [Fact]
    public async Task SetRoomLabels_OverMaxLabelsPerRoom_IsBlockedBeforeAnyPacket_AtMaxPasses()
    {
        int total = ComposerLimits.MaxLabelsPerRoom + 1;
        List<Guid> labelIds = [];
        for (int i = 0; i < total; i++)
        {
            labelIds.Add(Guid.CreateVersion7());
        }

        // The first MaxLabelsPerRoom labels start assigned; the last one is the 33rd assignment.
        HashSet<Guid> assigned = [.. labelIds.GetRange(0, ComposerLimits.MaxLabelsPerRoom)];
        ConversationRoomItem room = Room(WorkspaceSection.InternalChat);
        IWorkspaceSession session = TestSessions.Substitute();
        IReadOnlyList<ConversationLabelItem> Snapshot()
        {
            List<ConversationLabelItem> items = new(total);
            for (int i = 0; i < total; i++)
            {
                items.Add(new ConversationLabelItem
                {
                    LabelId = labelIds[i],
                    Name = "L" + i,
                    ColorIndex = 1,
                    SortOrder = i,
                    RoomIds = assigned.Contains(labelIds[i]) ? [s_room] : [],
                });
            }

            return items;
        }

        _ = session.Labels.LoadLabelsAsync(Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult(Snapshot()));
        _ = session.Labels.SetRoomLabelsAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                assigned.Clear();
                foreach (Guid id in call.Arg<IReadOnlyList<Guid>>())
                {
                    _ = assigned.Add(id);
                }

                return Task.FromResult(OpStatus.Ok);
            });

        ConversationLabelManagerViewModel labels = Manager(session);
        labels.ApplyLabels(Snapshot());
        RoomQuickLabelsViewModel quickLabels = new(
            session, new LocalizationService(), () => room, labels, Manager(session), static () => true, static _ => { }, static _ => { }, static (_, _) => { });
        quickLabels.Rebuild(room);
        Assert.Equal(total, quickLabels.Items.Count);

        // The 33rd assignment is blocked locally and the item reverts.
        Guid overflow = labelIds[total - 1];
        QuickLabelAssignmentItemViewModel item = Find(quickLabels, overflow);
        Assert.False(item.IsAssigned);
        await item.ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = session.Labels.DidNotReceive().SetRoomLabelsAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>());
        Assert.False(Find(quickLabels, overflow).IsAssigned);

        // Dropping one and adding it back ends at exactly the maximum, which is sent.
        Guid first = labelIds[0];
        await Find(quickLabels, first).ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);
        session.Labels.ClearReceivedCalls();
        await Find(quickLabels, first).ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = session.Labels.Received(1).SetRoomLabelsAsync(
            s_room,
            Arg.Is<IReadOnlyList<Guid>>(ids => ids.Count == ComposerLimits.MaxLabelsPerRoom),
            Arg.Any<CancellationToken>());
        Assert.True(Find(quickLabels, first).IsAssigned);
    }

    [Fact]
    public async Task TogglingATag_WithoutTheRightToHandle_IsRefusedBeforeAnyPacket()
    {
        Guid tag = Guid.CreateVersion7();
        ConversationRoomItem room = Room(WorkspaceSection.Omnichannel);
        IWorkspaceSession session = TestSessions.Substitute();
        ConversationLabelManagerViewModel tags = Manager(session);
        tags.ApplyLabels([new ConversationLabelItem { LabelId = tag, Name = "VIP", ColorIndex = 1, SortOrder = 0, RoomIds = [] }]);
        int refusals = 0;
        RoomQuickLabelsViewModel quickLabels = new(
            session, new LocalizationService(), () => room, Manager(session), tags, static () => false, static _ => { }, _ => refusals++, static (_, _) => { });
        quickLabels.Rebuild(room);

        await Find(quickLabels, tag).ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(1, refusals);
        Assert.False(Find(quickLabels, tag).IsAssigned);
        _ = session.DidNotReceive().SetOmnichannelRoomTagsAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>());
    }

    private static ConversationRoomItem Room(WorkspaceSection section)
        => new()
        {
            RoomId = s_room,
            Section = section,
            Kind = ConversationKind.PublicChannel,
            Title = "general",
        };

    private static ConversationLabelManagerViewModel Manager(IWorkspaceSession session)
        => new(session.Labels, new LocalizationService(), static () => [], static () => { });

    private static QuickLabelAssignmentItemViewModel Find(RoomQuickLabelsViewModel quickLabels, Guid labelId)
    {
        for (int i = 0; i < quickLabels.Items.Count; i++)
        {
            if (quickLabels.Items[i].LabelId == labelId)
            {
                return quickLabels.Items[i];
            }
        }

        throw new InvalidOperationException("Quick label not found.");
    }
}

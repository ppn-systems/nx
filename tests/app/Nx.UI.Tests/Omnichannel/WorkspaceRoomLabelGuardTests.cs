// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase.Fakes;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Composer;
using Nx.UI.ViewModels.Workspace.Rooms;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources; view models are disposed via await using.")]
public sealed class WorkspaceRoomLabelGuardTests
{
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000e701");

    [Fact]
    public async Task RoomDetails_SetRoomLabels_OverMaxLabelsPerRoom_IsBlockedBeforeAnyPacket_AtMaxPasses()
    {
        int total = ComposerLimits.MaxLabelsPerRoom + 1;
        List<Guid> labelIds = [];
        for (int i = 0; i < total; i++)
        {
            labelIds.Add(Guid.CreateVersion7());
        }

        // The first MaxLabelsPerRoom labels start assigned; the last one is the 33rd assignment.
        HashSet<Guid> assigned = [.. labelIds.GetRange(0, ComposerLimits.MaxLabelsPerRoom)];

        ConversationRoomItem room = new()
        {
            RoomId = s_room,
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.PublicChannel,
            Title = "general",
            LastSeq = 1,
            LastActivityAtUtc = new DateTimeOffset(2026, 12, 18, 13, 0, 0, TimeSpan.Zero),
        };

        IWorkspaceSession session = ChannelVmFixture.CreateSession(OmnichannelPermissionSet.All);
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([room]));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([room]));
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

        _ = session.LoadCachedLabelsAsync(Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult(Snapshot()));
        _ = session.LoadLabelsAsync(Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult(Snapshot()));
        _ = session.SetRoomLabelsAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                assigned.Clear();
                foreach (Guid id in call.Arg<IReadOnlyList<Guid>>())
                {
                    _ = assigned.Add(id);
                }

                return Task.FromResult(OpStatus.Ok);
            });

        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 13, 15, 0, TimeSpan.Zero));
        WorkspaceViewModel vm = new(session, new SynchronousUIDispatcher(), new LocalizationService(), new InMemoryFilePickerService(), time);
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);
            await vm.SelectRoomAsync(s_room).ConfigureAwait(true);
            Assert.Equal(total, vm.Room.QuickRoomLabels.Count);
            session.ClearReceivedCalls();

            // The 33rd assignment is blocked locally and the item reverts.
            Guid overflow = labelIds[total - 1];
            QuickLabelAssignmentItemViewModel item = Find(vm, overflow);
            Assert.False(item.IsAssigned);
            await item.ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = session.DidNotReceive().SetRoomLabelsAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>());
            Assert.False(Find(vm, overflow).IsAssigned);

            // Dropping one and adding it back ends at exactly the maximum, which is sent.
            Guid first = labelIds[0];
            await Find(vm, first).ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);
            session.ClearReceivedCalls();
            await Find(vm, first).ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = session.Received(1).SetRoomLabelsAsync(
                s_room,
                Arg.Is<IReadOnlyList<Guid>>(ids => ids.Count == ComposerLimits.MaxLabelsPerRoom),
                Arg.Any<CancellationToken>());
            Assert.True(Find(vm, first).IsAssigned);
        }
    }

    private static QuickLabelAssignmentItemViewModel Find(WorkspaceViewModel vm, Guid labelId)
    {
        for (int i = 0; i < vm.Room.QuickRoomLabels.Count; i++)
        {
            if (vm.Room.QuickRoomLabels[i].LabelId == labelId)
            {
                return vm.Room.QuickRoomLabels[i];
            }
        }

        throw new InvalidOperationException("Quick label not found.");
    }
}

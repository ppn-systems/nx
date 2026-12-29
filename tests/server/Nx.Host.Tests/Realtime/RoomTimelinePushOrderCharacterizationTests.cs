// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat.Messages.S2C;
using Nx.Domain.Identifiers;
using Nx.Handlers.Realtime;
using Xunit;

namespace Nx.Host.Tests.Realtime;

/// <summary>
/// Characterizes that the room dispatcher delivers in enqueue order, not in <c>RoomSeq</c> order,
/// so clients must tolerate out-of-order timeline pushes.
/// </summary>
public sealed class RoomTimelinePushOrderCharacterizationTests
{
    private readonly RealtimeTestKit _kit = new();

    private ChatRealtimeNotifier Create() => new(_kit.Hub, _kit.Broadcaster, _kit.Groups, _kit.Registry);

    [Fact]
    public async Task Enqueue_Seq6BeforeSeq5_IsDeliveredInEnqueueOrder_NotSeqOrder()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        RoomId room = RoomId.NewVersion7();
        TestConnection reader = _kit.Connect(organization, RealtimeIds.NewMember());
        await _kit.Groups.AddToGroupAsync(RealtimeIds.Room(organization, room), reader.Connection, CancellationToken.None);
        await using ChatRealtimeNotifier notifier = this.Create();

        Task first = notifier.PublishRoomMessageCreatedAsync(organization, RealtimeHelpers.Message(organization, room, 6), null, CancellationToken.None);
        Task second = notifier.PublishRoomMessageCreatedAsync(organization, RealtimeHelpers.Message(organization, room, 5), null, CancellationToken.None);
        await Task.WhenAll(first, second).ConfigureAwait(true);

        List<long> delivered = [.. reader.Received.Select(p => RoomTimelineEvent.Deserialize(p.Bytes).Message.RoomSeq)];
        Assert.Equal([6L, 5L], delivered);
    }
}

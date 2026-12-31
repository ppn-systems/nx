// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Xunit;

namespace Nx.Application.Tests.Chat.Messages.Notifications;

/// <summary>
/// Pins the server notification rule to the parity matrix that the client gate asserts too
/// (<c>IncomingNotificationPolicyTests.ShouldNotify_MatchesServerParityMatrix</c>). Change both together.
/// </summary>
public sealed class NotificationPolicyClientParityTests
{
    // Columns: plain, direct mention, @all, quote-reply.
    private static readonly (RoomKind Kind, NotifyLevel Level, bool[] Cells)[] s_matrix =
    [
        (RoomKind.Direct, NotifyLevel.Default, [true, true, true, true]),
        (RoomKind.Direct, NotifyLevel.All, [true, true, true, true]),
        (RoomKind.Direct, NotifyLevel.Mentions, [true, true, true, true]),
        (RoomKind.Direct, NotifyLevel.None, [false, true, false, false]),
        (RoomKind.PrivateChannel, NotifyLevel.Default, [true, true, true, true]),
        (RoomKind.PrivateChannel, NotifyLevel.All, [true, true, true, true]),
        (RoomKind.PrivateChannel, NotifyLevel.Mentions, [false, true, true, true]),
        (RoomKind.PrivateChannel, NotifyLevel.None, [false, true, false, false]),
        (RoomKind.PublicChannel, NotifyLevel.Default, [false, true, true, true]),
        (RoomKind.PublicChannel, NotifyLevel.All, [true, true, true, true]),
        (RoomKind.PublicChannel, NotifyLevel.Mentions, [false, true, true, true]),
        (RoomKind.PublicChannel, NotifyLevel.None, [false, true, false, false]),
    ];

    [Fact]
    public void EvaluateReason_MatchesParityMatrix()
    {
        int checkedCells = 0;
        foreach ((RoomKind kind, NotifyLevel level, bool[] cells) in s_matrix)
        {
            RoomMemberRecord recipient = new()
            {
                OrganizationId = OrganizationId.NewVersion7(),
                RoomId = RoomId.NewVersion7(),
                MemberId = MemberId.NewVersion7(),
                NotifyLevel = level,
            };

            bool[] actual =
            [
                NotificationPolicy.EvaluateReason(kind, recipient, false, false, false) is not null,
                NotificationPolicy.EvaluateReason(kind, recipient, true, false, false) is not null,
                NotificationPolicy.EvaluateReason(kind, recipient, false, true, false) is not null,
                NotificationPolicy.EvaluateReason(kind, recipient, false, false, true) is not null,
            ];

            Assert.True(System.Linq.Enumerable.SequenceEqual(cells, actual), $"{kind}/{level}: expected [{string.Join(",", cells)}] got [{string.Join(",", actual)}]");
            checkedCells += cells.Length;
        }

        Assert.Equal(48, checkedCells);
    }
}

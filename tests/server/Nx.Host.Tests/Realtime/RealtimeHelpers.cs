// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Identifiers;

namespace Nx.Host.Tests.Realtime;

internal static class RealtimeHelpers
{
    public static MessageRecord Message(OrganizationId organization, RoomId room, long seq, MemberId? sender = null)
        => new()
        {
            OrganizationId = organization,
            Id = MessageId.NewVersion7(),
            RoomId = room,
            SenderId = sender ?? RealtimeIds.NewMember(),
            RoomSeq = seq,
        };

    public static IReadOnlyList<T> Of<T>(params T[] items) => items;
}

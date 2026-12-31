// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Domain.Chat.Messages;

namespace Nx.Application.Tests.Chat;

/// <summary>Reads a <see cref="RoomDelta"/> as its rows and paging flag, for tests that need no more.</summary>
internal static class RoomDeltaTestExtensions
{
    public static void Deconstruct(this RoomDelta delta, out bool limited, out IReadOnlyList<MessageRecord> messages)
    {
        limited = delta.Limited;
        messages = delta.Messages;
    }
}

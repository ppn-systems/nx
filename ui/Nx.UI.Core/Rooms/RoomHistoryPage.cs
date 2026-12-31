// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.UI.Core.Messages;

namespace Nx.UI.Core.Rooms;

/// <summary>
/// One page of an internal room's history: the newest rows below the sequence asked for, oldest first.
/// </summary>
/// <param name="Status">The server's answer.</param>
/// <param name="HasMore">Whether older rows exist below this page.</param>
/// <param name="Messages">The rows; empty unless <paramref name="Status"/> is <see cref="OpStatus.Ok"/>.</param>
public sealed record RoomHistoryPage(OpStatus Status, bool HasMore, IReadOnlyList<ChatMessageItem> Messages)
{
    /// <summary>
    /// For a page read around a message: the sequence it was read below, or 0 when there is no such message to read.
    /// </summary>
    public long BeforeRoomSeq { get; init; }
}

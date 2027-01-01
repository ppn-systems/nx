// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;

namespace Nx.Socket.Chat.Messages;

/// <summary>
/// Outcome of loading the other members' read positions. <paramref name="MemberIds"/> is empty for aggregate (large-room) replies.
/// </summary>
public sealed record RoomReadStatesOutcome(
    OpStatus Status,
    bool ReceiptsEnabled,
    bool IsAggregate,
    IReadOnlyList<Guid> MemberIds,
    IReadOnlyList<long> ReadSeqs);

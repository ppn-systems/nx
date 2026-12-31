// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Domain.Chat.Messages;

namespace Nx.Abstractions.Persistence.Chat.Messages;

/// <summary>One member's catch-up of a room: the changed rows, and what that member no longer sees.</summary>
/// <param name="Limited"><paramref name="Messages"/> is the newest page and the client replaces its local copy.</param>
/// <param name="Messages">Visible rows in ascending sequence order.</param>
/// <param name="ClearedUpToSeq">The member's cleared-before sequence.</param>
/// <param name="HiddenMessageIds">Ids the member hid from the asked sequence up; empty when there are more than one reply names, which also sets <paramref name="Limited"/>.</param>
public sealed record RoomDelta(
    bool Limited,
    IReadOnlyList<MessageRecord> Messages,
    long ClearedUpToSeq,
    IReadOnlyList<Guid> HiddenMessageIds);

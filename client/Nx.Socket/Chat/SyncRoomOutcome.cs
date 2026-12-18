// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;

namespace Nx.Socket.Chat;

/// <summary>
/// Client outcome of <c>SyncRoom</c>.
/// </summary>
public sealed record SyncRoomOutcome(
    OpStatus Status,
    Guid RoomId,
    long HeadSeq,
    bool Limited,
    IReadOnlyList<ChatMessageSnapshot> Messages)
{
    /// <summary>Gets a value indicating whether the sync succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}

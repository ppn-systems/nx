// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Contracts.Chat;
using Nx.Contracts.Common;

namespace Nx.Socket.Chat;

/// <summary>
/// Client outcome of <c>OpenDirectRoom</c> or <c>CreateChannel</c>.
/// </summary>
public sealed record OpenRoomOutcome(
    OpStatus Status,
    Guid RoomId,
    RoomKindWire Kind,
    bool Created,
    long LastSeq,
    int MetadataVersion)
{
    /// <summary>Gets a value indicating whether the operation succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}

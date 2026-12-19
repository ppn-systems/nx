// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;

namespace Nx.Socket.Abstractions;

/// <summary>
/// Per-member emoji reactions on room messages. The change itself is delivered back through the room timeline push.
/// </summary>
public interface IChatReactionSocketClient
{
    /// <summary>Sets or replaces the caller's single reaction on a message.</summary>
    Task<OpStatus> SetReactionAsync(Guid roomId, Guid messageId, string emoji, CancellationToken ct = default);

    /// <summary>Removes the caller's reaction from a message.</summary>
    Task<OpStatus> RemoveReactionAsync(Guid roomId, Guid messageId, CancellationToken ct = default);
}

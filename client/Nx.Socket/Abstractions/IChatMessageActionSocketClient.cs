// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;

namespace Nx.Socket.Abstractions;

/// <summary>
/// Per-message write actions on existing room messages. The change itself is delivered back through the room timeline push.
/// </summary>
public interface IChatMessageActionSocketClient
{
    /// <summary>Replaces the text body of the caller's own message.</summary>
    Task<OpStatus> EditMessageAsync(Guid roomId, Guid messageId, string body, CancellationToken ct = default);

    /// <summary>Recalls a message, erasing its content and leaving a tombstone.</summary>
    Task<OpStatus> RecallMessageAsync(Guid roomId, Guid messageId, CancellationToken ct = default);
}

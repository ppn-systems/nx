// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Chat;

/// <summary>
/// Segregated application service handling message submission and monotonic read-cursor advancement.
/// </summary>
public interface IRoomMessagingService
{
    /// <summary>Sends a message (or inline quote-reply) idempotently and fans out after commit.</summary>
    Task<SendMessageResult> SendMessageAsync(
        RequestContext context,
        SendMessageCommand command,
        CancellationToken ct = default);

    /// <summary>Advances the caller's monotonic read cursor in a room.</summary>
    Task<OpStatus> MarkRoomReadAsync(
        RequestContext context,
        RoomId roomId,
        long upToRoomSeq,
        CancellationToken ct = default);
}

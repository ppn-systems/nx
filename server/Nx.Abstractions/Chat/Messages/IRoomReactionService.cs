// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Chat.Messages;

/// <summary>
/// Segregated application service for per-member emoji reactions on room messages.
/// </summary>
public interface IRoomReactionService
{
    /// <summary>Sets or replaces the caller's single reaction on a message.</summary>
    Task<OpStatus> SetReactionAsync(
        RequestContext context,
        RoomId roomId,
        MessageId messageId,
        string emoji,
        CancellationToken ct = default);

    /// <summary>Removes the caller's reaction from a message.</summary>
    Task<OpStatus> RemoveReactionAsync(
        RequestContext context,
        RoomId roomId,
        MessageId messageId,
        CancellationToken ct = default);
}

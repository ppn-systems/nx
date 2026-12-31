// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Chat.Messages;

/// <summary>
/// Segregated application service for per-message write actions on an existing message (edit and recall).
/// </summary>
public interface IRoomMessageActionService
{
    /// <summary>Replaces the body of the caller's own text message.</summary>
    Task<OpStatus> EditMessageAsync(
        RequestContext context,
        RoomId roomId,
        MessageId messageId,
        string body,
        CancellationToken ct = default);

    /// <summary>Recalls a message (author inside the recall window, or a room moderator / organization administrator who is a room member).</summary>
    Task<OpStatus> RecallMessageAsync(
        RequestContext context,
        RoomId roomId,
        MessageId messageId,
        CancellationToken ct = default);
}

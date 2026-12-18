// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;

namespace Nx.Abstractions.Persistence.Omnichannel;

/// <summary>
/// Persistence port for queued recall and reaction actions and their connector dispatch.
/// Every tenant method takes <see cref="OrganizationId"/> first and runs under forced row-level security.
/// </summary>
public interface IMessageActionStore
{
    /// <summary>
    /// Queues a recall of an outbound message. Returns <see langword="null"/> when the message is not in the conversation;
    /// <see cref="EnqueueActionResult.Created"/> is <see langword="false"/> when a live recall already exists or the message is already recalled.
    /// </summary>
    Task<EnqueueActionResult?> EnqueueRecallAsync(
        OrganizationId organizationId,
        Guid conversationId,
        Guid messageId,
        MemberId requestedByMemberId,
        DateTimeOffset now,
        CancellationToken ct = default);

    /// <summary>Queues an agent reaction on a message; returns <see langword="null"/> when the message is not in the conversation.</summary>
    Task<EnqueueActionResult?> EnqueueReactionAsync(
        OrganizationId organizationId,
        Guid conversationId,
        Guid messageId,
        MemberId requestedByMemberId,
        Reaction reaction,
        DateTimeOffset now,
        CancellationToken ct = default);

    /// <summary>Gets the target data of a recall or react job (connector only), or <see langword="null"/>.</summary>
    Task<ActionDispatch?> GetActionDispatchAsync(OrganizationId organizationId, Guid jobId, CancellationToken ct = default);

    /// <summary>Marks a recall or react job as sent without touching the target message.</summary>
    Task CompleteActionJobAsync(OrganizationId organizationId, Guid jobId, CancellationToken ct = default);
}

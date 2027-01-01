// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Messaging;

namespace Nx.Abstractions.Persistence.Omnichannel.Messaging;

/// <summary>
/// Persistence port for queued reaction actions and their connector dispatch.
/// Every tenant method takes <see cref="OrganizationId"/> first and runs under forced row-level security.
/// </summary>
public interface IReactionJobStore
{
    /// <summary>Queues an agent reaction on a message; returns <see langword="null"/> when the message is not in the conversation.</summary>
    Task<EnqueueReactionResult?> EnqueueReactionAsync(
        OrganizationId organizationId,
        Guid conversationId,
        Guid messageId,
        MemberId requestedByMemberId,
        Reaction reaction,
        DateTimeOffset now,
        CancellationToken ct = default);

    /// <summary>Gets the target data of a reaction job (connector only), or <see langword="null"/>.</summary>
    Task<ReactionDispatch?> GetReactionDispatchAsync(OrganizationId organizationId, Guid jobId, CancellationToken ct = default);

    /// <summary>Marks a reaction job as sent without touching the target message.</summary>
    Task CompleteReactionJobAsync(OrganizationId organizationId, Guid jobId, CancellationToken ct = default);
}

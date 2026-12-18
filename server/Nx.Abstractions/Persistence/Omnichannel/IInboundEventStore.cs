// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;

namespace Nx.Abstractions.Persistence.Omnichannel;

/// <summary>
/// Persistence port for the raw provider event inbox of the connectors.
/// Every tenant method takes <see cref="OrganizationId"/> first and runs under forced row-level security.
/// </summary>
public interface IInboundEventStore
{
    /// <summary>Queues a raw provider event; returns <see langword="false"/> when the provider key already exists.</summary>
    Task<bool> TryEnqueueInboundEventAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        string providerEventKey,
        string payloadJson,
        CancellationToken ct = default);

    /// <summary>Claims up to <paramref name="limit"/> unprocessed inbound events (<c>FOR UPDATE SKIP LOCKED</c>).</summary>
    Task<IReadOnlyList<InboundEventRecord>> ClaimInboundEventsAsync(OrganizationId organizationId, int limit, CancellationToken ct = default);

    /// <summary>Marks an inbound event processed.</summary>
    Task MarkInboundEventProcessedAsync(OrganizationId organizationId, Guid eventId, CancellationToken ct = default);

    /// <summary>Releases an inbound event for retry and records the error.</summary>
    Task MarkInboundEventFailedAsync(OrganizationId organizationId, Guid eventId, string errorMessage, CancellationToken ct = default);
}

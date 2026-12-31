// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Inbound;

namespace Nx.Abstractions.Persistence.Omnichannel.Inbound;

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

    /// <summary>
    /// Says whether the account already holds <paramref name="providerEventKey"/>, processed or not. A hint that saves work
    /// before an enqueue: another copy may arrive right after a <see langword="false"/>, so only
    /// <see cref="TryEnqueueInboundEventAsync"/> decides.
    /// </summary>
    Task<bool> InboundEventExistsAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        string providerEventKey,
        CancellationToken ct = default);

    /// <summary>
    /// Claims up to <paramref name="limit"/> unprocessed inbound events (<c>FOR UPDATE SKIP LOCKED</c>). Events that await
    /// media re-hosting are skipped while younger than <see cref="IInboundMediaStore.MediaHold"/>.
    /// </summary>
    Task<IReadOnlyList<InboundEventRecord>> ClaimInboundEventsAsync(OrganizationId organizationId, int limit, CancellationToken ct = default);

    /// <summary>Marks an inbound event processed.</summary>
    Task MarkInboundEventProcessedAsync(OrganizationId organizationId, Guid eventId, CancellationToken ct = default);

    /// <summary>
    /// Replaces the payload of events processed before <paramref name="processedBefore"/> with <c>{}</c>; the
    /// <c>provider_event_key</c> stays so idempotency is kept. Returns the number of rows redacted.
    /// <paramref name="limit"/> must be positive.
    /// </summary>
    Task<int> RedactProcessedInboundPayloadsAsync(OrganizationId organizationId, DateTimeOffset processedBefore, int limit, CancellationToken ct = default);

    /// <summary>
    /// Replaces the payload of events dead-lettered before <paramref name="deadLetteredBefore"/> with <c>{}</c>, unless the
    /// organization is under legal hold. The <c>provider_event_key</c>, the error code and the dead-letter state stay.
    /// Returns the number of rows redacted. <paramref name="limit"/> must be positive.
    /// </summary>
    Task<int> RedactDeadLetteredInboundPayloadsAsync(OrganizationId organizationId, DateTimeOffset deadLetteredBefore, int limit, CancellationToken ct = default);

    /// <summary>
    /// Releases an inbound event for a later retry: clears the lease, records <paramref name="errorCode"/> and schedules
    /// the next attempt after <paramref name="retryDelay"/> on the database clock. <see cref="TimeSpan.Zero"/> makes it
    /// claimable at once; a negative delay throws <see cref="ArgumentOutOfRangeException"/>. The error code is a short
    /// machine code, never message text, names or phone numbers.
    /// </summary>
    Task ReleaseInboundEventAsync(
        OrganizationId organizationId,
        Guid eventId,
        string errorCode,
        TimeSpan retryDelay,
        CancellationToken ct = default);

    /// <summary>
    /// Dead-letters an inbound event: it is never claimed again, stays unprocessed and keeps <paramref name="errorCode"/>
    /// (a short machine code, never message text, names or phone numbers).
    /// </summary>
    Task DeadLetterInboundEventAsync(OrganizationId organizationId, Guid eventId, string errorCode, CancellationToken ct = default);

    /// <summary>Counts the unprocessed dead-lettered inbound events of the organization.</summary>
    Task<int> CountDeadLetteredInboundEventsAsync(OrganizationId organizationId, CancellationToken ct = default);
}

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

    /// <summary>
    /// Claims up to <paramref name="limit"/> unprocessed inbound events (<c>FOR UPDATE SKIP LOCKED</c>). Messenger events that await
    /// media re-hosting are skipped while younger than <see cref="IMessengerMediaEventStore.MessengerMediaHold"/>.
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

/// <summary>
/// Connector-side port of the Messenger media hold: the Messenger connector re-hosts the attachment of a staged event (payload
/// version 1 with a provider URL) and rewrites the payload (version 2, no URL) before the Host applies it. Every method takes
/// <see cref="OrganizationId"/> first and runs under forced row-level security.
/// </summary>
public interface IMessengerMediaEventStore
{
    /// <summary>
    /// How long <see cref="IInboundEventStore.ClaimInboundEventsAsync"/> withholds a Messenger event that still awaits media re-hosting (payload version 1
    /// with a provider URL) so the connector can re-host it first. After the hold the Host applies the event with its placeholder body:
    /// a down connector degrades a message, it never blocks it.
    /// </summary>
    static readonly TimeSpan MessengerMediaHold = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Claims up to <paramref name="limit"/> Messenger events of <paramref name="channelAccountId"/> that still await media re-hosting
    /// (payload version 1 with a provider URL, younger than <see cref="MessengerMediaHold"/>) for the connector.
    /// </summary>
    Task<IReadOnlyList<InboundEventRecord>> ClaimMessengerMediaEventsAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        int limit,
        CancellationToken ct = default);

    /// <summary>
    /// Compare-and-set: replaces the payload of an event that still awaits media with <paramref name="rewrittenPayloadJson"/> (no
    /// provider URL), resets its attempts and wakes the Host worker. <paramref name="errorCode"/> is a short machine code or
    /// <see langword="null"/>. Returns whether a row changed.
    /// </summary>
    Task<bool> CompleteMessengerMediaAsync(
        OrganizationId organizationId,
        Guid eventId,
        string rewrittenPayloadJson,
        string? errorCode,
        CancellationToken ct = default);

    /// <summary>
    /// Releases an event that awaits media for a later connector retry after <paramref name="retryDelay"/>; a negative delay throws
    /// <see cref="ArgumentOutOfRangeException"/>. Returns whether a row changed.
    /// </summary>
    Task<bool> ReleaseMessengerMediaAsync(
        OrganizationId organizationId,
        Guid eventId,
        string errorCode,
        TimeSpan retryDelay,
        CancellationToken ct = default);
}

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
/// Connector-side port of the media hold: a staged event with an attachment that still carries a source URL is re-hosted by its
/// connector, which rewrites the payload without any URL before the Host applies it. Every method takes
/// <see cref="OrganizationId"/> first and runs under forced row-level security.
/// </summary>
public interface IInboundMediaStore
{
    /// <summary>
    /// How long <see cref="IInboundEventStore.ClaimInboundEventsAsync"/> withholds an event that still awaits media re-hosting
    /// so the connector can re-host it first. After the hold the Host applies the event with its placeholder body:
    /// a down connector degrades a message, it never blocks it.
    /// </summary>
    static readonly TimeSpan MediaHold = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Claims up to <paramref name="limit"/> events of <paramref name="channelAccountId"/> that still await media re-hosting
    /// (younger than <see cref="MediaHold"/>) for the connector.
    /// </summary>
    Task<IReadOnlyList<InboundEventRecord>> ClaimMediaEventsAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        int limit,
        CancellationToken ct = default);

    /// <summary>
    /// Compare-and-set: replaces the payload of an event that still awaits media with <paramref name="rewrittenPayloadJson"/> (no
    /// source URL), resets its attempts and wakes the Host worker. <paramref name="errorCode"/> is a short machine code or
    /// <see langword="null"/>. Returns whether a row changed.
    /// </summary>
    Task<bool> CompleteMediaAsync(
        OrganizationId organizationId,
        Guid eventId,
        string rewrittenPayloadJson,
        string? errorCode,
        CancellationToken ct = default);

    /// <summary>
    /// Releases an event that awaits media for a later connector retry after <paramref name="retryDelay"/>; a negative delay throws
    /// <see cref="ArgumentOutOfRangeException"/>. Returns whether a row changed.
    /// </summary>
    Task<bool> ReleaseMediaAsync(
        OrganizationId organizationId,
        Guid eventId,
        string errorCode,
        TimeSpan retryDelay,
        CancellationToken ct = default);
}

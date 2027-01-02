// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Persistence.Omnichannel.Messaging;

/// <summary>
/// Publishes transient provider live signals (typing, receipts, VoIP, sync) from a connector to <c>Nx.Host</c>
/// using only internal identifiers and short numeric/word codes.
/// </summary>
public interface IChannelLiveSignalStore
{
    /// <summary>Resolves the internal conversation (if any) and emits a PostgreSQL notification for the live signal.</summary>
    Task PublishLiveSignalAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        string providerThreadId,
        int signalKind,
        string summaryCode,
        long timestampUnixMs,
        CancellationToken ct = default);
}

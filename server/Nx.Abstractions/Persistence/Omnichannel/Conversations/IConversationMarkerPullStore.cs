// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Conversations;

namespace Nx.Abstractions.Persistence.Omnichannel.Conversations;

/// <summary>
/// Connector-side persistence port of the provider marker pull: reads the local marker states of one channel account and writes
/// the changes read from the provider. A pending local intent or a local write after the read always wins, enforced inside the
/// write statement. Every method is scoped by organization.
/// </summary>
public interface IConversationMarkerPullStore
{
    /// <summary>
    /// Reads the marker states of all conversations of one channel account, each once, together with the database time the read
    /// started. A conversation created or erased while the read runs may be left to the next read.
    /// </summary>
    Task<ConversationMarkerLocalSnapshot> ReadMarkerStatesAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct = default);

    /// <summary>Writes provider changes unless a local intent is pending or the marker was written after <paramref name="readAt"/>.</summary>
    /// <returns>How many conversations changed.</returns>
    Task<int> ApplyPulledMarkersAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        IReadOnlyList<ConversationMarkerPulledChange> changes,
        DateTimeOffset readAt,
        CancellationToken ct = default);
}

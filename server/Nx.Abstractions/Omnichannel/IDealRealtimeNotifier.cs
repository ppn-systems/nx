// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Deals;

namespace Nx.Abstractions.Omnichannel;

/// <summary>Best-effort realtime pushes about deals, sent after the change is committed.</summary>
public interface IDealRealtimeNotifier
{
    /// <summary>
    /// Sends the deals of one contact to who may see the contact through <paramref name="conversations"/> (without one, the
    /// managers and <paramref name="addedBy"/>, the member who added the contact; empty = none), and, when the step a row shows may have changed, the rows too.
    /// </summary>
    Task PublishDealsChangedAsync(
        OrganizationId organizationId,
        IReadOnlyList<DealRecord> deals,
        IReadOnlyList<ConversationSummary> conversations,
        bool conversationsChanged,
        Guid addedBy,
        CancellationToken ct = default);

    /// <summary>
    /// Sends the steps of every pipeline, archived ones included, to everyone who may read them; when one event cannot hold
    /// them, it says only that they changed.
    /// </summary>
    Task PublishDealStagesChangedAsync(OrganizationId organizationId, DealStageSet stages, CancellationToken ct = default);
}

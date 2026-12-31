// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.FollowUps;

namespace Nx.Abstractions.Omnichannel;

/// <summary>Pushes follow-up changes to connected agents, after the change committed and best-effort.</summary>
public interface IFollowUpRealtimeNotifier
{
    /// <summary>
    /// Publishes the open follow-up of a contact to those who receive a change of that contact: the audience of each of
    /// its <paramref name="conversations"/>, or without one the managers and <paramref name="addedBy"/>, the member who added
    /// the contact (empty = none).
    /// </summary>
    Task PublishFollowUpChangedAsync(
        OrganizationId organizationId,
        Guid contactId,
        FollowUpRecord? open,
        IReadOnlyList<ConversationSummary> conversations,
        Guid addedBy,
        CancellationToken ct = default);

    /// <summary>Tells the connections of the member a follow-up is for that it is due.</summary>
    Task PublishFollowUpDueAsync(OrganizationId organizationId, FollowUpRecord followUp, CancellationToken ct = default);
}

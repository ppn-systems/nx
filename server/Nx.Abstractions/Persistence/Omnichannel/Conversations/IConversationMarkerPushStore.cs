// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Conversations;

namespace Nx.Abstractions.Persistence.Omnichannel.Conversations;

/// <summary>
/// Connector-side persistence port of the conversation marker push outbox. Every completing method is guarded by the intent
/// version: when a newer intent replaced the row while it was in flight, the call changes nothing and the newer intent is
/// flushed on the next pass (latest intent wins). Every method is scoped by organization.
/// </summary>
public interface IConversationMarkerPushStore
{
    /// <summary>Claims due rows of one channel account under a lease.</summary>
    Task<IReadOnlyList<ConversationMarkerPush>> ClaimDueMarkerPushesAsync(OrganizationId organizationId, Guid channelAccountId, int limit, CancellationToken ct = default);

    /// <summary>Deletes a flushed row.</summary>
    Task CompleteMarkerPushAsync(OrganizationId organizationId, Guid conversationId, ConversationMarkerKind kind, long intentVersion, CancellationToken ct = default);

    /// <summary>Records a failed attempt (attempts + 1) and the next attempt time.</summary>
    Task FailMarkerPushAsync(
        OrganizationId organizationId,
        Guid conversationId,
        ConversationMarkerKind kind,
        long intentVersion,
        string errorCode,
        DateTimeOffset nextAttemptAt,
        CancellationToken ct = default);

    /// <summary>Gives a claimed row back without consuming an attempt.</summary>
    Task ReleaseMarkerPushAsync(OrganizationId organizationId, Guid conversationId, ConversationMarkerKind kind, long intentVersion, DateTimeOffset nextAttemptAt, CancellationToken ct = default);

    /// <summary>
    /// Writes the previous value back as the effective value and deletes the row. The write announces the conversation with an
    /// ids-only notification, so apps stop showing the refused value; a stale intent version changes and announces nothing.
    /// </summary>
    Task RevertMarkerPushAsync(OrganizationId organizationId, Guid conversationId, ConversationMarkerKind kind, long intentVersion, string errorCode, CancellationToken ct = default);
}

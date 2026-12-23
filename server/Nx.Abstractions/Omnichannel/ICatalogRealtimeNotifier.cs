// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel.QuickReplies;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Tags;

namespace Nx.Abstractions.Omnichannel;

/// <summary>
/// Pushes changes of the tag and quick-reply catalogs to connected agents. Implementations deliver only after the change committed
/// and are best-effort: clients converge through the sync operations.
/// </summary>
public interface ICatalogRealtimeNotifier
{
    /// <summary>Publishes the full tag catalog (including archived tags) to every omnichannel reader.</summary>
    Task PublishTagsChangedAsync(OrganizationId organizationId, IReadOnlyList<TagRecord> tags, CancellationToken ct = default);

    /// <summary>Publishes a quick-reply change: organization scope to every reader, personal scope only to <paramref name="ownerMemberId"/>.</summary>
    Task PublishQuickRepliesChangedAsync(
        OrganizationId organizationId,
        QuickReplyScope scope,
        MemberId? ownerMemberId,
        CancellationToken ct = default);
}

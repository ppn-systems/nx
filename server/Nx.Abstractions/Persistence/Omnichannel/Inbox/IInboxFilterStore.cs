// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Inbox;

namespace Nx.Abstractions.Persistence.Omnichannel.Inbox;

/// <summary>The filtered reads of the inbox.</summary>
public interface IInboxFilterStore
{
    /// <summary>
    /// Reads at most <paramref name="limit"/> conversations that pass <paramref name="filter"/>, after
    /// <paramref name="after"/>. With <paramref name="applyVisibility"/> only those the account's visibility mode shows the member.
    /// </summary>
    Task<InboxPage> ListAsync(
        OrganizationId organizationId,
        MemberId memberId,
        bool applyVisibility,
        InboxFilter filter,
        InboxCursor? after,
        int limit,
        CancellationToken ct = default);

    /// <summary>
    /// Counts the conversations of the given accounts (empty = all) under the same visibility. Each of the three figures is
    /// at most 100: a larger number is returned as 100, which the clients show as "99+".
    /// </summary>
    Task<InboxCounts> CountAsync(
        OrganizationId organizationId,
        MemberId memberId,
        bool applyVisibility,
        IReadOnlyList<Guid> channelAccountIds,
        CancellationToken ct = default);
}

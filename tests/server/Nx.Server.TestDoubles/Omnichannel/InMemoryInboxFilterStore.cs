// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Omnichannel.Inbox;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Inbox;

namespace Nx.Server.TestDoubles.Omnichannel;

/// <summary>
/// Records what the filtered inbox is asked and answers with what a test set. What passes a filter is decided by the
/// PostgreSQL statements and tested there.
/// </summary>
public sealed class InMemoryInboxFilterStore : IInboxFilterStore
{
    /// <summary>Gets the page reads, in order.</summary>
    public List<(OrganizationId Organization, MemberId Member, bool ApplyVisibility, InboxFilter Filter, InboxCursor? After, int Limit)> Lists { get; } = [];

    /// <summary>Gets the count reads, in order.</summary>
    public List<(OrganizationId Organization, MemberId Member, bool ApplyVisibility, IReadOnlyList<Guid> Accounts)> Counts { get; } = [];

    /// <summary>Gets or sets the page to answer with.</summary>
    public InboxPage Page { get; set; } = new([], null);

    /// <summary>Gets or sets the counts to answer with.</summary>
    public InboxCounts Totals { get; set; } = new(0, 0, 0);

    /// <inheritdoc />
    public Task<InboxPage> ListAsync(
        OrganizationId organizationId,
        MemberId memberId,
        bool applyVisibility,
        InboxFilter filter,
        InboxCursor? after,
        int limit,
        CancellationToken ct = default)
    {
        this.Lists.Add((organizationId, memberId, applyVisibility, filter, after, limit));
        return Task.FromResult(this.Page);
    }

    /// <inheritdoc />
    public Task<InboxCounts> CountAsync(
        OrganizationId organizationId,
        MemberId memberId,
        bool applyVisibility,
        IReadOnlyList<Guid> channelAccountIds,
        CancellationToken ct = default)
    {
        this.Counts.Add((organizationId, memberId, applyVisibility, channelAccountIds));
        return Task.FromResult(this.Totals);
    }
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Polls;

namespace Nx.Abstractions.Persistence.Omnichannel;

/// <summary>Writes what a provider read said about a stored poll. The row itself comes into being with its message.</summary>
public interface IChannelPollStore
{
    /// <summary>
    /// Stores the results of one read. Nothing is written for a poll that is not there under this provider id, for a recalled or
    /// blanked message, or when the stored read started later than this one.
    /// </summary>
    /// <returns><see langword="true"/> when the results were stored.</returns>
    Task<bool> ApplySnapshotAsync(OrganizationId organizationId, Guid conversationId, long seq, ChannelPollSnapshot snapshot, CancellationToken ct);
}

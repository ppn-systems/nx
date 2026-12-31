// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Identity.Audit;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Persistence.Omnichannel.Accounts;

/// <summary>
/// Persistence port for channel account lifecycle audit rows written outside <c>Nx.Host</c> (for example by the isolated Zalo connector).
/// </summary>
public interface IChannelAccountAuditStore
{
    /// <summary>
    /// Appends one audit row for a channel account lifecycle event in its own tenant transaction.
    /// Never carries secrets, phone numbers or provider ids.
    /// </summary>
    Task RecordChannelAccountEventAsync(
        OrganizationId organizationId,
        MemberId? actorMemberId,
        AuditAction action,
        Guid channelAccountId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);
}

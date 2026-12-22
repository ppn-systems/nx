// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;

namespace Nx.Abstractions.Persistence.Omnichannel;

/// <summary>
/// Persistence port that applies one inbound provider message exactly once.
/// Every tenant method takes <see cref="OrganizationId"/> first and runs under forced row-level security.
/// </summary>
public interface IInboundMessageStore
{
    /// <summary>Applies one inbound provider message exactly once (identity, contact, conversation, message) in one transaction.</summary>
    Task<ApplyInboundResult> ApplyInboundMessageAsync(OrganizationId organizationId, InboundMessageInput input, CancellationToken ct = default);
}

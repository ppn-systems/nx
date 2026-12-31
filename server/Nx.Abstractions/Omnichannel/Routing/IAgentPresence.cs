// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Omnichannel.Routing;

/// <summary>
/// Reports whether a member is online (has at least one live authenticated connection). Implemented by the
/// connection layer so the application layer never depends on transport types.
/// </summary>
public interface IAgentPresence
{
    /// <summary>Returns whether the member currently has a live authenticated connection.</summary>
    bool IsOnline(OrganizationId organizationId, MemberId memberId);
}

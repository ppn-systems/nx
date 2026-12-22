// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Retention;

namespace Nx.Abstractions.Persistence.Retention;

/// <summary>Resolves the retention policy that applies to one organization.</summary>
public interface IRetentionPolicyProvider
{
    /// <summary>Gets the policy for <paramref name="organizationId"/>.</summary>
    ValueTask<RetentionPolicy> GetAsync(OrganizationId organizationId, CancellationToken ct = default);
}

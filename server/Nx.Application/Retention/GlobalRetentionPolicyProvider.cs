// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Retention;
using Nx.Domain.Identifiers;
using Nx.Domain.Retention;

namespace Nx.Application.Retention;

/// <summary>Returns the same process-wide policy for every organization (there are no per-organization settings yet).</summary>
public sealed class GlobalRetentionPolicyProvider : IRetentionPolicyProvider
{
    private readonly RetentionPolicy _policy;

    /// <summary>Initializes a provider over a validated <paramref name="policy"/>.</summary>
    public GlobalRetentionPolicyProvider(RetentionPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        policy.Validate();
        _policy = policy;
    }

    /// <inheritdoc />
    public ValueTask<RetentionPolicy> GetAsync(OrganizationId organizationId, CancellationToken ct = default)
        => ValueTask.FromResult(_policy);
}

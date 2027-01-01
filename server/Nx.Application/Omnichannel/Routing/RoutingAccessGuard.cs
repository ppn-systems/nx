// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence;
using Nx.Contracts.Common;

namespace Nx.Application.Omnichannel.Routing;

/// <summary>Re-checks the caller on every request: an active member holding the required permission.</summary>
public sealed class RoutingAccessGuard
{
    private readonly IMemberDirectoryReader _members;

    /// <summary>Initializes a new <see cref="RoutingAccessGuard"/>.</summary>
    public RoutingAccessGuard(IMemberDirectoryReader members)
    {
        ArgumentNullException.ThrowIfNull(members);
        _members = members;
    }

    /// <summary>Returns <see cref="OpStatus.Unauthorized"/> for an inactive caller, <see cref="OpStatus.Forbidden"/> without the permission, otherwise <see cref="OpStatus.Ok"/>.</summary>
    public Task<OpStatus> RequirePermissionAsync(RequestContext context, string permission, CancellationToken ct)
        => OmnichannelAccess.RequirePermissionAsync(_members, context, permission, ct);
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence;
using Nx.Application.Chat;
using Nx.Contracts.Common;
using Nx.Domain.Identity;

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
    public async Task<OpStatus> GateAsync(RequestContext context, string permission, CancellationToken ct)
    {
        MemberRecord? caller = await OrganizationMemberValidator
            .GetActiveCallerAsync(_members, context, ct)
            .ConfigureAwait(false);
        if (caller is null)
        {
            return OpStatus.Unauthorized;
        }

        return context.Permissions.HasPermission(permission) ? OpStatus.Ok : OpStatus.Forbidden;
    }
}

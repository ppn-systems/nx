// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Abstractions.Identity.Members;
using Nx.Abstractions.Identity.Roles;
using Nx.Abstractions.Identity.Sessions;

namespace Nx.Host.Composition;

/// <summary>Composition-root parameter object holding the narrow identity collaborators handed to the identity handler classes.</summary>
internal sealed record IdentityServices
{
    /// <summary>Gets the sign-in and device session service.</summary>
    public required IIdentitySessionService Sessions { get; init; }

    /// <summary>Gets the member account service.</summary>
    public required IMemberAccountService Members { get; init; }

    /// <summary>Gets the organization RBAC service.</summary>
    public required IOrganizationRbacService Rbac { get; init; }

    /// <summary>Gets the member permission resolver.</summary>
    public required IMemberPermissionResolver PermissionResolver { get; init; }

    /// <summary>Gets the optional callback invoked when a connection is removed.</summary>
    public Action<ulong>? OnConnectionRemoved { get; init; }
}

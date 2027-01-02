// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using Nx.Abstractions.Context;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;

namespace Nx.Server.TestDoubles.Seeding;

/// <summary>Request contexts for tests, as the connection registry would give them to a service.</summary>
public static class TestRequests
{
    /// <summary>Makes the context of a request from a new device session of the member.</summary>
    public static RequestContext Context(
        OrganizationId organization,
        MemberId member,
        EffectivePermissionSet permissions,
        OrganizationRole role = OrganizationRole.Member,
        ulong connectionKey = 1UL)
        => new(
            organization,
            member,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            role,
            OrganizationCapabilities.None,
            permissions,
            1,
            connectionKey,
            CancellationToken.None);

    /// <summary>Gets what the system role with <paramref name="slug"/> grants, and nothing else.</summary>
    public static EffectivePermissionSet SystemRolePermissions(OrganizationId organization, string slug)
        => EffectivePermissionSet.FromDefinitions(
            [.. SystemRoleCatalog.CreateSystemRoles(organization, DateTimeOffset.UnixEpoch).Where(r => string.Equals(r.Slug, slug, StringComparison.Ordinal))]);
}

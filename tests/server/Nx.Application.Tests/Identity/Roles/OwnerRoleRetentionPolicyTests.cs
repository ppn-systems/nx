// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Xunit;

namespace Nx.Application.Tests.Identity.Roles;

/// <summary>Decision table for the pure "member keeps an owner role without an expiry" rule.</summary>
public sealed class OwnerRoleRetentionPolicyTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);

    private readonly IReadOnlyList<OrganizationRoleDefinition> _catalog = SystemRoleCatalog.CreateSystemRoles(OrganizationId.NewVersion7(), s_now);

    [Fact]
    public void KeepsPermanentOwnerRole_NoRoles_False()
        => Assert.False(RoleAuthorizationPolicy.KeepsPermanentOwnerRole([]));

    [Fact]
    public void KeepsPermanentOwnerRole_OnlyMemberRole_False()
        => Assert.False(RoleAuthorizationPolicy.KeepsPermanentOwnerRole([this.Assigned(SystemRoleCatalog.MemberSlug, null)]));

    [Fact]
    public void KeepsPermanentOwnerRole_PermanentOwner_True()
        => Assert.True(RoleAuthorizationPolicy.KeepsPermanentOwnerRole([this.Assigned(SystemRoleCatalog.OwnerSlug, null)]));

    [Fact]
    public void KeepsPermanentOwnerRole_OwnerExpiringInFuture_False()
        => Assert.False(RoleAuthorizationPolicy.KeepsPermanentOwnerRole([this.Assigned(SystemRoleCatalog.OwnerSlug, s_now.AddMinutes(1))]));

    [Fact]
    public void KeepsPermanentOwnerRole_OwnerExpiredExactlyNow_False()
        => Assert.False(RoleAuthorizationPolicy.KeepsPermanentOwnerRole([this.Assigned(SystemRoleCatalog.OwnerSlug, s_now)]));

    [Fact]
    public void KeepsPermanentOwnerRole_OwnerExpiredInPast_False()
        => Assert.False(RoleAuthorizationPolicy.KeepsPermanentOwnerRole([this.Assigned(SystemRoleCatalog.OwnerSlug, s_now.AddMinutes(-1))]));

    [Fact]
    public void KeepsPermanentOwnerRole_ExpiredOwnerPlusLiveOwner_True()
    {
        MemberAssignedRole expired = this.Assigned(SystemRoleCatalog.OwnerSlug, s_now.AddMinutes(-1));
        MemberAssignedRole live = this.Assigned(SystemRoleCatalog.OwnerSlug, null);

        Assert.True(RoleAuthorizationPolicy.KeepsPermanentOwnerRole([expired, live]));
        Assert.True(RoleAuthorizationPolicy.KeepsPermanentOwnerRole([live, expired]));
    }

    [Fact]
    public void KeepsPermanentOwnerRole_SlugCaseDiffers_False()
    {
        OrganizationRoleDefinition owner = _catalog.First(r => string.Equals(r.Slug, SystemRoleCatalog.OwnerSlug, StringComparison.Ordinal));
        MemberAssignedRole differentCase = new(owner with { Slug = "Owner" }, null);

        Assert.False(RoleAuthorizationPolicy.KeepsPermanentOwnerRole([differentCase]));
    }

    private MemberAssignedRole Assigned(string slug, DateTimeOffset? expiresAt)
        => new(_catalog.First(r => string.Equals(r.Slug, slug, StringComparison.Ordinal)), expiresAt);
}

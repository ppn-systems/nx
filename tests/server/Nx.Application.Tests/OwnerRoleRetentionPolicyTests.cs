// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>Decision table for the pure "member still holds a live owner role" rule.</summary>
public sealed class OwnerRoleRetentionPolicyTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);

    private readonly IReadOnlyList<OrganizationRoleDefinition> _catalog = SystemRoleCatalog.CreateSystemRoles(OrganizationId.NewVersion7(), s_now);

    [Fact]
    public void KeepsLiveOwnerRole_NoRoles_False()
        => Assert.False(RoleAuthorizationPolicy.KeepsLiveOwnerRole([], s_now));

    [Fact]
    public void KeepsLiveOwnerRole_OnlyMemberRole_False()
        => Assert.False(RoleAuthorizationPolicy.KeepsLiveOwnerRole([this.Assigned(SystemRoleCatalog.MemberSlug, null)], s_now));

    [Fact]
    public void KeepsLiveOwnerRole_PermanentOwner_True()
        => Assert.True(RoleAuthorizationPolicy.KeepsLiveOwnerRole([this.Assigned(SystemRoleCatalog.OwnerSlug, null)], s_now));

    [Fact]
    public void KeepsLiveOwnerRole_OwnerExpiringInFuture_True()
        => Assert.True(RoleAuthorizationPolicy.KeepsLiveOwnerRole([this.Assigned(SystemRoleCatalog.OwnerSlug, s_now.AddMinutes(1))], s_now));

    [Fact]
    public void KeepsLiveOwnerRole_OwnerExpiredExactlyNow_False()
        => Assert.False(RoleAuthorizationPolicy.KeepsLiveOwnerRole([this.Assigned(SystemRoleCatalog.OwnerSlug, s_now)], s_now));

    [Fact]
    public void KeepsLiveOwnerRole_OwnerExpiredInPast_False()
        => Assert.False(RoleAuthorizationPolicy.KeepsLiveOwnerRole([this.Assigned(SystemRoleCatalog.OwnerSlug, s_now.AddMinutes(-1))], s_now));

    [Fact]
    public void KeepsLiveOwnerRole_ExpiredOwnerPlusLiveOwner_True()
    {
        MemberAssignedRole expired = this.Assigned(SystemRoleCatalog.OwnerSlug, s_now.AddMinutes(-1));
        MemberAssignedRole live = this.Assigned(SystemRoleCatalog.OwnerSlug, null);

        Assert.True(RoleAuthorizationPolicy.KeepsLiveOwnerRole([expired, live], s_now));
        Assert.True(RoleAuthorizationPolicy.KeepsLiveOwnerRole([live, expired], s_now));
    }

    [Fact]
    public void KeepsLiveOwnerRole_SlugCaseDiffers_False()
    {
        OrganizationRoleDefinition owner = _catalog.First(r => string.Equals(r.Slug, SystemRoleCatalog.OwnerSlug, StringComparison.Ordinal));
        MemberAssignedRole differentCase = new(owner with { Slug = "Owner" }, null);

        Assert.False(RoleAuthorizationPolicy.KeepsLiveOwnerRole([differentCase], s_now));
    }

    private MemberAssignedRole Assigned(string slug, DateTimeOffset? expiresAt)
        => new(_catalog.First(r => string.Equals(r.Slug, slug, StringComparison.Ordinal)), expiresAt);
}

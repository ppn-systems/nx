// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Xunit;

namespace Nx.Application.Tests.Identity.Roles;

/// <summary>Pins <see cref="EffectivePermissionSet.IsOrganizationAdminOrOwner"/> to the summary-role projection.</summary>
public sealed class EffectivePermissionSetOrganizationAdminTests
{
    private static readonly OrganizationId s_organization = new(Guid.Parse("01930000-0000-7000-8000-00000000b001"));

    [Theory]
    [InlineData(SystemRoleCatalog.OwnerSlug, true)]
    [InlineData(SystemRoleCatalog.AdminSlug, true)]
    [InlineData(SystemRoleCatalog.SupervisorSlug, false)]
    [InlineData(SystemRoleCatalog.MemberSlug, false)]
    [InlineData(SystemRoleCatalog.GuestSlug, false)]
    public void SystemRole_FlagMatchesTier(string slug, bool expected)
    {
        IReadOnlyList<OrganizationRoleDefinition> roles = SystemRoleCatalog.CreateSystemRoles(s_organization, DateTimeOffset.UnixEpoch);
        EffectivePermissionSet set = EffectivePermissionSet.FromDefinitions([roles.Single(r => r.Slug == slug)]);

        Assert.Equal(expected, set.IsOrganizationAdminOrOwner);
        Assert.Equal(expected, set.ToSummaryRole() is OrganizationRole.Admin or OrganizationRole.Owner);
    }

    [Fact]
    public void CustomRolePriority210_IsOrganizationAdmin()
        => Assert.True(EffectivePermissionSet.FromDefinitions([CustomRole(210)]).IsOrganizationAdminOrOwner);

    [Fact]
    public void CustomRoleBelowAdminTier_IsNotOrganizationAdmin()
        => Assert.False(EffectivePermissionSet.FromDefinitions([CustomRole(120)]).IsOrganizationAdminOrOwner);

    [Fact]
    public void Empty_IsNotOrganizationAdmin()
        => Assert.False(EffectivePermissionSet.Empty.IsOrganizationAdminOrOwner);

    internal static OrganizationRoleDefinition CustomRole(short priority)
        => new()
        {
            OrganizationId = s_organization,
            Id = RoleId.NewVersion7(),
            Slug = "custom-lead",
            DisplayName = "Custom lead",
            Priority = priority,
            AuthorityTier = EffectivePermissionSet.MapPriorityToAuthorityTier(priority),
            IsSystem = false,
            Permissions = [Permissions.SessionManageOwn],
            Inherits = [],
            CreatedAt = DateTimeOffset.UnixEpoch,
        };
}

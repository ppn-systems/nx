// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Handlers.Internal;
using Xunit;

namespace Nx.Host.Tests.Identity;

/// <summary>The principal wire carries the server-computed organization Admin/Owner flag.</summary>
public sealed class IdentityWireMapperOrganizationAdminTests
{
    private static readonly OrganizationId s_organization = new(Guid.Parse("01930000-0000-7000-8000-00000000c001"));

    [Theory]
    [InlineData(SystemRoleCatalog.AdminSlug, true)]
    [InlineData(SystemRoleCatalog.OwnerSlug, true)]
    [InlineData(SystemRoleCatalog.MemberSlug, false)]
    public void ToPrincipalWire_SystemRole_CopiesFlag(string slug, bool expected)
    {
        IReadOnlyList<OrganizationRoleDefinition> roles = SystemRoleCatalog.CreateSystemRoles(s_organization, DateTimeOffset.UnixEpoch);
        EffectivePermissionSet set = EffectivePermissionSet.FromDefinitions([roles.Single(r => r.Slug == slug)]);

        Assert.Equal(expected, Map(set).IsOrganizationAdmin);
    }

    [Fact]
    public void ToPrincipalWire_CustomPriority210_IsTrue()
        => Assert.True(Map(EffectivePermissionSet.FromDefinitions([Custom(210)])).IsOrganizationAdmin);

    [Fact]
    public void ToPrincipalWire_Empty_IsFalse()
        => Assert.False(Map(EffectivePermissionSet.Empty).IsOrganizationAdmin);

    private static SessionPrincipalWire Map(EffectivePermissionSet set)
        => IdentityWireMapper.ToPrincipalWire(s_organization.Value, Guid.NewGuid(), Guid.NewGuid(), "An", "Trường An", null, set);

    private static OrganizationRoleDefinition Custom(short priority)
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

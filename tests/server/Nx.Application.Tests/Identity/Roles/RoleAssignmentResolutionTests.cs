// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Nalix.Abstractions.Security;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Xunit;

namespace Nx.Application.Tests.Identity.Roles;

/// <summary>Decision table for <see cref="RoleAuthorizationPolicy.ResolveAssignableRoles"/> (statuses, anti-escalation, explicit-only oversee).</summary>
public sealed class RoleAssignmentResolutionTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);
    private static readonly OrganizationId s_organization = OrganizationId.NewVersion7();

    private static List<OrganizationRoleDefinition> Catalog(params OrganizationRoleDefinition[] custom)
    {
        List<OrganizationRoleDefinition> roles = [.. SystemRoleCatalog.CreateSystemRoles(s_organization, s_now), .. custom];
        return roles;
    }

    private static OrganizationRoleDefinition Custom(string slug, short priority, string[] permissions, string[]? inherits = null)
        => new()
        {
            Id = RoleId.NewVersion7(),
            OrganizationId = s_organization,
            Slug = slug,
            DisplayName = slug,
            Priority = priority,
            AuthorityTier = PermissionLevel.USER,
            Permissions = permissions,
            Inherits = inherits ?? [],
            CreatedAt = s_now,
        };

    private static EffectivePermissionSet Caller(List<OrganizationRoleDefinition> catalog, string slug)
    {
        OrganizationRoleDefinition role = catalog.Single(r => r.Slug == slug);
        return EffectivePermissionSet.FromAssignedRoles([new MemberAssignedRole(role, null)], catalog, s_now);
    }

    private static void AssertRejected(AssignableRolesResolution r, OpStatus expected)
    {
        Assert.Equal(expected, r.Status);
        Assert.Empty(r.Assignments);
        Assert.Empty(r.AssignedRoles);
        Assert.Same(EffectivePermissionSet.Empty, r.Effective);
    }

    [Fact]
    public void MoreThanSixteenSlugs_Invalid()
    {
        List<OrganizationRoleDefinition> catalog = Catalog();
        string[] slugs = [.. Enumerable.Repeat("member", RoleAuthorizationPolicy.MaxRolesPerMember + 1)];

        AssertRejected(RoleAuthorizationPolicy.ResolveAssignableRoles(Caller(catalog, "owner"), catalog, slugs, null, s_now), OpStatus.Invalid);
    }

    [Fact]
    public void ExpiryArrayOfDifferentLength_Invalid()
    {
        List<OrganizationRoleDefinition> catalog = Catalog();

        AssertRejected(
            RoleAuthorizationPolicy.ResolveAssignableRoles(Caller(catalog, "owner"), catalog, ["member"], [null, null], s_now),
            OpStatus.Invalid);
    }

    [Fact]
    public void UnknownSlug_Invalid()
    {
        List<OrganizationRoleDefinition> catalog = Catalog();

        AssertRejected(
            RoleAuthorizationPolicy.ResolveAssignableRoles(Caller(catalog, "owner"), catalog, ["nope"], null, s_now),
            OpStatus.Invalid);
    }

    [Fact]
    public void ExpiryAtOrBeforeNow_Invalid()
    {
        List<OrganizationRoleDefinition> catalog = Catalog();

        AssertRejected(
            RoleAuthorizationPolicy.ResolveAssignableRoles(Caller(catalog, "owner"), catalog, ["member"], [s_now], s_now),
            OpStatus.Invalid);
    }

    [Fact]
    public void NoSlugs_Invalid()
    {
        List<OrganizationRoleDefinition> catalog = Catalog();

        AssertRejected(
            RoleAuthorizationPolicy.ResolveAssignableRoles(Caller(catalog, "owner"), catalog, [], null, s_now),
            OpStatus.Invalid);
    }

    [Theory]
    [InlineData("admin", "admin")]
    [InlineData("admin", "owner")]
    [InlineData("member", "admin")]
    public void CallerNotOutrankingRole_Forbidden(string caller, string target)
    {
        List<OrganizationRoleDefinition> catalog = Catalog();

        AssertRejected(
            RoleAuthorizationPolicy.ResolveAssignableRoles(Caller(catalog, caller), catalog, [target], null, s_now),
            OpStatus.Forbidden);
    }

    [Fact]
    public void CustomRoleGrantingPermissionCallerLacks_Forbidden()
    {
        OrganizationRoleDefinition sneaky = Custom("sneaky", 10, [Permissions.ComplianceOverseeRead]);
        List<OrganizationRoleDefinition> catalog = Catalog(sneaky);

        AssertRejected(
            RoleAuthorizationPolicy.ResolveAssignableRoles(Caller(catalog, "admin"), catalog, ["sneaky"], null, s_now),
            OpStatus.Forbidden);
    }

    [Fact]
    public void CustomRoleInheritingOversee_AssignedByNonHolder_Forbidden()
    {
        OrganizationRoleDefinition inheritor = Custom("inheritor", 10, [Permissions.ChatMessagePost], ["auditor"]);
        List<OrganizationRoleDefinition> catalog = Catalog(inheritor);

        AssertRejected(
            RoleAuthorizationPolicy.ResolveAssignableRoles(Caller(catalog, "admin"), catalog, ["inheritor"], null, s_now),
            OpStatus.Forbidden);
    }

    [Fact]
    public void StandingOwner_AssignsAdminAndMember_EffectiveMatchesFromAssignedRoles()
    {
        List<OrganizationRoleDefinition> catalog = Catalog();
        DateTimeOffset expiry = s_now.AddDays(3);

        AssignableRolesResolution r = RoleAuthorizationPolicy.ResolveAssignableRoles(
            Caller(catalog, "owner"), catalog, ["admin", "member"], [expiry, null], s_now);

        Assert.Equal(OpStatus.Ok, r.Status);
        Assert.Equal(2, r.Assignments.Count);
        Assert.Equal(["admin", "member"], r.Effective.RoleSlugs.OrderBy(static x => x, StringComparer.Ordinal));
        EffectivePermissionSet expected = EffectivePermissionSet.FromAssignedRoles(r.AssignedRoles, catalog, s_now);
        Assert.Equal([.. expected.RoleSlugs], [.. r.Effective.RoleSlugs]);
        Assert.Equal(expected.MaxPriority, r.Effective.MaxPriority);
        Assert.Equal([.. expected.FlattenedPermissions], [.. r.Effective.FlattenedPermissions]);
        Assert.Equal(expected.EarliestExpiryUtc, r.Effective.EarliestExpiryUtc);
        Assert.Equal(expiry, r.Effective.EarliestExpiryUtc);
    }

    [Fact]
    public void DuplicateSlugs_YieldOneAssignment()
    {
        List<OrganizationRoleDefinition> catalog = Catalog();

        AssignableRolesResolution r = RoleAuthorizationPolicy.ResolveAssignableRoles(
            Caller(catalog, "owner"), catalog, ["member", "MEMBER"], null, s_now);

        Assert.Equal(OpStatus.Ok, r.Status);
        _ = Assert.Single(r.Assignments);
    }

    [Fact]
    public void AdminAssignment_DoesNotGrantOverseeRead()
    {
        List<OrganizationRoleDefinition> catalog = Catalog();

        AssignableRolesResolution r = RoleAuthorizationPolicy.ResolveAssignableRoles(
            Caller(catalog, "owner"), catalog, ["admin"], null, s_now);

        Assert.Equal(OpStatus.Ok, r.Status);
        Assert.False(r.Effective.HasPermission(Permissions.ComplianceOverseeRead));
    }

    [Fact]
    public void SystemRoleCatalog_NodesAndSlugsContainNoLineBreaks()
    {
        foreach (OrganizationRoleDefinition role in SystemRoleCatalog.CreateSystemRoles(s_organization, s_now))
        {
            foreach (string node in role.Permissions.Concat(role.Inherits))
            {
                Assert.DoesNotContain('\n', node);
                Assert.DoesNotContain('\r', node);
                Assert.NotEmpty(node);
            }
        }
    }

    [Theory]
    [InlineData("bad\nnode")]
    [InlineData("bad\rnode")]
    [InlineData("")]
    [InlineData("   ")]
    public async Task EnsureSystemRolesSeeded_RejectsBadNodeBeforeOpeningSession(string node)
    {
        await using Npgsql.NpgsqlDataSource dataSource = Npgsql.NpgsqlDataSource.Create("Host=127.0.0.1;Port=1;Timeout=1");
        Nx.Infrastructure.Persistence.Identity.Roles.PostgresOrganizationRoleStore store = new(dataSource);
        List<OrganizationRoleDefinition> roles = Catalog();
        roles[0] = roles[0] with { Permissions = [node] };

        _ = await Assert.ThrowsAsync<InvalidOperationException>(
            () => store.EnsureSystemRolesSeededAsync(s_organization, roles));
    }

    [Fact]
    public void JoinNewlineDelimited_NormalNodes_AreJoinedAndEmptyListIsEmptyString()
    {
        Assert.Equal("a.b\nc.*", Nx.Infrastructure.Persistence.Identity.Roles.PostgresOrganizationRoleStore.JoinNewlineDelimited(["a.b", "c.*"]));
        Assert.Equal(string.Empty, Nx.Infrastructure.Persistence.Identity.Roles.PostgresOrganizationRoleStore.JoinNewlineDelimited([]));
    }
}

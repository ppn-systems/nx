// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Nalix.Abstractions.Security;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Web.ViewModels.Screens.Access;
using Xunit;

namespace Nx.Web.Tests.Access;

/// <summary>The portal's description of permissions follows the server's catalog, in both languages.</summary>
public sealed class PermissionCatalogTests
{
    [Fact]
    public void Catalog_DescribesExactlyTheServerNodes()
        => Assert.Equal(
            Permissions.AllNodes.Order(StringComparer.Ordinal),
            PermissionCatalog.All.Select(static p => p.Node).Order(StringComparer.Ordinal));

    [Theory]
    [InlineData("Resources/Strings.resx")]
    [InlineData("Resources/Strings.en.resx")]
    public void EveryServerNode_HasANameASentenceAndItsRisk(string resx)
    {
        HashSet<string> keys = [.. XDocument.Parse(PortalAssets.ReadSource(resx)).Root!.Elements("data").Select(static d => d.Attribute("name")!.Value)];
        List<string> wanted = [];
        foreach (string node in Permissions.AllNodes)
        {
            string tail = node.Replace('.', '_');
            wanted.Add("Perm_Name_" + tail);
            wanted.Add("Perm_Text_" + tail);
            if (PermissionCatalog.IsSensitive(node))
            {
                wanted.Add("Perm_Risk_" + tail);
            }
        }

        wanted.AddRange(PermissionCatalog.Groups.Select(static g => "Perm_Group_" + g));
        wanted.AddRange(["Perm_Name_All", "Perm_Text_All", "Perm_Name_Prefix", "Perm_Text_Prefix", "Perm_Text_Unknown"]);
        wanted.AddRange(["Roles_Omitted_Explicit", "Roles_Omitted_NotHeld", "Roles_Omitted_Limit", "Roles_Blocked_NotHeld"]);
        wanted.AddRange(["Roles_Locked_Priority", "Roles_Locked_Permissions", "Roles_Error_Name", "Roles_Error_SlugTaken", "Roles_Error_Forbidden", "Roles_Error_Inherited"]);

        Assert.DoesNotContain(wanted, k => !keys.Contains(k));
    }

    [Fact]
    public void ExplicitOnlyAndSensitive_MatchTheServerRules()
    {
        Assert.All(
            PermissionCatalog.All,
            static p => Assert.Equal(Permissions.IsSensitiveExplicitOnly(p.Node), p.ExplicitOnly));
        Assert.All(
            (string[])[Permissions.ComplianceOverseeRead, Permissions.ComplianceExport, Permissions.ComplianceErase,
                Permissions.OrganizationRoleManage, Permissions.OrganizationRoleAssign, Permissions.OmnichannelConversationRead,
                Permissions.OmnichannelConversationAssign, Permissions.ComplianceAuditRead, Permissions.OrganizationSessionRevokeAny,
                Permissions.OrganizationMemberDisable, Permissions.OmnichannelChannelAccountManage],
            static node => Assert.True(PermissionCatalog.IsSensitive(node), node));
    }

    [Fact]
    public void AdminPriority_IsWhereTheServerStartsTheAdministratorTier()
    {
        Assert.Equal(PermissionLevel.TENANT_ADMINISTRATOR, EffectivePermissionSet.MapPriorityToAuthorityTier(PermissionCatalog.AdminPriority));
        Assert.True(EffectivePermissionSet.MapPriorityToAuthorityTier(PermissionCatalog.AdminPriority - 1) < PermissionLevel.TENANT_ADMINISTRATOR);
    }

    [Fact]
    public void Expansion_OfEverySystemRole_EqualsWhatTheServerCompiles()
    {
        IReadOnlyList<OrganizationRoleDefinition> roles = SystemRoleCatalog.CreateSystemRoles(OrganizationId.NewVersion7(), DateTimeOffset.UnixEpoch);
        foreach (OrganizationRoleDefinition role in roles)
        {
            OrganizationRoleDefinitionWire wire = new() { Slug = role.Slug, Permissions = [.. role.Permissions], Inherits = [.. role.Inherits] };

            Assert.Equal(
                EffectivePermissionSet.FromDefinitions([role]).FlattenedPermissions,
                RoleCompiler.Effective(wire, [wire]).Keys.Order(StringComparer.Ordinal));
        }
    }

    [Fact]
    public void Arrange_KeepsAnUnknownNodeByItsName()
        => Assert.Equal(["future.node.read"], Assert.Single(PermissionGroup.Arrange(["future.node.read"])).Nodes);
}

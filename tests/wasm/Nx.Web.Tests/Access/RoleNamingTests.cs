// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Web.ViewModels.Screens.Access;
using Nx.Web.ViewModels.Screens.AuditLog;
using Nx.Web.ViewModels.Screens.People.Bulk;
using Xunit;

namespace Nx.Web.Tests.Access;

public sealed class RoleNamingTests
{
    private static Dictionary<string, string> Load(string relative)
        => XDocument.Parse(PortalAssets.ReadSource(relative)).Root!.Elements("data")
            .ToDictionary(d => d.Attribute("name")!.Value, d => d.Element("value")!.Value, StringComparer.Ordinal);

    [Fact]
    public void EverySystemRoleTheServerSeeds_HasAPortalName_InBothLanguages()
    {
        Dictionary<string, string> vi = Load("Resources/Strings.resx");
        Dictionary<string, string> en = Load("Resources/Strings.en.resx");

        IReadOnlyList<OrganizationRoleDefinition> roles = SystemRoleCatalog.CreateSystemRoles(new OrganizationId(Guid.CreateVersion7()), DateTimeOffset.UnixEpoch);

        Assert.Equal([.. roles.Select(static r => r.Slug).Order(StringComparer.Ordinal)], RoleNaming.SystemSlugs.Order(StringComparer.Ordinal));
        Assert.All(roles, role =>
        {
            string key = Assert.IsType<string>(RoleNaming.SystemKey(role.Slug));
            Assert.False(string.IsNullOrWhiteSpace(vi[key]), key);
            Assert.False(string.IsNullOrWhiteSpace(en[key]), key);
            // The stored English name is not what a Vietnamese reader is shown.
            Assert.NotEqual(role.DisplayName, vi[key]);
        });
    }

    [Fact]
    public void IsSystemName_KnowsEveryShownName_InBothLanguages_AndOnlyThose()
    {
        foreach (string file in (string[])["Resources/Strings.resx", "Resources/Strings.en.resx"])
        {
            Dictionary<string, string> text = Load(file);
            Assert.All(RoleNaming.SystemSlugs, slug => Assert.True(RoleNaming.IsSystemName(text[RoleNaming.SystemKey(slug)!]), slug));
        }

        Assert.True(RoleNaming.IsSystemName("  QUẢN TRỊ VIÊN "));
        Assert.True(RoleNaming.IsSystemName("Quản trị viên".Normalize(System.Text.NormalizationForm.FormD)));
        Assert.False(RoleNaming.IsSystemName("Quản trị viên khối 10"));
        Assert.False(RoleNaming.IsSystemName("Quan tri vien"));
    }

    [Fact]
    public void Of_NamesASystemRoleBySlug_AndKeepsWhatAnAdministratorTyped()
    {
        static string Text(string key) => "[" + key + "]";
        OrganizationRoleDefinitionWire system = new() { Slug = "admin", DisplayName = "Administrator", IsSystem = true };
        OrganizationRoleDefinitionWire custom = new() { Slug = "admin", DisplayName = "Ban giám hiệu" };
        OrganizationRoleDefinitionWire newer = new() { Slug = "auditor-2", DisplayName = "Auditor 2", IsSystem = true };
        OrganizationRoleDefinitionWire[] roles = [system, newer, new() { Slug = "teacher", DisplayName = "Giáo viên" }];

        Assert.Equal("[Role_System_admin]", RoleNaming.Of(system, Text));
        Assert.Equal("Ban giám hiệu", RoleNaming.Of(custom, Text));
        Assert.Equal("Auditor 2", RoleNaming.Of(newer, Text));
        Assert.Equal(["[Role_System_admin]", "Auditor 2", "Giáo viên"], roles.Select(r => RoleNaming.Of(r.Slug, roles, Text)));
        // Without the role list a system slug still has its name and an unknown one is shown as it is.
        Assert.Equal("[Role_System_member]", RoleNaming.Of("member", [], Text));
        Assert.Equal("teacher", RoleNaming.Of("teacher", [], Text));
    }

    [Fact]
    public void AuditDetails_NameSystemRolesAsEveryOtherPlaceDoes()
    {
        Assert.Equal("Role_System_omni-agent", AuditText.ValueKey(AuditAction.MemberRolesUpdated, "roles", "omni-agent"));
        Assert.Equal("Role_System_member", AuditText.ValueKey(AuditAction.CustomRoleUpserted, "inherits", "member"));
        Assert.Null(AuditText.ValueKey(AuditAction.MemberRolesUpdated, "roles", "teacher"));
    }

    [Theory]
    [InlineData("thành viên")]
    [InlineData("Member")]
    [InlineData("member")]
    public void AccountFile_TakesTheShownName_TheStoredNameAndTheSlug(string typed)
    {
        OrganizationRoleDefinitionWire[] roles = [new() { Slug = "member", DisplayName = "Member", IsSystem = true }];

        Assert.Null(AccountFileReader.Read("name,email,roles\nAn,an@acme.vn," + typed, [], roles, static _ => true, out IReadOnlyList<AccountImportLine> lines,
            static _ => "Thành viên"));

        Assert.Equal(["member"], Assert.Single(lines).RoleSlugs);
    }
}

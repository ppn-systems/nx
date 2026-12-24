// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Common.Wire;
using Nx.Contracts.Identity.Members.C2S;
using Nx.Contracts.Identity.Roles.C2S;
using Nx.Contracts.Identity.Sessions.C2S;
using Nx.Contracts.Identity.Units.C2S;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Socket.Abstractions;
using Nx.Web.ViewModels.Screens;
using Xunit;

namespace Nx.Web.Tests;

public sealed class PortalLimitGuardTests
{
    [Fact]
    public async Task OrganizationUnitMembers_Over5000_SaveBlocked()
    {
        IOrganizationUnitSocketClient units = Substitute.For<IOrganizationUnitSocketClient>();
        _ = units.ChangeOrganizationUnitMembersAsync(Arg.Any<Guid>(), Arg.Any<Guid[]>(), Arg.Any<Guid[]>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Ok, 0, 0)));
        using OrganizationUnitMembersScreen screen = new(Guid.NewGuid(), () => units, () => null, static _ => true);

        for (int i = 0; i < OrganizationUnitMembersScreen.MaxMembers + 1; i++)
        {
            screen.Add(Guid.NewGuid());
        }

        Assert.False(screen.CanAddMore);
        Assert.Equal("Units_Error_TooManyMembers", screen.SaveErrorKey);
        Assert.True(screen.CanSave);

        Assert.True(await screen.SaveAsync().ConfigureAwait(true));
        _ = await units.Received(1).ChangeOrganizationUnitMembersAsync(Arg.Any<Guid>(), Arg.Is<Guid[]>(ids => ids.Length == OrganizationUnitMembersScreen.MaxMembers), Arg.Is<Guid[]>(ids => ids.Length == 0), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task RoleDraft_Over256Permissions_SaveBlocked()
    {
        IRoleSocketClient identity = Substitute.For<IRoleSocketClient>();
        RolesScreen screen = new(() => identity, static _ => true);
        screen.OpenCreate();
        RoleDraft draft = screen.Draft!;
        draft.Slug = "custom";
        draft.DisplayName = "Custom";
        for (int i = 0; i < UpsertOrganizationRole.MaxPermissions; i++)
        {
            _ = draft.Permissions.Add("permission." + i);
        }

        Assert.False(draft.CanAddPermission);
        Assert.True(draft.IsWithinLimits);

        _ = draft.Permissions.Add("permission.over");

        Assert.False(draft.IsWithinLimits);
        Assert.False(await screen.SaveAsync().ConfigureAwait(true));
        Assert.Equal("Error_Invalid", screen.EditorErrorKey);
        _ = await identity.DidNotReceiveWithAnyArgs().UpsertOrganizationRoleAsync(default!, default!, default, default!, default!, default).ConfigureAwait(true);
    }

    [Fact]
    public void RoleDraft_Over16Inherits_IsBlocked()
    {
        RoleDraft draft = new() { Slug = "custom", DisplayName = "Custom" };
        for (int i = 0; i < UpsertOrganizationRole.MaxInherits; i++)
        {
            _ = draft.Inherits.Add("role-" + i);
        }

        Assert.False(draft.CanAddInherit);
        Assert.True(draft.IsWithinLimits);
        _ = draft.Inherits.Add("role-over");
        Assert.False(draft.IsWithinLimits);
    }

    [Fact]
    public void ProvisionDraft_Over16RoleGrants_Blocked()
    {
        ProvisionDraft draft = new();
        for (int i = 0; i < ProvisionMember.MaxRoleGrants; i++)
        {
            Assert.True(draft.CanAddRole);
            _ = draft.RoleSlugs.Add("role-" + i);
        }

        Assert.False(draft.CanAddRole);
        Assert.Equal(ProvisionMember.MaxRoleGrants, ProvisionDraft.MaxRoleGrants);
        Assert.Equal(254, ProvisionDraft.MaxEmailLength);
        Assert.Equal(80, ProvisionDraft.MaxDisplayNameLength);
        Assert.Equal(256, ProvisionDraft.MaxPasswordLength);
        Assert.Equal(80, MemberEditDraft.MaxDisplayNameLength);
        Assert.Equal(254, MemberEditDraft.MaxEmailLength);
    }

    [Fact]
    public void Routing_Over200Agents_SaveBlocked()
    {
        using RoutingScreen screen = new(() => Substitute.For<IRoutingSocketClient>(), () => Substitute.For<IMemberSocketClient>(), Guid.NewGuid());

        Assert.Equal(RoutingSettingsWire.MaxAgents, RoutingScreen.MaxAgents);
        for (int i = 0; i < RoutingScreen.MaxAgents; i++)
        {
            Assert.True(screen.AddAgent(Guid.NewGuid()));
        }

        Assert.False(screen.AddAgent(Guid.NewGuid()));
        Assert.Equal(RoutingScreen.MaxAgents, screen.Agents.Count);
    }

    [Fact]
    public void UnitName_MaxLength_EqualsServiceLimit()
    {
        Assert.Equal(120, OrganizationUnitMembersScreen.UnitNameMaxLength);
        Assert.Equal(UpsertOrganizationUnit.MaxName - WireBounds.TextSlack, OrganizationUnitMembersScreen.UnitNameMaxLength);
        Assert.Contains("maxlength=\"@OrganizationUnitMembersScreen.UnitNameMaxLength\"", File.ReadAllText(PagePath("Pages/Units.razor")), StringComparison.Ordinal);
    }

    [Fact]
    public void MemberAndRoleDialogs_Inputs_MaxLength_MatchContract()
    {
        string members = string.Concat(
            File.ReadAllText(PagePath("Components/ProvisionMemberDialog.razor")),
            File.ReadAllText(PagePath("Components/EditMemberDialog.razor")),
            File.ReadAllText(PagePath("Components/ResetPasswordDialog.razor")));
        foreach (string expected in new[]
        {
            "id=\"pv-name\" type=\"text\" maxlength=\"@ProvisionDraft.MaxDisplayNameLength\"",
            "id=\"pv-email\" type=\"email\" maxlength=\"@ProvisionDraft.MaxEmailLength\"",
            "id=\"pv-password\" type=\"password\" maxlength=\"@ProvisionDraft.MaxPasswordLength\"",
            "id=\"ed-name\" type=\"text\" maxlength=\"@MemberEditDraft.MaxDisplayNameLength\"",
            "id=\"ed-email\" type=\"email\" maxlength=\"@MemberEditDraft.MaxEmailLength\"",
            "id=\"rs-password\" type=\"password\" maxlength=\"@ProvisionDraft.MaxPasswordLength\"",
        })
        {
            Assert.Contains(expected, members, StringComparison.Ordinal);
        }

        string roles = File.ReadAllText(PagePath("Components/RoleEditorDialog.razor"));
        Assert.Contains("id=\"role-slug\" type=\"text\" maxlength=\"@RoleDraft.MaxSlugLength\"", roles, StringComparison.Ordinal);
        Assert.Contains("id=\"role-name\" type=\"text\" maxlength=\"@RoleDraft.MaxDisplayNameLength\"", roles, StringComparison.Ordinal);
        Assert.Equal(48, RoleDraft.MaxSlugLength);
        Assert.Equal(80, RoleDraft.MaxDisplayNameLength);
    }

    [Fact]
    public void SignIn_Fields_MaxLength_MatchContract()
    {
        Assert.Equal(48, SignInWithPassword.MaxOrganizationSlug);
        Assert.Equal(254, SignInWithPassword.MaxEmail);
        Assert.Equal(256, SignInWithPassword.MaxPassword);

        string login = File.ReadAllText(PagePath("Layout/LoginForm.razor"));
        Assert.Contains("id=\"login-organization\" name=\"organization\" type=\"text\" maxlength=\"@Nx.Contracts.Identity.Sessions.C2S.SignInWithPassword.MaxOrganizationSlug\"", login, StringComparison.Ordinal);
        Assert.Contains("id=\"login-email\" name=\"email\" type=\"email\" maxlength=\"@Nx.Contracts.Identity.Sessions.C2S.SignInWithPassword.MaxEmail\"", login, StringComparison.Ordinal);
        Assert.Contains("id=\"login-password\" name=\"password\" type=\"password\" maxlength=\"@Nx.Contracts.Identity.Sessions.C2S.SignInWithPassword.MaxPassword\"", login, StringComparison.Ordinal);
    }

    private static string PagePath(string relativeToPortal)
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            string candidate = Path.Combine(dir.FullName, "wasm", "Nx.Web", relativeToPortal);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException("Could not locate wasm/Nx.Web/" + relativeToPortal);
    }
}

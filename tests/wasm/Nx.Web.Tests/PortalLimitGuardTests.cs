// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.C2S;
using Nx.Contracts.Omnichannel;
using Nx.Socket.Abstractions;
using Nx.Web.ViewModels.Screens;
using Xunit;

namespace Nx.Web.Tests;

public sealed class PortalLimitGuardTests
{
    [Fact]
    public async Task OrgUnitMembers_Over5000_SaveBlocked()
    {
        IOrgUnitSocketClient units = Substitute.For<IOrgUnitSocketClient>();
        _ = units.SetOrgUnitMembersAsync(Arg.Any<Guid>(), Arg.Any<Guid[]>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Ok, 0, 0)));
        OrgUnitMembersScreen screen = new(Guid.NewGuid(), () => units, () => null, static _ => true);

        for (int i = 0; i < SetOrgUnitMembers.MaxMemberIds + 1; i++)
        {
            screen.Add(Guid.NewGuid());
        }

        Assert.Equal(SetOrgUnitMembers.MaxMemberIds, screen.SelectedCount);
        Assert.False(screen.CanAddMore);
        Assert.Equal("Units_Error_TooManyMembers", screen.SaveErrorKey);
        Assert.True(screen.CanSave);

        Assert.True(await screen.SaveAsync().ConfigureAwait(true));
        _ = await units.Received(1).SetOrgUnitMembersAsync(Arg.Any<Guid>(), Arg.Is<Guid[]>(ids => ids.Length == SetOrgUnitMembers.MaxMemberIds), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task RoleDraft_Over256Permissions_SaveBlocked()
    {
        IIdentitySocketClient identity = Substitute.For<IIdentitySocketClient>();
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
        using RoutingScreen screen = new(() => Substitute.For<IOmnichannelSocketClient>(), () => Substitute.For<IIdentitySocketClient>(), Guid.NewGuid());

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
        Assert.Equal(120, OrgUnitMembersScreen.UnitNameMaxLength);
        Assert.Equal(UpsertOrgUnit.MaxName - WireBounds.TextSlack, OrgUnitMembersScreen.UnitNameMaxLength);
        Assert.Contains("maxlength=\"@OrgUnitMembersScreen.UnitNameMaxLength\"", File.ReadAllText(PagePath("Units.razor")), StringComparison.Ordinal);
    }

    [Fact]
    public void MemberAndRoleDialogs_Inputs_MaxLength_MatchContract()
    {
        string members = File.ReadAllText(PagePath("Members.razor"));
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

        string roles = File.ReadAllText(PagePath("Roles.razor"));
        Assert.Contains("id=\"role-slug\" type=\"text\" maxlength=\"@RoleDraft.MaxSlugLength\"", roles, StringComparison.Ordinal);
        Assert.Contains("id=\"role-name\" type=\"text\" maxlength=\"@RoleDraft.MaxDisplayNameLength\"", roles, StringComparison.Ordinal);
        Assert.Equal(48, RoleDraft.MaxSlugLength);
        Assert.Equal(80, RoleDraft.MaxDisplayNameLength);
    }

    private static string PagePath(string file)
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            string candidate = Path.Combine(dir.FullName, "wasm", "Nx.Web", "Pages", file);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException("Could not locate wasm/Nx.Web/Pages/" + file);
    }
}

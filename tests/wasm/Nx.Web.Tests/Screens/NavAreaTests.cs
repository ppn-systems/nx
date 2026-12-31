// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Linq;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.Screens;

/// <summary>The shell groups its pages into areas; an area exists only for a member who may see one of them.</summary>
public sealed class NavAreaTests
{
    [Fact]
    public void For_EveryPermission_GroupsEveryPageButTheOwnDevices()
    {
        NavArea[] areas = NavArea.For(new PermissionSet(["*"]).Has);

        Assert.Equal(["overview", "crm", "people", "channels", "organization", "oversight"], areas.Select(static a => a.Key));
        Assert.Equal(["overview", "customers", "tasks", "statistics", "deal-stages", "members", "staff-reminders", "roles", "units", "channels", "availability", "tags", "quick-replies", "proxies", "settings", "announcements", "rooms", "storage", "files", "audit", "data-requests"], areas.SelectMany(static a => a.Pages).Select(static p => p.Href));
    }

    [Fact]
    public void For_AreaWithoutAPermittedPage_IsAbsent()
    {
        NavArea[] areas = NavArea.For(new PermissionSet([AdminPermissions.MemberRead]).Has);

        Assert.Equal(["people"], areas.Select(static a => a.Key));
    }

    [Theory]
    [InlineData(AdminPermissions.RoleRead, "roles")]
    [InlineData(AdminPermissions.UnitManage, "units")]
    [InlineData(AdminPermissions.ExportMember, "data-requests")]
    [InlineData(AdminPermissions.ConversationAssign, "deal-stages")]
    [InlineData(AdminPermissions.ReportRead, "statistics")]
    public void Href_IsTheFirstPermittedPageOfTheArea(string permission, string expected)
    {
        NavArea area = Assert.Single(NavArea.For(new PermissionSet([permission]).Has), static a => a.Key != "overview");

        Assert.Equal(expected, area.Href);
    }

    [Theory]
    [InlineData(AdminPermissions.RoleRead, AdminPermissions.UnitManage, "roles")]
    [InlineData(AdminPermissions.MemberRead, AdminPermissions.RoleRead, "members")]
    public void Href_WithSeveralPermittedPages_IsTheEarliestOne(string earlier, string later, string expected)
    {
        NavArea area = Assert.Single(NavArea.For(new PermissionSet([later, earlier]).Has), static a => a.Key != "overview");

        Assert.Equal(2, area.Pages.Count);
        Assert.Equal(expected, area.Href);
    }

    [Fact]
    public void For_MemberWithOnlyOwnDevices_HasNoAreaAndStillAPage()
    {
        PermissionSet set = new([]);

        Assert.Empty(NavArea.For(set.Has));
        Assert.Equal("sessions", NavItem.For(set.Has)[0].Href);
    }

    [Theory]
    [InlineData(AdminPermissions.ChannelAccountManage)]
    [InlineData(AdminPermissions.AuditRead)]
    [InlineData(AdminPermissions.EraseMember)]
    [InlineData(AdminPermissions.SettingsManage)]
    public void For_MemberWithAnAdministrationPage_LandsOnTheOverview(string permission)
    {
        PermissionSet set = new([permission]);

        Assert.Equal("overview", NavItem.For(set.Has)[0].Href);
        Assert.Equal("overview", NavArea.For(set.Has)[0].Href);
    }

    [Theory]
    [InlineData(AdminPermissions.MemberRead, "members")]
    [InlineData(AdminPermissions.RoleRead, "roles")]
    [InlineData(AdminPermissions.UnitManage, "units")]
    [InlineData(AdminPermissions.ChatRoomAdminister, "rooms")]
    public void For_MemberWithNothingOnTheOverview_KeepsTheFirstOtherPage(string permission, string page)
    {
        NavItem[] items = NavItem.For(new PermissionSet([permission]).Has);

        Assert.Equal(page, items[0].Href);
        Assert.DoesNotContain(items, static i => i.Href == "overview");
    }

    [Theory]
    [InlineData("overview", "overview")]
    [InlineData("members", "people")]
    [InlineData("units/0198c0de-0000-7000-8000-000000000001", "people")]
    [InlineData("members/0198c0de-0000-7000-8000-000000000001/sessions", "people")]
    [InlineData("channels/0198c0de-0000-7000-8000-000000000001/routing", "channels")]
    [InlineData("data-requests?page=2", "oversight")]
    [InlineData("customers/0198c0de-0000-7000-8000-000000000001", "crm")]
    [InlineData("statistics", "crm")]
    [InlineData("sessions", null)]
    [InlineData("", null)]
    public void Current_IsTheAreaOfThePage(string path, string? expected)
        => Assert.Equal(expected, NavArea.Current(NavArea.For(new PermissionSet(["*"]).Has), path)?.Key);

    [Theory]
    [InlineData(AdminPermissions.ConversationRead, null, false)]
    [InlineData(AdminPermissions.ConversationRead, AdminPermissions.MemberRead, true)]
    [InlineData(AdminPermissions.ConversationAssign, null, false)]
    [InlineData(AdminPermissions.QuickReplyManage, null, false)]
    [InlineData(AdminPermissions.ChannelAccountManage, null, false)]
    public void CatalogPages_AppearOnlyWithTheReadRightAndAnotherWayIn(string permission, string? other, bool shown)
    {
        string[] held = other is null ? [permission] : [permission, other];
        string[] pages = [.. NavItem.For(new PermissionSet(held).Has).Select(static item => item.Href)];

        Assert.Equal(shown, pages.Contains("tags"));
        Assert.Equal(shown, pages.Contains("quick-replies"));
    }

    [Theory]
    [InlineData(AdminPermissions.ConversationAssign, true)]
    [InlineData(AdminPermissions.QuickReplyManage, true)]
    [InlineData(AdminPermissions.UnitManage, true)]
    [InlineData(AdminPermissions.ConversationRead, true)]
    [InlineData(AdminPermissions.ConversationHandle, false)]
    public void PortalEntry_TakesACatalogChangeRightOrTheInboxReadRight(string permission, bool admitted)
        => Assert.Equal(admitted, new PermissionSet([permission]).HasAdminAccess());
}

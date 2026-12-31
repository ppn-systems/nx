// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Linq;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.Omnichannel;

public sealed class ChannelsNavigationTests
{
    [Fact]
    public void WithoutChannelAccountManage_NavigationItemHidden()
    {
        PermissionSet set = new([AdminPermissions.MemberRead, AdminPermissions.AuditRead]);

        NavItem[] items = NavItem.For(set.Has);

        Assert.DoesNotContain(items, i => i.Href == "channels");
    }

    [Fact]
    public void OnlyChannelAccountManage_HasAdminAccess()
    {
        PermissionSet set = new([AdminPermissions.ChannelAccountManage]);

        Assert.True(set.HasAdminAccess());
        Assert.Equal(["overview", "channels", "proxies", "sessions"], NavItem.For(set.Has).Select(i => i.Href));
    }

    [Fact]
    public void ChannelsItem_SitsBetweenUnitsAndAudit()
    {
        PermissionSet set = new(["*"]);

        Assert.Equal(["overview", "members", "staff-reminders", "roles", "units", "settings", "storage", "files", "rooms", "announcements", "channels", "proxies", "customers", "tasks", "statistics", "availability", "tags", "deal-stages", "quick-replies", "audit", "data-requests", "sessions"], NavItem.For(set.Has).Select(i => i.Href));
    }
}

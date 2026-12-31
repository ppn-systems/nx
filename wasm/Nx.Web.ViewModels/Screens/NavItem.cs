// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// One navigation entry of the portal shell.
/// </summary>
public sealed record NavItem(string Href, string LabelKey)
{
    /// <summary>
    /// Whether the member sees the availability, tags and quick replies pages: reading conversations alone opens the
    /// CRM only.
    /// </summary>
    public static bool SeesInboxSettings(Func<string, bool> can)
    {
        ArgumentNullException.ThrowIfNull(can);
        return can(AdminPermissions.ConversationRead)
            && AdminPermissions.AccessNodes.Any(node => node is not (AdminPermissions.ConversationRead or AdminPermissions.StaffRecordRead or AdminPermissions.FileLibraryRead) && can(node));
    }

    /// <summary>Returns the entries the signed-in member may see. The first is where the member lands; the menu orders them by area.</summary>
    public static NavItem[] For(Func<string, bool> can)
    {
        ArgumentNullException.ThrowIfNull(can);
        List<NavItem> items = [];
        if (can(AdminPermissions.MemberRead) || can(AdminPermissions.StaffRecordRead))
        {
            items.Add(new NavItem("members", "Nav_Members"));
        }

        if (can(AdminPermissions.StaffRecordRead))
        {
            items.Add(new NavItem("staff-reminders", "Nav_StaffReminders"));
        }

        if (can(AdminPermissions.RoleRead))
        {
            items.Add(new NavItem("roles", "Nav_Roles"));
        }

        if (can(AdminPermissions.UnitManage))
        {
            items.Add(new NavItem("units", "Nav_Units"));
        }

        if (can(AdminPermissions.SettingsManage))
        {
            items.Add(new NavItem("settings", "Nav_Settings"));
            items.Add(new NavItem("storage", "Nav_Storage"));
        }

        // Right after the storage page in the area of the organization.
        if (can(AdminPermissions.FileLibraryRead))
        {
            items.Add(new NavItem("files", "Nav_Files"));
        }

        if (can(AdminPermissions.ChatRoomAdminister))
        {
            items.Add(new NavItem("rooms", "Nav_Rooms"));
        }

        if (can(AdminPermissions.AnnouncementManage))
        {
            items.Add(new NavItem("announcements", "Nav_Announcements"));
        }

        if (can(AdminPermissions.ChannelAccountManage))
        {
            items.Add(new NavItem("channels", "Nav_Channels"));
            items.Add(new NavItem("proxies", "Nav_Proxies"));
        }

        if (can(AdminPermissions.ConversationRead))
        {
            items.Add(new NavItem("customers", "Nav_Customers"));
            items.Add(new NavItem("tasks", "Nav_Tasks"));
        }

        if (can(AdminPermissions.ReportRead))
        {
            items.Add(new NavItem("statistics", "Nav_Statistics"));
        }

        if (SeesInboxSettings(can))
        {
            items.Add(new NavItem("availability", "Nav_Availability"));
            items.Add(new NavItem("tags", "Nav_Tags"));
            items.Add(new NavItem("quick-replies", "Nav_QuickReplies"));
        }

        if (can(AdminPermissions.ConversationAssign))
        {
            // Beside the tags, whoever may see those.
            int tags = items.FindIndex(static item => item.Href == "tags");
            items.Insert(tags < 0 ? items.Count : tags + 1, new NavItem("deal-stages", "Nav_DealStages"));
        }

        if (can(AdminPermissions.AuditRead))
        {
            items.Add(new NavItem("audit", "Nav_Audit"));
        }

        if (can(AdminPermissions.ExportMember) || can(AdminPermissions.EraseMember))
        {
            items.Add(new NavItem("data-requests", "Nav_DataRequests"));
        }

        // The overview opens the list, for a member who can see something on it.
        if (OverviewScreen.CanOpen(can))
        {
            items.Insert(0, new NavItem("overview", "Nav_Overview"));
        }

        items.Add(new NavItem("sessions", "Nav_MySessions"));
        return [.. items];
    }
}

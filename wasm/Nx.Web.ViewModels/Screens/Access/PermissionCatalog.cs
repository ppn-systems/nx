// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Identity.Roles;

namespace Nx.Web.ViewModels.Screens.Access;

/// <summary>
/// What the portal knows about the server's permission nodes: heading, texts, and which need care. A test compares
/// this list with the server's catalog. The server alone decides what a node grants.
/// </summary>
public static class PermissionCatalog
{
    /// <summary>The grant entry that covers every permission except the explicit-only ones.</summary>
    public const string Everything = "*";

    /// <summary>Group of the entries that stand for several permissions at once.</summary>
    public const string CombinedGroup = "combined";

    /// <summary>Group of the nodes this version of the portal has no text for.</summary>
    public const string OtherGroup = "other";

    /// <summary>The lowest role priority whose holders pass the server's administrator check.</summary>
    public const int AdminPriority = 200;

    /// <summary>The basic right to use the app; almost every chat request asks for it.</summary>
    public const string UseApp = PermissionNames.SessionManageOwn;

    /// <summary>Every known node, in the order it is listed.</summary>
    public static IReadOnlyList<PermissionInfo> All { get; } =
    [
        new(PermissionNames.SessionManageOwn, "account"),
        new(PermissionNames.PasswordChangeOwn, "account"),
        new(PermissionNames.OrganizationMemberRead, "people"),
        new(PermissionNames.OrganizationMemberCreate, "people", NeedsAdminRank: true),
        new(PermissionNames.OrganizationMemberUpdate, "people", Sensitive: true, NeedsAdminRank: true),
        new(PermissionNames.OrganizationMemberDisable, "people", Sensitive: true, NeedsAdminRank: true),
        new(PermissionNames.OrganizationUnitManage, "people"),
        new(PermissionNames.StaffRecordRead, "people", Sensitive: true, ExplicitOnly: true),
        new(PermissionNames.StaffRecordManage, "people", Sensitive: true, ExplicitOnly: true),
        new(PermissionNames.StaffRecordReveal, "people", Sensitive: true, ExplicitOnly: true),
        new(PermissionNames.OrganizationRoleRead, "roles"),
        new(PermissionNames.OrganizationRoleManage, "roles", Sensitive: true, NeedsAdminRank: true),
        new(PermissionNames.OrganizationRoleAssign, "roles", Sensitive: true, NeedsAdminRank: true),
        new(PermissionNames.OrganizationSessionRevokeAny, "organization", Sensitive: true),
        new(PermissionNames.OrganizationSettingsManage, "organization"),
        new(PermissionNames.ChatRoomAdminister, "organization", Sensitive: true, ExplicitOnly: true),
        new(PermissionNames.OrganizationAnnouncementManage, "organization"),
        new(PermissionNames.ChatDirectOpen, "rooms"),
        new(PermissionNames.ChatChannelJoinPublic, "rooms"),
        new(PermissionNames.ChatChannelCreatePublic, "rooms"),
        new(PermissionNames.ChatChannelCreatePrivate, "rooms"),
        new(PermissionNames.ChatRoomManageMembers, "rooms"),
        new(PermissionNames.ChatMessagePost, "messages"),
        new(PermissionNames.ChatMessageEditOwn, "messages"),
        new(PermissionNames.ChatMessageDeleteOwn, "messages"),
        new(PermissionNames.ChatMessageDeleteAny, "messages", Sensitive: true),
        new(PermissionNames.ChatMessagePin, "messages"),
        new(PermissionNames.ChatMentionAll, "messages"),
        new(PermissionNames.OmnichannelConversationRead, "omnichannel", Sensitive: true),
        new(PermissionNames.OmnichannelConversationHandle, "omnichannel"),
        new(PermissionNames.OmnichannelPipelineOwn, "omnichannel"),
        new(PermissionNames.OmnichannelConversationAssign, "omnichannel", Sensitive: true),
        new(PermissionNames.OmnichannelNoteWrite, "omnichannel"),
        new(PermissionNames.OmnichannelQuickReplyManage, "omnichannel"),
        new(PermissionNames.OmnichannelChannelAccountManage, "omnichannel", Sensitive: true),
        new(PermissionNames.OmnichannelFriendRequestSend, "omnichannel", Sensitive: true, ExplicitOnly: true),
        new(PermissionNames.OmnichannelReportRead, "omnichannel", Sensitive: true),
        new(PermissionNames.ComplianceOverseeRead, "compliance", Sensitive: true, ExplicitOnly: true),
        new(PermissionNames.ComplianceAuditRead, "compliance", Sensitive: true),
        new(PermissionNames.ComplianceExport, "compliance", Sensitive: true),
        new(PermissionNames.ComplianceFileRead, "compliance", Sensitive: true, ExplicitOnly: true),
        new(PermissionNames.ComplianceFileDelete, "compliance", Sensitive: true, ExplicitOnly: true),
        new(PermissionNames.ComplianceErase, "compliance", Sensitive: true, ExplicitOnly: true, NeedsAdminRank: true),
    ];

    /// <summary>The headings in the order they are listed.</summary>
    public static IReadOnlyList<string> Groups { get; } =
        ["account", "people", "roles", "organization", "rooms", "messages", "omnichannel", "compliance", CombinedGroup, OtherGroup];

    private static readonly Dictionary<string, PermissionInfo> s_byNode = Index();

    /// <summary>Returns the known node, or null.</summary>
    public static PermissionInfo? Find(string node) => s_byNode.GetValueOrDefault(node);

    /// <summary>Returns whether <paramref name="entry"/> stands for several nodes (<c>*</c> or <c>prefix.*</c>).</summary>
    public static bool IsCombined(string entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry == Everything || entry.EndsWith(".*", StringComparison.Ordinal);
    }

    /// <summary>Returns whether only a standing owner may grant the node: the staff record and file library nodes.</summary>
    public static bool IsOwnerOnly(string entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry.StartsWith("staff.record.", StringComparison.Ordinal) || IsFileLibrary(entry);
    }

    /// <summary>Returns whether the node is one of the file library, which no role inherits.</summary>
    public static bool IsFileLibrary(string entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry.StartsWith("compliance.file.", StringComparison.Ordinal);
    }

    /// <summary>The known nodes a grant entry covers. A combined entry never covers an explicit-only node.</summary>
    public static List<string> Expand(string entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (!IsCombined(entry))
        {
            return [entry];
        }

        string prefix = entry == Everything ? string.Empty : entry[..^1];
        List<string> nodes = [];
        for (int i = 0; i < All.Count; i++)
        {
            if (!All[i].ExplicitOnly && All[i].Node.StartsWith(prefix, StringComparison.Ordinal))
            {
                nodes.Add(All[i].Node);
            }
        }

        return nodes;
    }

    /// <summary>The heading of a node or grant entry.</summary>
    public static string GroupOf(string entry)
        => IsCombined(entry) ? CombinedGroup : Find(entry)?.Group ?? OtherGroup;

    /// <summary>Returns whether granting the entry exposes other people's private data or does something irreversible.</summary>
    public static bool IsSensitive(string entry)
    {
        List<string> nodes = Expand(entry);
        for (int i = 0; i < nodes.Count; i++)
        {
            if (Find(nodes[i]) is { Sensitive: true })
            {
                return true;
            }
        }

        return false;
    }

    private static Dictionary<string, PermissionInfo> Index()
    {
        Dictionary<string, PermissionInfo> index = new(StringComparer.Ordinal);
        for (int i = 0; i < All.Count; i++)
        {
            index.Add(All[i].Node, All[i]);
        }

        return index;
    }
}

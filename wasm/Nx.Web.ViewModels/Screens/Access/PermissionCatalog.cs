// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;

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
    public const string UseApp = "session.manage_own";

    /// <summary>Every known node, in the order it is listed.</summary>
    public static IReadOnlyList<PermissionInfo> All { get; } =
    [
        new("session.manage_own", "account"),
        new("profile.password.change_own", "account"),
        new("organization.member.read", "people"),
        new("organization.member.create", "people", NeedsAdminRank: true),
        new("organization.member.invite", "people"),
        new("organization.member.update", "people", Sensitive: true, NeedsAdminRank: true),
        new("organization.member.disable", "people", Sensitive: true, NeedsAdminRank: true),
        new("organization.unit.manage", "people"),
        new("staff.record.read", "people", Sensitive: true, ExplicitOnly: true),
        new("staff.record.manage", "people", Sensitive: true, ExplicitOnly: true),
        new("staff.record.reveal", "people", Sensitive: true, ExplicitOnly: true),
        new("organization.role.read", "roles"),
        new("organization.role.manage", "roles", Sensitive: true, NeedsAdminRank: true),
        new("organization.role.assign", "roles", Sensitive: true, NeedsAdminRank: true),
        new("organization.session.revoke_any", "organization", Sensitive: true),
        new("organization.settings.manage", "organization"),
        new("chat.room.administer", "organization", Sensitive: true, ExplicitOnly: true),
        new("organization.announcement.manage", "organization"),
        new("chat.direct.open", "rooms"),
        new("chat.channel.join_public", "rooms"),
        new("chat.channel.create_public", "rooms"),
        new("chat.channel.create_private", "rooms"),
        new("chat.room.manage_members", "rooms"),
        new("chat.room.manage_settings", "rooms"),
        new("chat.message.post", "messages"),
        new("chat.message.edit_own", "messages"),
        new("chat.message.delete_own", "messages"),
        new("chat.message.delete_any", "messages", Sensitive: true),
        new("chat.message.pin", "messages"),
        new("chat.mention.all", "messages"),
        new("omnichannel.conversation.read", "omnichannel", Sensitive: true),
        new("omnichannel.conversation.handle", "omnichannel"),
        new("omnichannel.pipeline.own", "omnichannel"),
        new("omnichannel.conversation.assign", "omnichannel", Sensitive: true),
        new("omnichannel.note.write", "omnichannel"),
        new("omnichannel.quick_reply.manage", "omnichannel"),
        new("omnichannel.channel_account.manage", "omnichannel", Sensitive: true),
        new("omnichannel.friend_request.send", "omnichannel", Sensitive: true, ExplicitOnly: true),
        new("omnichannel.report.read", "omnichannel", Sensitive: true),
        new("compliance.oversee.read", "compliance", Sensitive: true, ExplicitOnly: true),
        new("compliance.audit.read", "compliance", Sensitive: true),
        new("compliance.export", "compliance", Sensitive: true),
        new("compliance.file.read", "compliance", Sensitive: true, ExplicitOnly: true),
        new("compliance.file.delete", "compliance", Sensitive: true, ExplicitOnly: true),
        new("compliance.erase", "compliance", Sensitive: true, ExplicitOnly: true, NeedsAdminRank: true),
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

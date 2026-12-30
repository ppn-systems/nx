// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Nx.UI.Core.Models;

/// <summary>
/// Omnichannel permission node names. Duplicated from <c>server/Nx.Domain/Identity/Permissions.cs</c>
/// (lines 90-102): the client cannot reference <c>server/</c>.
/// </summary>
public static class OmnichannelPermissions
{
    /// <summary>View conversations, tags and quick replies.</summary>
    public const string Read = "omnichannel.conversation.read";

    /// <summary>Handle conversations: tag them, edit contacts, write personal quick replies.</summary>
    public const string Handle = "omnichannel.conversation.handle";

    /// <summary>Manage the tag catalog.</summary>
    public const string Assign = "omnichannel.conversation.assign";

    /// <summary>Make and change pipelines of one's own.</summary>
    public const string OwnPipeline = "omnichannel.pipeline.own";

    /// <summary>Manage organization-shared quick replies.</summary>
    public const string QuickReplyManage = "omnichannel.quick_reply.manage";

    /// <summary>
    /// Look up users by phone and send or withdraw friend requests. Duplicated from
    /// <c>server/Nx.Domain/Identity/Permissions.cs</c>; explicit-only on the server (never implied by a wildcard).
    /// </summary>
    public const string FriendRequestSend = "omnichannel.friend_request.send";
}

/// <summary>
/// Immutable set of granted permission nodes. The server stays the authority: the set only hides or disables UI
/// and avoids doomed requests. An empty set grants nothing (fail closed).
/// </summary>
public sealed record OmnichannelPermissionSet(IReadOnlySet<string> Nodes)
{
    /// <summary>Gets the set that grants nothing.</summary>
    public static OmnichannelPermissionSet Empty { get; } = new(new HashSet<string>(StringComparer.OrdinalIgnoreCase));

    /// <summary>Gets a set granting every omnichannel node (offline showcase only).</summary>
    public static OmnichannelPermissionSet All { get; } = Create(
        OmnichannelPermissions.Read,
        OmnichannelPermissions.Handle,
        OmnichannelPermissions.Assign,
        OmnichannelPermissions.QuickReplyManage,
        OmnichannelPermissions.FriendRequestSend,
        OmnichannelPermissions.OwnPipeline);

    /// <summary>Gets a value indicating whether conversations, tags and quick replies may be read.</summary>
    public bool CanRead => this.Has(OmnichannelPermissions.Read);

    /// <summary>Gets a value indicating whether conversations may be handled.</summary>
    public bool CanHandle => this.Has(OmnichannelPermissions.Handle);

    /// <summary>Gets a value indicating whether the tag catalog may be managed.</summary>
    public bool CanAssign => this.Has(OmnichannelPermissions.Assign);

    /// <summary>Gets a value indicating whether pipelines of one's own may be made and changed.</summary>
    public bool CanOwnPipelines => this.Has(OmnichannelPermissions.OwnPipeline);

    /// <summary>Gets a value indicating whether organization-shared quick replies may be managed.</summary>
    public bool CanManageSharedQuickReplies => this.Has(OmnichannelPermissions.QuickReplyManage);

    /// <summary>Gets a value indicating whether the exact friend request node is granted (no wildcard or role inference).</summary>
    public bool CanSendFriendRequests => this.Has(OmnichannelPermissions.FriendRequestSend);

    /// <summary>Creates a set from the flattened wire list (wildcards are already expanded by the server).</summary>
    public static OmnichannelPermissionSet Create(params IEnumerable<string>? nodes)
    {
        if (nodes is null)
        {
            return Empty;
        }

        HashSet<string> set = new(StringComparer.OrdinalIgnoreCase);
        foreach (string node in nodes)
        {
            if (!string.IsNullOrWhiteSpace(node))
            {
                _ = set.Add(node.Trim());
            }
        }

        return set.Count == 0 ? Empty : new OmnichannelPermissionSet(set);
    }

    /// <summary>Returns whether <paramref name="node"/> is granted (exact, ordinal-ignore-case).</summary>
    public bool Has(string node) => !string.IsNullOrEmpty(node) && this.Nodes.Contains(node);

    /// <summary>Returns whether both sets grant exactly the same nodes (order and case ignored).</summary>
    public bool HasSameGrantsAs(OmnichannelPermissionSet? other)
    {
        if (ReferenceEquals(this, other))
        {
            return true;
        }

        return other is not null && this.Nodes.Count == other.Nodes.Count && this.Nodes.SetEquals(other.Nodes);
    }
}

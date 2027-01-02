// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Infrastructure.Persistence;

/// <summary>
/// The PostgreSQL notification channels, each written once. Listeners subscribe with these names and SQL text
/// interpolates them; the triggers of applied migrations spell them out, and a test holds them to this list.
/// </summary>
public static class NotificationChannels
{
    /// <summary>A push notification waits in the outbox.</summary>
    public const string Push = "nx_push";

    /// <summary>An inbound event waits to be processed.</summary>
    public const string Inbound = "nx_omni_inbound";

    /// <summary>An outbound job waits for its connector.</summary>
    public const string Outbound = "nx_omni_outbound";

    /// <summary>An inbound event waits for its media to be fetched.</summary>
    public const string Media = "nx_omni_media";

    /// <summary>A connector command waits to be carried out.</summary>
    public const string Command = "nx_omni_command";

    /// <summary>A connector command's state or result changed.</summary>
    public const string CommandResult = "nx_omni_command_result";

    /// <summary>A channel account's state, reason, or name changed.</summary>
    public const string Account = "nx_omni_account";

    /// <summary>A message's delivery state changed.</summary>
    public const string Delivery = "nx_omni_delivery";

    /// <summary>A conversation marker waits to be sent to the provider.</summary>
    public const string Marker = "nx_omni_marker";

    /// <summary>The connector wrote a conversation marker read from the provider (ids only).</summary>
    public const string MarkerChanged = "nx_omni_marker_changed";

    /// <summary>The connector wrote a contact's picture or name (ids only).</summary>
    public const string Contact = "nx_omni_contact";

    /// <summary>A stored poll changed (ids only).</summary>
    public const string Poll = "nx_omni_poll";

    /// <summary>A friend request card changed (ids only).</summary>
    public const string FriendInvite = "nx_omni_friend_invite";

    /// <summary>A transient live signal (typing, receipt, VoIP, sync) arrived for a conversation or account (ids and codes only).</summary>
    public const string LiveSignal = "nx_omni_live_signal";
}

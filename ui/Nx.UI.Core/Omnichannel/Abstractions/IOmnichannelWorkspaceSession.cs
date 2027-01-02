// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.UI.Core.Messages.Abstractions;

namespace Nx.UI.Core.Omnichannel.Abstractions;

/// <summary>
/// Segregated workspace session port for omnichannel agent inbox capabilities.
/// </summary>
public interface IOmnichannelWorkspaceSession
{
    /// <summary>
    /// Raised after the granted omnichannel permissions changed (permission push or re-authentication with a different set).
    /// It is not raised when a reconnect re-confirms the same grants and never carries an initial value:
    /// read <see cref="OmnichannelPermissions"/> after subscribing.
    /// </summary>
    event Action<OmnichannelPermissionSet>? OmnichannelPermissionsChanged;

    /// <summary>Gets the permissions granted to the signed-in member. Empty grants nothing (fail closed).</summary>
    OmnichannelPermissionSet OmnichannelPermissions { get; }

    /// <summary>Gets the agent availability calls.</summary>
    IAgentAvailabilityClient AgentAvailabilityClient { get; }

    /// <summary>Gets the deal and task calls.</summary>
    ICustomerCareClient CustomerCareClient { get; }

    /// <summary>The book of all customers.</summary>
    ICustomerBook CustomerBook { get; }

    /// <summary>Gets the filtered inbox calls.</summary>
    IInboxClient InboxClient { get; }

    /// <summary>Gets the manual channel friend request calls.</summary>
    IChannelFriendRequestClient FriendRequestClient { get; }

    /// <summary>Gets the read-only group participants call.</summary>
    IGroupParticipantClient GroupParticipantClient { get; }

    /// <summary>Gets the older-history call of omnichannel conversations.</summary>
    IConversationHistoryClient ConversationHistoryClient { get; }

    /// <summary>
    /// True when the last <see cref="IChatWorkspaceSession.LoadRoomsAsync"/> got no answer about the customer
    /// conversations, so that the ones it returned are only what this device had stored.
    /// </summary>
    bool LastConversationListLoadFailed { get; }
}

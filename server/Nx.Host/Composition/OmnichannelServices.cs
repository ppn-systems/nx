// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Abstractions.Omnichannel.Accounts;
using Nx.Abstractions.Omnichannel.Conversations;
using Nx.Abstractions.Omnichannel.Messaging;
using Nx.Abstractions.Omnichannel.Operations;

namespace Nx.Host.Composition;

/// <summary>Composition-root parameter object holding the narrow omnichannel collaborators handed to the omnichannel handler classes.</summary>
internal sealed record OmnichannelServices
{
    /// <summary>Gets the channel account service: QR login, listing, disconnect and reconnect.</summary>
    public required IChannelAccountService Accounts { get; init; }

    /// <summary>Gets the service that appoints the manager of a channel account.</summary>
    public required IChannelAccountManagerService AccountManager { get; init; }

    /// <summary>Gets the service that connects accounts linked by access token.</summary>
    public required IAccessTokenAccountService TokenAccounts { get; init; }

    /// <summary>Gets the conversation list, state and group participant reads.</summary>
    public required IConversationSyncService Sync { get; init; }

    /// <summary>Gets the older-history loader.</summary>
    public required IConversationHistoryService History { get; init; }

    /// <summary>Gets the conversation assignment service.</summary>
    public required IConversationAssignmentService Assignment { get; init; }

    /// <summary>Gets the pin, mute and manual-unread marker service.</summary>
    public required IConversationMarkerService Markers { get; init; }

    /// <summary>Gets the sender of replies and internal notes.</summary>
    public required IOutboundMessageService Outbound { get; init; }

    /// <summary>Gets the reaction, recall and read-position actions.</summary>
    public required IChannelMessageActionService MessageActions { get; init; }

    /// <summary>Gets the password login, account/workspace operations, and typing service.</summary>
    public required IChannelOperationService Operations { get; init; }
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Domain.Omnichannel.Accounts;

/// <summary>Command kind sent from Nx.Host to a connector process.</summary>
public enum ConnectorCommandKind : short
{
    /// <summary>Begin the platform's account login (QR scan, device approval, ...).</summary>
    BeginLogin = 1,

    /// <summary>Cancel a pending login.</summary>
    CancelLogin = 2,

    /// <summary>Disconnect a channel account.</summary>
    DisconnectAccount = 3,

    /// <summary>Reconnect a channel account.</summary>
    ReconnectAccount = 4,

    /// <summary>Mark a customer thread seen up to a provider message (ephemeral, never retried).</summary>
    Seen = 11,

    /// <summary>Recall an agent-sent message for both sides (never retried).</summary>
    Recall = 12,

    /// <summary>Look up one user by phone (never retried; the request JSON carries digits only and is replaced by the result when the connector finishes).</summary>
    FindUserByPhone = 21,

    /// <summary>Send one friend request to a user found by an earlier lookup (never retried; the request JSON is replaced by the result when the connector finishes).</summary>
    SendFriendRequest = 22,

    /// <summary>Withdraw one friend request; never retried; the request JSON carries the provider user id only and is replaced by the result when the connector finishes.</summary>
    UndoFriendRequest = 23,

    /// <summary>Accept one received friend request (never retried; the request JSON carries the provider user id only and is replaced by the result when the connector finishes).</summary>
    AcceptFriendRequest = 24,

    /// <summary>Decline one received friend request (never retried; as <see cref="AcceptFriendRequest"/>).</summary>
    DeclineFriendRequest = 25,

    /// <summary>Load one page of older provider history of a conversation (ephemeral, never retried; the request JSON carries ids only and is replaced by the result when the connector finishes).</summary>
    LoadOlderHistory = 31,

    /// <summary>Open a connection to the provider through an egress proxy, with no account or session, and store the outcome on the proxy (never retried).</summary>
    CheckProxy = 41,

    /// <summary>Create a poll in a group (never retried; the request JSON holds what was typed and is replaced by a result code).</summary>
    CreateConversationPoll = 51,

    /// <summary>Set the choice of the connected account in a poll (never retried; the request JSON is replaced by a result code).</summary>
    VoteConversationPoll = 52,

    /// <summary>End a poll of the connected account (never retried; the request JSON carries ids only).</summary>
    EndConversationPoll = 53,

    /// <summary>Read the results of one poll of a conversation (ephemeral, never retried; the request JSON carries ids only and is replaced by a result code).</summary>
    ReadConversationPoll = 54,
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Omnichannel.Conversations;

/// <summary>
/// Which conversation marker a request changes. Values are persisted (<c>omni_conversation_marker_push.kind</c>); never renumber.
/// </summary>
public enum ConversationMarkerKind : byte
{
    /// <summary>The conversation is pinned to the top of the account's list.</summary>
    Pin = 1,

    /// <summary>Notifications of the conversation are muted until an absolute time.</summary>
    Mute = 2,

    /// <summary>The conversation is manually marked unread.</summary>
    ManualUnread = 3,
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Socket.Omnichannel.Conversations;

/// <summary>Full marker state of a conversation as pushed by the server.</summary>
/// <param name="ConversationId">Conversation the markers belong to.</param>
/// <param name="Pinned">Whether the conversation is pinned.</param>
/// <param name="MutedUntilUnixMs">Mute end in Unix milliseconds; 0 not muted, -1 muted forever.</param>
/// <param name="ManualUnread">Whether the conversation is manually marked unread.</param>
public sealed record ConversationMarkerSnapshot(Guid ConversationId, bool Pinned, long MutedUntilUnixMs, bool ManualUnread);

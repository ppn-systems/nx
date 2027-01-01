// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Socket.Chat.Messages;

/// <summary>
/// Immutable client-side push notification for a room timeline change.
/// </summary>
public sealed record ChatTimelinePush(
    ChatMessageSnapshot Message,
    Guid QuotedSenderMemberId = default);

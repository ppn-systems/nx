// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Socket.Chat.Contacts;

/// <summary>
/// Client snapshot of a pending intra-organization friend request.
/// </summary>
public sealed record FriendRequestSnapshot(
    Guid RequestId,
    Guid PeerMemberId,
    string PeerDisplayName,
    string PeerEmail,
    Guid PeerAvatarObjectId,
    string Greeting,
    string Source,
    long CreatedAtUnixMs);

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Nx.Socket.Chat;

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

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Socket.Chat;

/// <summary>
/// Client snapshot of an accepted intra-organization friend contact.
/// </summary>
public sealed record FriendContactSnapshot(
    Guid MemberId,
    string DisplayName,
    string Email,
    Guid AvatarObjectId,
    long FriendedAtUnixMs);

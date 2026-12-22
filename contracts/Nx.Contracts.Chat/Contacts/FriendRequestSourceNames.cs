// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Chat.Contacts;

/// <summary>
/// Canonical text labels for <see cref="FriendRequestSource"/>, as stored in <c>friend_request.source</c>.
/// </summary>
public static class FriendRequestSourceNames
{
    /// <summary>Returns the canonical label of <paramref name="source"/>, or an empty string when unknown or undefined.</summary>
    public static string ToName(FriendRequestSource source) => source switch
    {
        FriendRequestSource.Unknown => string.Empty,
        FriendRequestSource.Directory => "directory",
        FriendRequestSource.Chat => "chat",
        FriendRequestSource.Profile => "profile",
        _ => string.Empty,
    };

    /// <summary>Parses a canonical label (ordinal, lowercase); anything else is <see cref="FriendRequestSource.Unknown"/>.</summary>
    public static FriendRequestSource Parse(string? name) => name switch
    {
        "directory" => FriendRequestSource.Directory,
        "chat" => FriendRequestSource.Chat,
        "profile" => FriendRequestSource.Profile,
        _ => FriendRequestSource.Unknown,
    };
}

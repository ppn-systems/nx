// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Domain.Identifiers;

namespace Nx.Domain.Chat.Contacts;

/// <summary>
/// Pure validation and normalization rules for intra-organization contacts and friend requests.
/// </summary>
public static class ContactDomainPolicy
{
    /// <summary>Maximum allowed friend request greeting length in UTF-16 characters.</summary>
    public const int MaxGreetingLength = 300;

    /// <summary>Maximum allowed friend request source label length in UTF-16 characters.</summary>
    public const int MaxSourceLength = 80;

    /// <summary>
    /// Validates and trims optional friend request greeting and source strings.
    /// </summary>
    public static bool TryNormalizeRequestMetadata(
        string? greeting,
        string? source,
        out string normalizedGreeting,
        out string normalizedSource)
    {
        normalizedGreeting = (greeting ?? string.Empty).Trim();
        normalizedSource = (source ?? string.Empty).Trim();

        return normalizedGreeting.Length <= MaxGreetingLength
            && normalizedSource.Length <= MaxSourceLength;
    }

    /// <summary>Returns true when <paramref name="peer"/> is a non-empty id different from <paramref name="caller"/>.</summary>
    public static bool IsValidPeer(MemberId caller, MemberId peer) => !peer.IsEmpty && peer != caller;
}

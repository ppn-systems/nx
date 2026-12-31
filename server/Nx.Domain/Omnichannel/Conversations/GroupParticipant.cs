// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Domain.Omnichannel.Conversations;

/// <summary>
/// One person who has written in a group conversation. Derived read-only from the stored sender of inbound group messages; it is not the provider roster.
/// </summary>
/// <param name="ProviderUserId">Provider user identifier of the sender.</param>
/// <param name="DisplayName">Latest display name of the sender.</param>
/// <param name="LastMessageAt">Time of the sender's latest message.</param>
public sealed record GroupParticipant(string ProviderUserId, string DisplayName, DateTimeOffset LastMessageAt)
{
    /// <summary>Maximum number of participants returned for one conversation.</summary>
    public const int MaxListed = 200;
}

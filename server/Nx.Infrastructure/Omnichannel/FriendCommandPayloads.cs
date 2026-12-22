// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Infrastructure.Omnichannel;

/// <summary>
/// Request carried in the <c>result</c> column of a friend lookup or friend request connector command. For a lookup it holds the
/// only persisted copy of a phone number: digits only, replaced by the result within seconds, never logged.
/// </summary>
/// <param name="Phone">Digits of the number to look up (lookup only).</param>
/// <param name="ProviderUserId">Provider user id to send the request to (send only).</param>
/// <param name="Greeting">Optional greeting (send only); <see langword="null"/> means the provider default.</param>
public sealed record FriendCommandRequest(string? Phone = null, string? ProviderUserId = null, string? Greeting = null);

/// <summary>
/// Result the connector writes over the request. It never contains the phone, the provider user id or provider text.
/// </summary>
/// <param name="Status">Short status: <c>found</c>, <c>not_found</c>, <c>sent</c>, <c>failed</c> or <c>blocked</c>.</param>
/// <param name="DisplayName">Display name of the found user; only for <c>found</c>.</param>
/// <param name="ErrorCode">Short snake_case failure code.</param>
public sealed record FriendCommandResultPayload(string Status, string? DisplayName = null, string? ErrorCode = null);

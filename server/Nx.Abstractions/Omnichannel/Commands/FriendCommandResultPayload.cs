// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Abstractions.Omnichannel.Commands;

/// <summary>
/// Result the connector writes over the request. It never contains the phone, the provider user id or provider text.
/// </summary>
/// <param name="Status">Short status: <c>found</c>, <c>not_found</c>, <c>sent</c>, <c>failed</c> or <c>blocked</c>.</param>
/// <param name="DisplayName">Display name of the found user; only for <c>found</c>.</param>
/// <param name="ErrorCode">Short snake_case failure code.</param>
public sealed record FriendCommandResultPayload(string Status, string? DisplayName = null, string? ErrorCode = null);

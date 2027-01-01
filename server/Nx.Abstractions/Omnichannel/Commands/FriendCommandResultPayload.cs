// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Abstractions.Omnichannel.Commands;

/// <summary>
/// Result the connector writes over the request. It never contains the phone, the provider user id or provider text.
/// </summary>
/// <param name="Status">Short status (<see cref="ConnectorCommandStatuses"/>).</param>
/// <param name="DisplayName">Display name of the found user; only for <see cref="ConnectorCommandStatuses.Found"/>.</param>
/// <param name="ErrorCode">Short snake_case failure code.</param>
public sealed record FriendCommandResultPayload(string Status, string? DisplayName = null, string? ErrorCode = null)
{
    /// <summary>A result that says a status only.</summary>
    public static FriendCommandResultPayload Of(string status) => new(status);

    /// <summary>A failed result with its error code.</summary>
    public static FriendCommandResultPayload Failed(string? errorCode) => new(ConnectorCommandStatuses.Failed, ErrorCode: errorCode);
}

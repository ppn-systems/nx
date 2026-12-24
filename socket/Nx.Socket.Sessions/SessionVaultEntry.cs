// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;

namespace Nx.Socket.Sessions;

/// <summary>One stored device session. Nothing else is ever stored: no password, no permission list.</summary>
/// <param name="Key">Vault key.</param>
/// <param name="HostKey">Normalized host key of the pinned server.</param>
/// <param name="WebSocketUrl">Server WebSocket URL.</param>
/// <param name="OrganizationId">Organization id.</param>
/// <param name="DisplayName">Member display name.</param>
/// <param name="Email">Sign-in email.</param>
/// <param name="Token">Device session token (secret).</param>
/// <param name="LastUsedAtUnixMs">Last successful use, Unix milliseconds.</param>
public sealed record SessionVaultEntry(
    SessionVaultKey Key,
    string HostKey,
    string WebSocketUrl,
    Guid OrganizationId,
    string DisplayName,
    string Email,
    string Token,
    long LastUsedAtUnixMs)
{
    /// <summary>
    /// The server's id of the device session the token belongs to, stable across rotation; empty in an entry written
    /// before it was stored.
    /// </summary>
    public Guid DeviceSessionId { get; init; }

    /// <summary>
    /// The organization's name as the server last sent it, so that it is shown before the first connection; null in an
    /// entry written before it was stored.
    /// </summary>
    public string? OrganizationName { get; init; }

    /// <summary>The storage object of the organization's logo; empty when it has none.</summary>
    public Guid OrganizationLogoObjectId { get; init; }

    /// <summary>
    /// Whether the member must change the password before anything else, as the server last said, so that it is known
    /// before the first connection.
    /// </summary>
    public bool MustChangePassword { get; init; }

    /// <summary>Never contains the token.</summary>
    public override string ToString()
        => string.Create(CultureInfo.InvariantCulture, $"{nameof(SessionVaultEntry)} {{ MemberId = {this.Key.MemberId} }}");
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel.Linking;

namespace Nx.Domain.Omnichannel;

/// <summary>
/// One QR login progress update. <see cref="QrImagePngBase64"/> is a credential: it is delivered only to the
/// requesting administrator, never logged, and only present while the login is pending.
/// </summary>
/// <param name="LoginId">The login (connector command) identifier.</param>
/// <param name="Progress">The login progress.</param>
/// <param name="QrImagePngBase64">The QR image while <see cref="QrLoginStatus.Pending"/>; otherwise empty.</param>
/// <param name="ExpiresAtUnixMs">QR expiry in Unix milliseconds, or 0.</param>
/// <param name="ChannelAccountId">The connected account, or <see cref="Guid.Empty"/>.</param>
/// <param name="DisplayName">The scanned account display name, or empty.</param>
/// <param name="ProxyUnavailable">Whether the login failed because its egress proxy could not be used.</param>
public sealed record QrLoginUpdate(
    Guid LoginId,
    QrLoginStatus Progress,
    string QrImagePngBase64,
    long ExpiresAtUnixMs,
    Guid ChannelAccountId,
    string DisplayName,
    bool ProxyUnavailable = false);

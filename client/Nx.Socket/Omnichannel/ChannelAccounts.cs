// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;

namespace Nx.Socket.Omnichannel;

/// <summary>Client outcome of <c>StartZaloQrLogin</c>.</summary>
public sealed record StartZaloQrLoginOutcome(OpStatus Status, Guid LoginId)
{
    /// <summary>Gets a value indicating whether the call succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}

/// <summary>Immutable copy of one <c>ZaloQrLoginUpdatedEvent</c>.</summary>
public sealed record ZaloQrLoginSnapshot(
    Guid LoginId,
    ZaloQrLoginStatus Status,
    string QrImagePngBase64,
    long ExpiresAtUnixMs,
    Guid ChannelAccountId,
    string DisplayName);

/// <summary>Server capabilities the installed contracts expose to the client.</summary>
public static class ChannelClientCapabilities
{
    /// <summary>
    /// Gets a value indicating whether <c>StartZaloQrLogin</c> can target an existing account
    /// (<c>StartZaloQrLogin.ChannelAccountId</c> exists and the server honours it).
    /// </summary>
    public static bool ZaloRelogin => true;
}

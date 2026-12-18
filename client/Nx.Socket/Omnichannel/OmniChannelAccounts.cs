// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;

namespace Nx.Socket.Omnichannel;

/// <summary>Immutable copy of one connected channel account (Zalo personal or Facebook page).</summary>
public sealed record OmniChannelAccountSnapshot(
    Guid ChannelAccountId,
    ChannelKind Kind,
    string DisplayName,
    ChannelAccountState State,
    string StateReason,
    long LastConnectedAtUnixMs);

/// <summary>Client outcome of <c>ListChannelAccounts</c>.</summary>
public sealed record ListOmniChannelAccountsOutcome(OpStatus Status, IReadOnlyList<OmniChannelAccountSnapshot> Accounts)
{
    /// <summary>Gets a value indicating whether the call succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}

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
public static class OmniChannelCapabilities
{
    /// <summary>
    /// Gets a value indicating whether <c>StartZaloQrLogin</c> can target an existing account.
    /// Becomes <c>true</c> once prompt 32 appends <c>ChannelAccountId</c> to the request.
    /// </summary>
    public static bool ZaloRelogin => false;
}

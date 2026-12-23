// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Linking;

namespace Nx.Socket.Omnichannel;

/// <summary>Client outcome of <c>StartQrLogin</c>.</summary>
public sealed record StartQrLoginOutcome(OpStatus Status, Guid LoginId)
{
    /// <summary>Gets a value indicating whether the call succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}

/// <summary>Immutable copy of one <c>QrLoginUpdatedEvent</c>.</summary>
public sealed record QrLoginSnapshot(
    Guid LoginId,
    QrLoginStatus Status,
    string QrImagePngBase64,
    long ExpiresAtUnixMs,
    Guid ChannelAccountId,
    string DisplayName,
    bool ProxyUnavailable = false);

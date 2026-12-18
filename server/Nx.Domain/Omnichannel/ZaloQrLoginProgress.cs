// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Domain.Omnichannel;

/// <summary>Progress of one Zalo QR login attempt as relayed to the requesting administrator.</summary>
public enum ZaloQrLoginProgress : byte
{
    /// <summary>The connector has not produced a QR code yet.</summary>
    Starting = 0,

    /// <summary>A QR code is waiting to be scanned.</summary>
    Pending = 1,

    /// <summary>The QR code was scanned and awaits confirmation on the phone.</summary>
    Scanned = 2,

    /// <summary>The account is connected.</summary>
    Connected = 3,

    /// <summary>The QR code expired.</summary>
    Expired = 4,

    /// <summary>The login was declined on the phone.</summary>
    Declined = 5,

    /// <summary>The login failed.</summary>
    Failed = 6,

    /// <summary>The login session was not found.</summary>
    NotFound = 7,

    /// <summary>The login was cancelled.</summary>
    Cancelled = 8,
}

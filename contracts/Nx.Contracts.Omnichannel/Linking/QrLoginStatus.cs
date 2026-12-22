// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Omnichannel.Linking;

/// <summary>
/// Progress of a QR login attempt.
/// </summary>
public enum QrLoginStatus : byte
{
    /// <summary>Login is being initialized.</summary>
    Starting = 0,

    /// <summary>QR code is waiting to be scanned.</summary>
    Pending = 1,

    /// <summary>QR code scanned; awaiting confirmation on the phone.</summary>
    Scanned = 2,

    /// <summary>Login completed.</summary>
    Connected = 3,

    /// <summary>QR code expired.</summary>
    Expired = 4,

    /// <summary>Login declined on the phone.</summary>
    Declined = 5,

    /// <summary>Login failed.</summary>
    Failed = 6,

    /// <summary>Login attempt not found.</summary>
    NotFound = 7,

    /// <summary>Login cancelled by the user.</summary>
    Cancelled = 8,

    /// <summary>The scanned account is not the targeted channel account; nothing was changed.</summary>
    AccountMismatch = 9,
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Omnichannel.Linking;

/// <summary>
/// Why a QR login ended without an account that is connected. The values 0 and 1 are the bytes the event carried as
/// "no" and "yes" to the proxy question, so a portal and a server from two releases still understand each other.
/// </summary>
public enum QrLoginFailure : byte
{
    /// <summary>Nothing more is known.</summary>
    None = 0,

    /// <summary>The egress proxy could not be used.</summary>
    ProxyUnavailable = 1,

    /// <summary>The platform did not answer in time, could not be reached, or answered with a server error.</summary>
    ProviderUnreachable = 2,

    /// <summary>The platform answered and said no.</summary>
    ProviderRefused = 3,

    /// <summary>The phone confirmed, but the session the platform gave could not be used.</summary>
    SessionNotConfirmed = 4,

    /// <summary>The account is stored and starts by itself.</summary>
    StartingLater = 5,

    /// <summary>The account to sign in again is gone.</summary>
    AccountGone = 6,

    /// <summary>The connector stopped during the sign-in.</summary>
    Interrupted = 7,
}

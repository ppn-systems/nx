// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Identity.Sessions;

namespace Nx.Socket.Sessions;

/// <summary>Result of connecting a transport.</summary>
public enum TransportConnectStatus
{
    /// <summary>Connected and hello accepted.</summary>
    Connected = 0,

    /// <summary>The server could not be reached.</summary>
    Unreachable = 1,

    /// <summary>The server requires a different wire protocol version.</summary>
    VersionMismatch = 2,
}

/// <summary>Lifecycle state of a session.</summary>
public enum SessionState
{
    /// <summary>No session.</summary>
    SignedOut = 0,

    /// <summary>Authenticated on a live connection.</summary>
    Connected = 1,

    /// <summary>Restoring or re-establishing the connection.</summary>
    Reconnecting = 2,
}

/// <summary>Why a session was ended by the server side.</summary>
public enum SessionEndReason
{
    /// <summary>A revocation push arrived.</summary>
    Revoked = 0,

    /// <summary>The server rejected the stored token (or it was missing).</summary>
    Rejected = 1,
}

/// <summary>Outcome class of an interactive sign-in.</summary>
public enum SessionSignInStatus
{
    /// <summary>Signed in.</summary>
    SignedIn = 0,

    /// <summary>The server rejected the credentials.</summary>
    Rejected = 1,

    /// <summary>The server could not be reached.</summary>
    Unreachable = 2,

    /// <summary>Protocol version mismatch.</summary>
    UpdateRequired = 3,

    /// <summary>Rate limited or temporarily unavailable; a rate limit is named by <see cref="SessionSignInResult.Failure"/>.</summary>
    ServerBusy = 4,
}

/// <summary>Result of <see cref="SessionLifecycle.SignInAsync"/>.</summary>
/// <param name="Status">Outcome class.</param>
/// <param name="Failure">Failure detail when rejected, or <see cref="IdentityAuthFailure.RateLimited"/>.</param>
/// <param name="MustChangePassword">Whether the member must change the password.</param>
public readonly record struct SessionSignInResult(SessionSignInStatus Status, IdentityAuthFailure Failure, bool MustChangePassword);

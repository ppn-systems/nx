// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Contracts.Identity;

/// <summary>
/// Wire opcodes for the Nx identity and device-session module (<c>0x1000–0x13FF</c>).
/// Values are frozen once shipped; append only and never reuse retired opcodes.
/// </summary>
public static class IdentityOpCode
{
    /// <summary>Client request to mint a single-use server nonce before opening the system browser for OIDC.</summary>
    public const ushort BeginOidcSignIn = 0x1000;

    /// <summary>Server reply carrying the connection-bound single-use OIDC nonce.</summary>
    public const ushort BeginOidcSignInReply = 0x1001;

    /// <summary>Client request completing OIDC sign-in with an ID token or PKCE authorization code.</summary>
    public const ushort CompleteOidcSignIn = 0x1002;

    /// <summary>Server reply carrying the issued device session token and organization principal.</summary>
    public const ushort CompleteOidcSignInReply = 0x1003;

    /// <summary>Client request authenticating an existing device session token after <c>WireHello</c>.</summary>
    public const ushort AuthenticateSession = 0x1004;

    /// <summary>Server reply carrying the rotated session token and authenticated principal.</summary>
    public const ushort AuthenticateSessionReply = 0x1005;

    /// <summary>Client request signing out the current device session or all devices of the member.</summary>
    public const ushort SignOutSession = 0x1006;

    /// <summary>Client request revoking a specific device session (own or org-admin authorized).</summary>
    public const ushort RevokeDeviceSession = 0x1008;

    /// <summary>Unsolicited server push notifying a live connection that its device session was revoked.</summary>
    public const ushort SessionRevoked = 0x1200;
}

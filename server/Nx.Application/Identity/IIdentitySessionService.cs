// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Domain.Identifiers;

namespace Nx.Application.Identity;

/// <summary>
/// Application service orchestrating OIDC sign-in, tenant registry checks, device session issuance/rotation, and revocation.
/// </summary>
public interface IIdentitySessionService
{
    /// <summary>Mints a single-use OIDC nonce bound to <paramref name="connectionKey"/>.</summary>
    BeginOidcSignInOutcome BeginOidcSignIn(ulong connectionKey);

    /// <summary>Completes OIDC sign-in, verifies tenant registry status, binds invites, and issues a device session.</summary>
    Task<CompleteOidcSignInOutcome> CompleteOidcSignInAsync(
        CompleteOidcSignInCommand command,
        CancellationToken ct = default);

    /// <summary>Authenticates and rotates an existing <c>nxs_</c> device session token.</summary>
    Task<AuthenticateSessionOutcome> AuthenticateSessionAsync(
        string sessionToken,
        System.Guid deviceId,
        CancellationToken ct = default);

    /// <summary>Signs out either the caller's current device session or all active sessions for the caller.</summary>
    Task SignOutAsync(
        NxRequestContext context,
        bool allDevices,
        CancellationToken ct = default);

    /// <summary>Revokes a specific device session inside the caller's organization.</summary>
    Task<RevokeSessionStatus> RevokeDeviceSessionAsync(
        NxRequestContext context,
        MemberId targetMemberId,
        DeviceSessionId targetSessionId,
        CancellationToken ct = default);
}

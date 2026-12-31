// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Identity.Sessions;

/// <summary>
/// Application service orchestrating standalone password sign-in, device session issuance/rotation,
/// sign-out, and device session revocation.
/// </summary>
public interface IIdentitySessionService
{
    /// <summary>Signs in a pre-provisioned member using organization slug, email, and password.</summary>
    Task<SignInWithPasswordOutcome> SignInWithPasswordAsync(
        SignInWithPasswordCommand command,
        CancellationToken ct = default);

    /// <summary>Authenticates and rotates an existing <c>nxs_</c> device session token.</summary>
    Task<AuthenticateSessionOutcome> AuthenticateSessionAsync(
        string sessionToken,
        Guid deviceId,
        CancellationToken ct = default);

    /// <summary>Signs out either the caller's current device session or all active sessions for the caller.</summary>
    Task SignOutAsync(
        RequestContext context,
        bool allDevices,
        CancellationToken ct = default);

    /// <summary>Revokes a specific device session inside the caller's organization.</summary>
    Task<OpStatus> RevokeDeviceSessionAsync(
        RequestContext context,
        MemberId targetMemberId,
        DeviceSessionId targetSessionId,
        CancellationToken ct = default);
}

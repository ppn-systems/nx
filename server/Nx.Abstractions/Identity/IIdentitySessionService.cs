// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Identity;

/// <summary>
/// Application service orchestrating standalone password sign-in, device session issuance/rotation,
/// pre-provisioned member creation, and password self-service.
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

    /// <summary>Pre-provisions a member account inside the caller's organization.</summary>
    Task<ProvisionMemberOutcome> ProvisionMemberAsync(
        RequestContext context,
        ProvisionMemberCommand command,
        CancellationToken ct = default);

    /// <summary>Changes the authenticated caller's own password.</summary>
    Task<OpStatus> ChangeOwnPasswordAsync(
        RequestContext context,
        ChangeOwnPasswordCommand command,
        CancellationToken ct = default);
}

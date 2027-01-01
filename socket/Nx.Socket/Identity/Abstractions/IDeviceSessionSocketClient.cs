// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Sessions;
using Nx.Socket.Identity.Members;
using Nx.Socket.Identity.Sessions;

namespace Nx.Socket.Identity.Abstractions;

/// <summary>Sign-in, device sessions and the caller password.</summary>
public interface IDeviceSessionSocketClient
{
    /// <summary>Signs in with pre-provisioned organization slug, email, and password.</summary>
    Task<SignInWithPasswordOutcome> SignInWithPasswordAsync(
        string organizationSlug,
        string email,
        string password,
        Guid deviceId,
        string deviceName,
        CancellationToken ct = default);

    /// <summary>Authenticates and rotates an existing <c>nxs_</c> device session token after WireHello.</summary>
    Task<SessionAuthOutcome> AuthenticateSessionAsync(
        string sessionToken,
        Guid deviceId,
        CancellationToken ct = default);

    /// <summary>
    /// Signs out the current device session (or every device session when <paramref name="allDevices"/> is set).
    /// The reply is bounded to 3 seconds because the server may close the connection while handling the request.
    /// </summary>
    Task<OpStatus> SignOutSessionAsync(bool allDevices = false, CancellationToken ct = default);

    /// <summary>Revokes a specific device session (caller's own or, for admins, another member's).</summary>
    Task<OpStatus> RevokeDeviceSessionAsync(
        Guid targetMemberId,
        Guid targetDeviceSessionId,
        CancellationToken ct = default);

    /// <summary>Changes the caller's own password.</summary>
    Task<PasswordWriteSnapshot> ChangeOwnPasswordAsync(
        string currentPassword,
        string newPassword,
        bool revokeOtherSessions = false,
        CancellationToken ct = default);

    /// <summary>
    /// Asks for the server's share of the key of the data on this device. A refusal, no answer and a malformed reply are told
    /// apart; only the caller's own cancellation is thrown.
    /// </summary>
    Task<LocalDataKeyShareOutcome> GetLocalDataKeyShareAsync(CancellationToken ct = default);

    /// <summary>Subscribes to server pushes that revoke this device session.</summary>
    IDisposable SubscribeSessionRevoked(Action<SessionRevokeReason> callback);

    /// <summary>Lists a member's device sessions.</summary>
    Task<(OpStatus Status, IReadOnlyList<DeviceSessionSnapshot> Sessions)> ListMemberDeviceSessionsAsync(
        Guid memberId,
        CancellationToken ct = default);
}

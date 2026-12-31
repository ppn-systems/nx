// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Sessions;

namespace Nx.Socket.Sessions.Abstractions;

/// <summary>One long-lived connection to one pinned server.</summary>
public interface ISessionTransport
{
    /// <summary>Gets a value indicating whether the connection is currently negotiated.</summary>
    bool IsConnected { get; }

    /// <summary>Connects with the pinned key and completes the wire hello.</summary>
    Task<TransportConnectStatus> ConnectAsync(CancellationToken ct = default);

    /// <summary>
    /// Asks the server for a sign of life on the connection that is up now. <see langword="false"/> when none came within
    /// <paramref name="limit"/>.
    /// </summary>
    Task<bool> PingAsync(TimeSpan limit, CancellationToken ct = default);

    /// <summary>Signs in with a password.</summary>
    Task<SessionAuthReply> SignInWithPasswordAsync(string organizationSlug, string email, string password, Guid deviceId, string deviceName, CancellationToken ct = default);

    /// <summary>Authenticates (and rotates) an existing device session token.</summary>
    Task<SessionAuthReply> AuthenticateAsync(string sessionToken, Guid deviceId, CancellationToken ct = default);

    /// <summary>
    /// Asks the server for its half of the key of the data on this device. The answer is
    /// <see cref="KeyShareStatus.Refused"/> only for a refusal of the member's own state.
    /// </summary>
    Task<KeyShareReply> GetKeyShareAsync(CancellationToken ct = default);

    /// <summary>Signs out the current device session on the server.</summary>
    Task<OpStatus> SignOutAsync(CancellationToken ct = default);

    /// <summary>Subscribes to the server push that revokes this device session.</summary>
    IDisposable SubscribeRevoked(Action<SessionRevokeReason> callback);
}

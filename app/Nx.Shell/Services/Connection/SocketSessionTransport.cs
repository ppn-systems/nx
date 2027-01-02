// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Common.Wire;
using Nx.Contracts.Identity.Sessions;
using Nx.Socket.Connection;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Sessions;
using Nx.Socket.Sessions;
using Nx.Socket.Sessions.Abstractions;
using Nx.Socket.Trust;

namespace Nx.Shell.Services.Connection;

/// <summary>Adapts one long-lived <see cref="ISocketSession"/> to <see cref="ISessionTransport"/>. Never disposes the socket.</summary>
internal sealed class SocketSessionTransport(ISocketSession socket) : ISessionTransport
{
    public bool IsConnected => socket.IsNegotiated;

    public async Task<TransportConnectStatus> ConnectAsync(CancellationToken ct = default)
    {
        WireHelloOutcome hello;
        try
        {
            hello = await socket.ConnectAndNegotiateAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (RequestRejectionMapper.TryMap(ex, out OpStatus refusal))
        {
            throw new SessionRefusedException(refusal, ex);
        }
        catch (Exception ex) when (ServerKeyMismatch.IsMatch(ex))
        {
            return TransportConnectStatus.ServerKeyMismatch;
        }
        catch (Exception ex) when (ServerKeyMismatch.CameAfterProof(ex) && !ct.IsCancellationRequested)
        {
            return TransportConnectStatus.ProvedUnanswered;
        }

        return hello.Status switch
        {
            WireHelloStatus.Ok => TransportConnectStatus.Connected,
            WireHelloStatus.VersionMismatch => TransportConnectStatus.VersionMismatch,
            WireHelloStatus.AlreadyNegotiated => TransportConnectStatus.Unreachable,
            _ => TransportConnectStatus.Unreachable,
        };
    }

    public Task<bool> PingAsync(TimeSpan limit, CancellationToken ct = default) => socket.PingAsync(limit, ct);

    public async Task<SessionAuthReply> SignInWithPasswordAsync(
        string organizationSlug,
        string email,
        string password,
        Guid deviceId,
        string deviceName,
        CancellationToken ct = default)
    {
        SignInWithPasswordOutcome o;
        try
        {
            o = await socket.DeviceSessions
                .SignInWithPasswordAsync(organizationSlug, email, password, deviceId, deviceName, ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (RequestRejectionMapper.TryMap(ex, out OpStatus refusal))
        {
            throw new SessionRefusedException(refusal, ex);
        }

        return ToReply(
            status: o.Status,
            failure: o.Failure,
            token: o.SessionToken,
            organizationId: o.OrganizationId,
            memberId: o.MemberId,
            deviceSessionId: o.DeviceSessionId,
            displayName: o.DisplayName,
            permissions: o.EffectivePermissions,
            mustChangePassword: o.MustChangePassword,
            isOrganizationAdmin: o.IsOrganizationAdmin,
            organizationName: o.OrganizationName,
            organizationLogoObjectId: o.OrganizationLogoObjectId);
    }

    public async Task<SessionAuthReply> AuthenticateAsync(string sessionToken, Guid deviceId, CancellationToken ct = default)
    {
        SessionAuthOutcome o = await socket.DeviceSessions.AuthenticateSessionAsync(sessionToken, deviceId, ct).ConfigureAwait(false);

        return ToReply(
            status: o.Status,
            failure: o.Failure,
            token: o.RotatedSessionToken,
            organizationId: o.OrganizationId,
            memberId: o.MemberId,
            deviceSessionId: o.DeviceSessionId,
            displayName: o.DisplayName,
            permissions: o.EffectivePermissions,
            mustChangePassword: o.MustChangePassword,
            isOrganizationAdmin: o.IsOrganizationAdmin,
            organizationName: o.OrganizationName,
            organizationLogoObjectId: o.OrganizationLogoObjectId);
    }

    public async Task<KeyShareReply> GetKeyShareAsync(CancellationToken ct = default)
    {
        LocalDataKeyShareOutcome outcome = await socket.DeviceSessions.GetLocalDataKeyShareAsync(ct).ConfigureAwait(false);
        return outcome.Result switch
        {
            LocalDataKeyShareResult.Received => new KeyShareReply(KeyShareStatus.Received, outcome.KeyShare),

            // A limit or a fault is "refused" on the wire too, and passes.
            LocalDataKeyShareResult.Refused when outcome.Status is OpStatus.Forbidden or OpStatus.Unauthorized
                => new KeyShareReply(KeyShareStatus.Refused, []),
            LocalDataKeyShareResult.Refused or LocalDataKeyShareResult.NoAnswer or LocalDataKeyShareResult.MalformedReply or _
                => KeyShareReply.TryAgain,
        };
    }

    public Task<OpStatus> SignOutAsync(CancellationToken ct = default) => socket.DeviceSessions.SignOutSessionAsync(false, ct);

    public IDisposable SubscribeRevoked(Action<SessionRevokeReason> callback) => socket.DeviceSessions.SubscribeSessionRevoked(callback);

    // The sign-in answer and the resume answer are different types with the same fields.
    private static SessionAuthReply ToReply(
        OpStatus status,
        IdentityAuthFailure failure,
        string? token,
        Guid organizationId,
        Guid memberId,
        Guid deviceSessionId,
        string? displayName,
        string[]? permissions,
        bool mustChangePassword,
        bool isOrganizationAdmin,
        string organizationName,
        Guid organizationLogoObjectId)
        => new(
            status,
            failure,
            token ?? string.Empty,
            organizationId,
            memberId,
            deviceSessionId,
            displayName ?? string.Empty,
            permissions ?? [],
            mustChangePassword,
            isOrganizationAdmin)
        {
            OrganizationName = organizationName,
            OrganizationLogoObjectId = organizationLogoObjectId,
        };
}

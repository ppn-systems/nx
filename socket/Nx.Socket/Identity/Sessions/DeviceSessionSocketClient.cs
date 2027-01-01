// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Codec.Pooling;
using Nalix.Codec.Security.Primitives;
using Nalix.SDK.Options;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Sessions;
using Nx.Contracts.Identity.Sessions.C2S;
using Nx.Contracts.Identity.Sessions.S2C;
using Nx.Socket.Connection;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.Members;

namespace Nx.Socket.Identity.Sessions;

/// <summary>Sign-in, device sessions and the caller password.</summary>
internal sealed class DeviceSessionSocketClient : IDeviceSessionSocketClient
{
    private readonly ISocketRequestChannel _channel;

    public DeviceSessionSocketClient(ISocketRequestChannel channel) => _channel = channel;

    /// <summary>Signs in with pre-provisioned organization slug, email, and password.</summary>
    public async Task<SignInWithPasswordOutcome> SignInWithPasswordAsync(
        string organizationSlug,
        string email,
        string password,
        Guid deviceId,
        string deviceName,
        CancellationToken ct = default)
    {
        _channel.ThrowIfDisposed();

        using PacketScope<SignInWithPassword> lease = PacketFactory<SignInWithPassword>.Acquire();
        PopulateSignInWithPassword(lease.Value, organizationSlug, email, password, deviceId, deviceName);
        SignInWithPassword packet = lease.Value;

        using SignInWithPasswordReply reply = await _channel
            .RequestAsync<SignInWithPasswordReply>(packet, RequestTimeouts.Default, ct)
            .ConfigureAwait(false);

        if (reply.Status == OpStatus.Ok)
        {
            _channel.MarkAuthenticated();
        }

        SessionPrincipalSnapshot principal = ReadPrincipal(reply.Principal);
        return new SignInWithPasswordOutcome(
            Status: reply.Status,
            Failure: reply.Failure,
            SessionToken: reply.SessionToken,
            OrganizationId: principal.OrganizationId,
            MemberId: principal.MemberId,
            DeviceSessionId: principal.DeviceSessionId,
            DisplayName: principal.DisplayName,
            EffectivePermissions: principal.EffectivePermissions,
            MustChangePassword: reply.MustChangePassword,
            HomeNodeWebSocketUrl: reply.HomeNodeWebSocketUrl,
            IsOrganizationAdmin: principal.IsOrganizationAdmin)
        {
            OrganizationName = principal.OrganizationName,
            OrganizationLogoObjectId = principal.OrganizationLogoObjectId,
        };
    }

    /// <summary>
    /// Fills a sign-in packet. Slug and email are trimmed here because the service trims before checking the length,
    /// while the wire bounds are exact: stray whitespace must never push a valid value over the bound. The password is sent as typed.
    /// </summary>
    internal static void PopulateSignInWithPassword(
        SignInWithPassword packet,
        string? organizationSlug,
        string? email,
        string? password,
        Guid deviceId,
        string? deviceName)
    {
        packet.OrganizationSlug = organizationSlug?.Trim() ?? string.Empty;
        packet.Email = email?.Trim() ?? string.Empty;
        packet.Password = password ?? string.Empty;
        packet.DeviceId = deviceId;
        packet.DeviceName = deviceName ?? string.Empty;
    }

    /// <summary>Fills a session-authentication packet; the token is trimmed so whitespace cannot exceed the exact wire bound.</summary>
    internal static void PopulateAuthenticateSession(AuthenticateSession packet, string? sessionToken, Guid deviceId)
    {
        packet.SessionToken = sessionToken?.Trim() ?? string.Empty;
        packet.DeviceId = deviceId;
    }

    /// <summary>Authenticates and rotates an existing <c>nxs_</c> device session token after <c>WireHello</c>.</summary>
    public async Task<SessionAuthOutcome> AuthenticateSessionAsync(
        string sessionToken,
        Guid deviceId,
        CancellationToken ct = default)
    {
        _channel.ThrowIfDisposed();

        using PacketScope<AuthenticateSession> lease = PacketFactory<AuthenticateSession>.Acquire();
        PopulateAuthenticateSession(lease.Value, sessionToken, deviceId);

        using AuthenticateSessionReply reply = await _channel
            .RequestAsync<AuthenticateSessionReply>(lease.Value, RequestTimeouts.Default, ct)
            .ConfigureAwait(false);

        if (reply.Status == OpStatus.Ok)
        {
            _channel.MarkAuthenticated();
        }

        SessionPrincipalSnapshot principal = ReadPrincipal(reply.Principal);
        return new SessionAuthOutcome(
            Status: reply.Status,
            Failure: reply.Failure,
            RotatedSessionToken: reply.RotatedSessionToken,
            OrganizationId: principal.OrganizationId,
            MemberId: principal.MemberId,
            DeviceSessionId: principal.DeviceSessionId,
            DisplayName: principal.DisplayName,
            EffectivePermissions: principal.EffectivePermissions,
            IsOrganizationAdmin: principal.IsOrganizationAdmin)
        {
            OrganizationName = principal.OrganizationName,
            OrganizationLogoObjectId = principal.OrganizationLogoObjectId,
            MustChangePassword = reply.MustChangePassword,
        };
    }

    /// <summary>Copies a <see cref="SessionPrincipalWire"/> into plain values; a null wire yields empty values.</summary>
    internal static SessionPrincipalSnapshot ReadPrincipal(SessionPrincipalWire? wire)
        => wire is null
            ? new SessionPrincipalSnapshot(Guid.Empty, Guid.Empty, Guid.Empty, string.Empty, [], false, string.Empty, Guid.Empty)
            : new SessionPrincipalSnapshot(
                OrganizationId: wire.OrganizationId,
                MemberId: wire.MemberId,
                DeviceSessionId: wire.DeviceSessionId,
                DisplayName: wire.DisplayName ?? string.Empty,
                EffectivePermissions: wire.EffectivePermissions is null ? [] : [.. wire.EffectivePermissions],
                IsOrganizationAdmin: wire.IsOrganizationAdmin,
                OrganizationName: wire.OrganizationName ?? string.Empty,
                OrganizationLogoObjectId: wire.OrganizationLogoObjectId);

    /// <inheritdoc />
    public Task<OpStatus> SignOutSessionAsync(bool allDevices = false, CancellationToken ct = default)
        => _channel.SendMutationAsync<SignOutSession>(
            p => PopulateSignOutSession(p, allDevices),
            ct, RequestTimeouts.SignOut);

    internal static void PopulateSignOutSession(SignOutSession packet, bool allDevices)
        => packet.AllDevices = allDevices;

    /// <summary>Revokes a specific device session (caller's own or, for admins, another member's).</summary>
    public Task<OpStatus> RevokeDeviceSessionAsync(
        Guid targetMemberId,
        Guid targetDeviceSessionId,
        CancellationToken ct = default)
        => _channel.SendMutationAsync<RevokeDeviceSession>(
            packet =>
            {
                packet.TargetMemberId = targetMemberId;
                packet.TargetDeviceSessionId = targetDeviceSessionId;
            },
            ct);

    /// <summary>Changes the caller's own password.</summary>
    public Task<PasswordWriteSnapshot> ChangeOwnPasswordAsync(
        string currentPassword,
        string newPassword,
        bool revokeOtherSessions = false,
        CancellationToken ct = default)
        => _channel.RequestPasswordWriteAsync<ChangeOwnPassword, ChangeOwnPasswordReply>(
            p =>
            {
                p.CurrentPassword = currentPassword ?? string.Empty;
                p.NewPassword = newPassword ?? string.Empty;
                p.RevokeOtherSessions = revokeOtherSessions;
            },
            static reply => new PasswordWriteSnapshot(reply.Status, reply.MinPasswordLength),
            ct);

    /// <inheritdoc />
    [SuppressMessage("Design", "CA1031", Justification = "Whatever stops the answer from arriving is reported as no answer.")]
    public async Task<LocalDataKeyShareOutcome> GetLocalDataKeyShareAsync(CancellationToken ct = default)
    {
        _channel.ThrowIfDisposed();

        using PacketScope<GetLocalDataKeyShare> lease = PacketFactory<GetLocalDataKeyShare>.Acquire();
        GetLocalDataKeyShareReply answer;
        try
        {
            answer = await _channel
                .RequestAsync<GetLocalDataKeyShareReply>(lease.Value, RequestTimeouts.Default, ct)
                .ConfigureAwait(false);
        }
        catch (RequestRejectedException ex)
        {
            return new LocalDataKeyShareOutcome(LocalDataKeyShareResult.Refused, RequestRejectionMapper.ToStatus(ex), []);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return new LocalDataKeyShareOutcome(LocalDataKeyShareResult.NoAnswer, OpStatus.Fault, []);
        }

        using GetLocalDataKeyShareReply reply = answer;
        byte[] received = reply.KeyShare ?? [];
        try
        {
            if (reply.Status != OpStatus.Ok)
            {
                return new LocalDataKeyShareOutcome(LocalDataKeyShareResult.Refused, reply.Status, []);
            }

            // All zeros is what a buffer cleared too early looks like, and the caller keeps the first value it gets.
            return received.Length == GetLocalDataKeyShareReply.KeyShareLength && received.AsSpan().ContainsAnyExcept((byte)0)
                ? new LocalDataKeyShareOutcome(LocalDataKeyShareResult.Received, reply.Status, [.. received])
                : new LocalDataKeyShareOutcome(LocalDataKeyShareResult.MalformedReply, reply.Status, []);
        }
        finally
        {
            MemorySecurity.ZeroMemory(received);
        }
    }

    /// <summary>Subscribes to server pushes that revoke this device session.</summary>
    public IDisposable SubscribeSessionRevoked(Action<SessionRevokeReason> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return _channel.Subscribe<SessionRevokedEvent>(pkt => callback(pkt.Reason));
    }

    /// <summary>Lists a member's device sessions.</summary>
    public Task<(OpStatus Status, IReadOnlyList<DeviceSessionSnapshot> Sessions)> ListMemberDeviceSessionsAsync(
        Guid memberId,
        CancellationToken ct = default)
        => _channel.RequestPooledAsync<ListMemberDeviceSessions, ListMemberDeviceSessionsReply, (OpStatus, IReadOnlyList<DeviceSessionSnapshot>)>(
            packet => packet.TargetMemberId = memberId,
            static reply => (reply.Status, CopyDeviceSessions(reply.Sessions)),
            ct);

    internal static DeviceSessionSnapshot[] CopyDeviceSessions(DeviceSessionWire[]? wires)
    {
        if (wires is null || wires.Length == 0)
        {
            return [];
        }

        DeviceSessionSnapshot[] result = new DeviceSessionSnapshot[wires.Length];
        for (int i = 0; i < result.Length; i++)
        {
            DeviceSessionWire wire = wires[i];
            result[i] = new DeviceSessionSnapshot(
                wire.DeviceSessionId,
                wire.DeviceName ?? string.Empty,
                wire.CreatedAtUnixMs,
                wire.LastSeenAtUnixMs,
                wire.IsCurrent);
        }

        return result;
    }
}

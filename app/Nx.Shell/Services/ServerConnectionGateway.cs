// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Socket.Identity;
using Nx.Socket.Session;
using Nx.Socket.Trust;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Services;
using Nx.UI.Core.Trust;

namespace Nx.Shell.Services;

/// <summary>
/// Production <see cref="IServerConnectionGateway"/> backed by <see cref="ServerProbeClient"/> and <see cref="IKnownHostStore"/>.
/// </summary>
public sealed class ServerConnectionGateway : IServerConnectionGateway
{
    private readonly IKnownHostStore _knownHosts;
    private readonly ILocalizationService _loc;
    private readonly TimeProvider _time;

    /// <summary>Initializes a new <see cref="ServerConnectionGateway"/>.</summary>
    public ServerConnectionGateway(
        IKnownHostStore knownHosts,
        TimeProvider? time = null,
        ILocalizationService? localization = null)
    {
        ArgumentNullException.ThrowIfNull(knownHosts);
        _knownHosts = knownHosts;
        _loc = localization ?? new LocalizationService();
        _time = time ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async Task<ServerConnectionOutcome> ProbeServerAsync(string rawServerInput, CancellationToken ct = default)
    {
        if (!ServerEndpointNormalizer.TryNormalize(rawServerInput, out NormalizedServerEndpoint normalized))
        {
            bool looksInsecureRemote = !string.IsNullOrWhiteSpace(rawServerInput)
                && rawServerInput.Trim().StartsWith("ws://", StringComparison.OrdinalIgnoreCase);

            return new ServerConnectionOutcome(
                false,
                looksInsecureRemote ? ServerConnectionFailure.TlsRequired : ServerConnectionFailure.InvalidEndpoint,
                null,
                null);
        }

        KnownHostRecord? pinned = await _knownHosts.GetAsync(normalized.HostKey, ct).ConfigureAwait(false);
        ServerProbeOutcome probe = await ServerProbeClient.ProbeAsync(
            normalized.WebSocketUri.ToString(),
            pinned?.PublicKeyHex,
            ClientPlatform.Windows,
            "0.1.0",
            ct).ConfigureAwait(false);

        return probe.Status switch
        {
            ServerProbeStatus.TrustedPinned => new ServerConnectionOutcome(
                true,
                ServerConnectionFailure.None,
                new PinnedServerEndpoint
                {
                    HostKey = probe.HostKey,
                    WebSocketUrl = probe.WebSocketUri?.ToString() ?? normalized.WebSocketUri.ToString(),
                    ServerPublicKeyHex = probe.ServerPublicKeyHex,
                    SshFingerprint = probe.SshFingerprint,
                },
                null),
            ServerProbeStatus.TofuConfirmationRequired => new ServerConnectionOutcome(
                false,
                ServerConnectionFailure.TofuConfirmationRequired,
                null,
                new PinnedServerEndpoint
                {
                    HostKey = probe.HostKey,
                    WebSocketUrl = probe.WebSocketUri?.ToString() ?? normalized.WebSocketUri.ToString(),
                    ServerPublicKeyHex = probe.ServerPublicKeyHex,
                    SshFingerprint = probe.SshFingerprint,
                }),
            ServerProbeStatus.HostKeyMismatch => new ServerConnectionOutcome(
                false,
                ServerConnectionFailure.HostKeyMismatch,
                null,
                null,
                Detail: probe.Detail),
            ServerProbeStatus.ProtocolVersionMismatch => new ServerConnectionOutcome(
                false,
                ServerConnectionFailure.ClientUpgradeRequired,
                null,
                null,
                RequiredProtocolVersion: probe.RequiredProtocolVersion),
            ServerProbeStatus.TlsRequired => new ServerConnectionOutcome(false, ServerConnectionFailure.TlsRequired, null, null),
            ServerProbeStatus.InvalidEndpoint => new ServerConnectionOutcome(false, ServerConnectionFailure.InvalidEndpoint, null, null),
            ServerProbeStatus.NetworkError or _ => new ServerConnectionOutcome(
                false,
                ServerConnectionFailure.NetworkError,
                null,
                null,
                Detail: probe.Detail),
        };
    }

    /// <inheritdoc />
    public async Task<PinnedServerEndpoint> TrustAndPinHostAsync(
        PinnedServerEndpoint pendingServer,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pendingServer);

        KnownHostRecord record = new(
            pendingServer.HostKey,
            pendingServer.WebSocketUrl,
            pendingServer.ServerPublicKeyHex,
            pendingServer.SshFingerprint,
            _time.GetUtcNow());

        await _knownHosts.SaveAsync(record, ct).ConfigureAwait(false);
        return pendingServer;
    }

    /// <inheritdoc />
    [SuppressMessage(
        "Reliability",
        "CA2000:Dispose objects before losing scope",
        Justification = "Ownership of SocketSession and SocketWorkspaceSession transfers to PasswordSignInOutcome.Session on success; disposed in finally on failure.")]
    public async Task<PasswordSignInOutcome> SignInWithPasswordAsync(
        PinnedServerEndpoint server,
        string organizationSlug,
        string email,
        string password,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(server);
        ArgumentNullException.ThrowIfNull(organizationSlug);
        ArgumentNullException.ThrowIfNull(email);
        ArgumentNullException.ThrowIfNull(password);

        SocketSession? session = new(new SocketSessionOptions
        {
            WebSocketUri = new Uri(server.WebSocketUrl),
            ServerPublicKeyHex = server.ServerPublicKeyHex,
            AllowTofuProbe = false,
            Platform = ClientPlatform.Windows,
            Build = "0.1.0",
        });

        try
        {
            WireHelloOutcome hello = await session.ConnectAndNegotiateAsync(ct).ConfigureAwait(false);
            if (hello.Status != WireHelloStatus.Ok)
            {
                return new PasswordSignInOutcome(false, SignInFailure.InvalidRequest, null);
            }

            SignInWithPasswordOutcome auth = await session.SignInWithPasswordAsync(
                organizationSlug,
                email,
                password,
                Guid.NewGuid(),
                Environment.MachineName,
                ct).ConfigureAwait(false);

            if (auth.Status != OpStatus.Ok)
            {
                return new PasswordSignInOutcome(false, MapAuthFailure(auth.Failure), null, auth.MustChangePassword);
            }

            ServerAccountDescriptor descriptor = new()
            {
                ScopeKey = ServerScopeKey.Compute(server.HostKey, auth.OrganizationId, auth.MemberId),
                Server = server,
                OrganizationId = auth.OrganizationId,
                OrganizationName = organizationSlug.Trim(),
                MemberId = auth.MemberId,
                DisplayName = auth.DisplayName,
                IsShowcase = false,
            };

            IWorkspaceSession workspaceSession = new SocketWorkspaceSession(descriptor, session, _loc, _time);
            session = null;
            return new PasswordSignInOutcome(true, SignInFailure.None, workspaceSession, auth.MustChangePassword);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new PasswordSignInOutcome(false, SignInFailure.InvalidRequest, null);
        }
        finally
        {
            if (session is not null)
            {
                await session.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private static SignInFailure MapAuthFailure(IdentityAuthFailure failure)
        => failure switch
        {
            IdentityAuthFailure.None => SignInFailure.None,
            IdentityAuthFailure.InvalidRequest => SignInFailure.InvalidRequest,
            IdentityAuthFailure.NotProvisioned => SignInFailure.NotProvisioned,
            IdentityAuthFailure.InvalidCredentials => SignInFailure.InvalidCredentials,
            IdentityAuthFailure.AccountDisabled => SignInFailure.AccountDisabled,
            IdentityAuthFailure.OrganizationSuspended => SignInFailure.OrganizationSuspended,
            IdentityAuthFailure.RateLimited => SignInFailure.RateLimited,
            IdentityAuthFailure.PasswordChangeRequired => SignInFailure.PasswordChangeRequired,
            IdentityAuthFailure.InvalidToken
                or IdentityAuthFailure.NonceMismatch
                or IdentityAuthFailure.TenantNotAllowed
                or IdentityAuthFailure.ServerUnactivated
                or IdentityAuthFailure.RegistryUnavailable
                or IdentityAuthFailure.SessionExpired
                or IdentityAuthFailure.SessionRevoked
                or IdentityAuthFailure.InsufficientRolePriority
                or _ => SignInFailure.UnexpectedError,
        };
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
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
using Nx.UI.Core.LocalStore;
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
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly IScopeKeyStore? _scopeKeyStore;

    /// <summary>Initializes a new <see cref="ServerConnectionGateway"/>.</summary>
    public ServerConnectionGateway(
        IKnownHostStore knownHosts,
        TimeProvider? time = null,
        LocalizationService? localization = null,
        IScopeKeyStore? scopeKeyStore = null)
    {
        ArgumentNullException.ThrowIfNull(knownHosts);
        _knownHosts = knownHosts;
        _loc = localization ?? new LocalizationService();
        _time = time ?? TimeProvider.System;
        _scopeKeyStore = scopeKeyStore;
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
                looksInsecureRemote ? ServerProbeStatus.TlsRequired : ServerProbeStatus.InvalidEndpoint,
                null,
                null);
        }

        KnownHostRecord? pinned = await _knownHosts.GetAsync(normalized.HostKey, ct).ConfigureAwait(false);
        ServerProbeOutcome probe = await ServerProbeClient.ProbeAsync(
            normalized.WebSocketUri.ToString(),
            pinned?.PublicKeyHex,
            ResolveClientPlatform(),
            ClientBuildInfo.Version,
            ct).ConfigureAwait(false);

        return probe.Status switch
        {
            ServerProbeStatus.TrustedPinned => new ServerConnectionOutcome(
                true,
                ServerProbeStatus.TrustedPinned,
                new PinnedServerEndpoint
                {
                    HostKey = probe.HostKey,
                    WebSocketUrl = probe.WebSocketUri?.ToString() ?? normalized.WebSocketUri.ToString(),
                    ServerPublicKeyHex = probe.ServerPublicKeyHex,
                },
                null),
            ServerProbeStatus.TofuConfirmationRequired => new ServerConnectionOutcome(
                false,
                ServerProbeStatus.TofuConfirmationRequired,
                null,
                new PinnedServerEndpoint
                {
                    HostKey = probe.HostKey,
                    WebSocketUrl = probe.WebSocketUri?.ToString() ?? normalized.WebSocketUri.ToString(),
                    ServerPublicKeyHex = probe.ServerPublicKeyHex,
                }),
            ServerProbeStatus.HostKeyMismatch => new ServerConnectionOutcome(
                false,
                ServerProbeStatus.HostKeyMismatch,
                null,
                null,
                Detail: probe.Detail),
            ServerProbeStatus.ProtocolVersionMismatch => new ServerConnectionOutcome(
                false,
                ServerProbeStatus.ProtocolVersionMismatch,
                null,
                null,
                RequiredProtocolVersion: probe.RequiredProtocolVersion),
            ServerProbeStatus.TlsRequired => new ServerConnectionOutcome(false, ServerProbeStatus.TlsRequired, null, null),
            ServerProbeStatus.InvalidEndpoint => new ServerConnectionOutcome(false, ServerProbeStatus.InvalidEndpoint, null, null),
            ServerProbeStatus.NetworkError or _ => new ServerConnectionOutcome(
                false,
                ServerProbeStatus.NetworkError,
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
            Platform = ResolveClientPlatform(),
            Build = ClientBuildInfo.Version,
        });
        ILocalWorkspaceStore? localStore = null;

        try
        {
            WireHelloOutcome hello = await session.ConnectAndNegotiateAsync(ct).ConfigureAwait(false);
            if (hello.Status != WireHelloStatus.Ok)
            {
                return new PasswordSignInOutcome(false, IdentityAuthFailure.InvalidRequest, null);
            }

            SignInWithPasswordOutcome auth = await session.SignInWithPasswordAsync(
                organizationSlug,
                email,
                password,
                Guid.CreateVersion7(),
                Environment.MachineName,
                ct).ConfigureAwait(false);

            if (auth.Status != OpStatus.Ok)
            {
                IdentityAuthFailure failure = auth.Failure != IdentityAuthFailure.None
                    ? auth.Failure
                    : IdentityAuthFailure.InvalidRequest;
                return new PasswordSignInOutcome(false, failure, null, auth.MustChangePassword);
            }

            ServerAccountDescriptor descriptor = new()
            {
                ScopeKey = ServerScopeKey.Compute(server.HostKey, auth.OrganizationId, auth.MemberId),
                Server = server,
                OrganizationId = auth.OrganizationId,
                OrganizationName = organizationSlug.Trim(),
                OrganizationSlug = organizationSlug.Trim(),
                MemberId = auth.MemberId,
                DisplayName = auth.DisplayName,
                Email = email.Trim(),
                EffectivePermissions = new HashSet<string>(auth.EffectivePermissions ?? [], StringComparer.OrdinalIgnoreCase),
            };

            localStore = await this.OpenLocalStoreAsync(descriptor.ScopeKey, ct).ConfigureAwait(false);
            IWorkspaceSession workspaceSession = new SocketWorkspaceSession(
                descriptor,
                session,
                _loc,
                _time,
                localStore: localStore);
            session = null;
            localStore = null;
            return new PasswordSignInOutcome(true, IdentityAuthFailure.None, workspaceSession, auth.MustChangePassword);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new PasswordSignInOutcome(false, IdentityAuthFailure.InvalidRequest, null);
        }
        finally
        {
            if (session is not null)
            {
                await session.DisposeAsync().ConfigureAwait(false);
            }

            if (localStore is not null)
            {
                await localStore.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private async Task<ILocalWorkspaceStore> OpenLocalStoreAsync(string scopeKey, CancellationToken ct)
    {
        byte[]? key = null;
        try
        {
            if (_scopeKeyStore is not null)
            {
                key = await _scopeKeyStore.GetOrCreateDatabaseKeyAsync(scopeKey, ct).ConfigureAwait(false);
            }

            return await SqliteLocalWorkspaceStore.OpenAsync(scopeKey, databaseKey: key, ct: ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A corrupt or locked cache file must never block sign-in.
            return new InMemoryLocalWorkspaceStore(scopeKey);
        }
        finally
        {
            if (key is not null)
            {
                System.Security.Cryptography.CryptographicOperations.ZeroMemory(key);
            }
        }
    }

    private static ClientPlatform ResolveClientPlatform()
        => OperatingSystem.IsWindows() ? ClientPlatform.Windows
            : OperatingSystem.IsMacOS() ? ClientPlatform.MacOs
            : OperatingSystem.IsAndroid() ? ClientPlatform.Android
            : OperatingSystem.IsIOS() ? ClientPlatform.Ios
            : ClientPlatform.Unknown;
}

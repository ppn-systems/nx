// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Common.Server;
using Nx.Contracts.Identity.Sessions;
using Nx.Shell.Platform;
using Nx.Shell.Platform.Protection;
using Nx.Shell.Platform.Vault;
using Nx.Shell.Services.Session;
using Nx.Socket.Connection;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Sessions;
using Nx.Socket.Sessions.Abstractions;
using Nx.Socket.Sessions.Protection;
using Nx.Socket.Trust;
using Nx.UI.Core.Localization;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.SignIn.Abstractions;
using Nx.UI.Core.Storage.Abstractions;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Storage.LocalStore.ScopeKeys;
using Nx.UI.Storage.Trust;

namespace Nx.Shell.Services.Connection;

/// <summary>
/// Production <see cref="IServerConnectionGateway"/> backed by <see cref="ServerProbeClient"/> and <see cref="IKnownHostStore"/>.
/// </summary>
public sealed class ServerConnectionGateway : IServerConnectionGateway, ISessionRestoreGateway, IPrivacyNoticeClientSource
{
    private static readonly TimeSpan s_discardTimeout = TimeSpan.FromSeconds(5);
    private readonly ConcurrentDictionary<string, (IWorkspaceSession Session, SocketPrivacyNoticeClient Client)> _privacyClients = new(StringComparer.Ordinal);
    private readonly IKnownHostStore _knownHosts;
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly IScopeKeyStore? _scopeKeyStore;
    private readonly ISessionTokenVault _vault;
    private readonly ConcurrentDictionary<string, ServerAccountDescriptor> _listed = new(StringComparer.Ordinal);

    private readonly Func<string, string, ISocketSession> _socketFactory;

    // The stores on this device that are open now.
    private readonly ConcurrentDictionary<DiskLocalWorkspaceStore, byte> _openStores = new();

    /// <summary>Initializes a new <see cref="ServerConnectionGateway"/>.</summary>
    public ServerConnectionGateway(
        IKnownHostStore knownHosts,
        TimeProvider? time = null,
        LocalizationService? localization = null,
        IScopeKeyStore? scopeKeyStore = null,
        ISessionTokenVault? sessionVault = null)
        : this(knownHosts, static (url, key) => CreateSocket(url, key), time, localization, scopeKeyStore, sessionVault)
    {
    }

    /// <summary>Initializes a new <see cref="ServerConnectionGateway"/> with an explicit socket factory (test seam).</summary>
    internal ServerConnectionGateway(
        IKnownHostStore knownHosts,
        Func<string, string, ISocketSession> socketFactory,
        TimeProvider? time = null,
        LocalizationService? localization = null,
        IScopeKeyStore? scopeKeyStore = null,
        ISessionTokenVault? sessionVault = null)
    {
        ArgumentNullException.ThrowIfNull(knownHosts);
        ArgumentNullException.ThrowIfNull(socketFactory);
        _knownHosts = knownHosts;
        _socketFactory = socketFactory;
        _loc = localization ?? new LocalizationService();
        _time = time ?? TimeProvider.System;
        _scopeKeyStore = scopeKeyStore;
        _vault = sessionVault ?? new InMemorySessionTokenVault();
        if (knownHosts is JsonFileKnownHostStore file)
        {
            file.ReadConfirmedPins = this.ReadConfirmedPinsAsync;
        }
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
                null),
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
                null),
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

        ISocketSession? session = _socketFactory(server.WebSocketUrl, server.ServerPublicKeyHex);
        SessionLifecycle? lifecycle = null;

        try
        {
            // Only here, in a sign-in by hand, is what a lost key protected set aside.
            Func<CancellationToken, Task>? prepareVault = _vault is FileSessionTokenVault fileVault
                ? token => LostKeyRecovery.RunAsync(fileVault, _scopeKeyStore as FileScopeKeyStore, databaseOpen: !_privacyClients.IsEmpty, token)
                : null;
            lifecycle = new SessionLifecycle(
                new SocketSessionTransport(session),
                _vault,
                new SessionServer(server.ServerPublicKeyHex, server.HostKey, server.WebSocketUrl),
                _time,
                prepareVault: prepareVault);

            SessionSignInResult result = await lifecycle
                .SignInAsync(organizationSlug, email, password, PhoneDeviceNameHost.Name ?? Environment.MachineName, ct)
                .ConfigureAwait(false);

            if (result.Status == SessionSignInStatus.Rejected)
            {
                IdentityAuthFailure failure = result.Failure != IdentityAuthFailure.None
                    ? result.Failure
                    : IdentityAuthFailure.InvalidRequest;
                return new PasswordSignInOutcome(false, failure, null);
            }

            SessionPrincipal? principal = lifecycle.Principal;
            if (result.Status != SessionSignInStatus.SignedIn || principal is null)
            {
                return new PasswordSignInOutcome(
                    false,
                    result.Failure,
                    null,
                    Connection: result.Status == SessionSignInStatus.Unreachable ? ServerProbeStatus.NetworkError
                        : result.Status == SessionSignInStatus.UpdateRequired ? ServerProbeStatus.ProtocolVersionMismatch
                        : result.Status == SessionSignInStatus.ServerKeyChanged ? ServerProbeStatus.HostKeyMismatch
                        : null,
                    ServerBusy: result.Status == SessionSignInStatus.ServerBusy);
            }

            ServerAccountDescriptor descriptor = new()
            {
                ScopeKey = ServerScopeKey.Compute(server.HostKey, principal.OrganizationId, principal.MemberId),
                Server = server,
                OrganizationId = principal.OrganizationId,
                OrganizationName = principal.OrganizationName is { Length: > 0 } name ? name : organizationSlug.Trim(),
                OrganizationLogoObjectId = principal.OrganizationLogoObjectId,
                OrganizationSlug = organizationSlug.Trim(),
                MemberId = principal.MemberId,
                DisplayName = principal.DisplayName,
                Email = email.Trim(),
                EffectivePermissions = new HashSet<string>(principal.EffectivePermissions, StringComparer.OrdinalIgnoreCase),
                IsOrganizationAdmin = principal.IsOrganizationAdmin,
            };

            string scopeKey = descriptor.ScopeKey;
            IWorkspaceSession workspaceSession = new SocketWorkspaceSession(
                descriptor,
                session,
                _loc,
                _time,
                lifecycle: lifecycle,
                mustChangePassword: result.MustChangePassword,
                openLocalData: (share, token) => this.OpenLocalStoreAsync(scopeKey, byHand: true, share, token));
            _privacyClients[descriptor.ScopeKey] = (workspaceSession, new SocketPrivacyNoticeClient(session.Compliance));
            session = null;
            lifecycle = null;
            return new PasswordSignInOutcome(true, IdentityAuthFailure.None, workspaceSession);
        }
        catch (Exception ex) when (ex is not OperationCanceledException
            && (lifecycle?.Principal is not null || ex is not (IOException or UnauthorizedAccessException)))
        {
            return new PasswordSignInOutcome(false, IdentityAuthFailure.InvalidRequest, null);
        }
        finally
        {
            // Still ours here: no workspace opened, so a sign-in the server accepted must not be left behind.
            await this.DiscardSignInAsync(lifecycle).ConfigureAwait(false);
            await DisposeAllAsync(lifecycle, session).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> ListStoredAccountsAsync(CancellationToken ct = default)
    {
        IReadOnlyList<SessionVaultEntry> entries = await _vault.ReadAllAsync(ct).ConfigureAwait(false);

        // Kept so that an account whose restore fails can still be named.
        foreach (SessionVaultEntry entry in entries)
        {
            _listed[ScopeKeyOf(entry)] = DescriptorOf(entry, new PinnedServerEndpoint
            {
                HostKey = entry.HostKey,
                WebSocketUrl = entry.WebSocketUrl,
                ServerPublicKeyHex = entry.Key.ServerPublicKeyHex,
            });
        }

        return [.. entries.Select(ScopeKeyOf).Distinct(StringComparer.Ordinal)];
    }

    /// <inheritdoc />
    public async Task<AccountRestore> RestoreAccountAsync(string scopeKey, CancellationToken ct = default)
    {
        SessionVaultEntry? entry;
        try
        {
            IReadOnlyList<SessionVaultEntry> entries = await _vault.ReadAllAsync(ct).ConfigureAwait(false);
            entry = entries.FirstOrDefault(entry => string.Equals(ScopeKeyOf(entry), scopeKey, StringComparison.Ordinal));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new AccountRestore(AccountRestoreStatus.Fault, Account: _listed.GetValueOrDefault(scopeKey));
        }

        return await this.RestoreAsync(entry, _vault, isForSignOut: false, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<AccountRestore> TakeStoredAccountAsync(string scopeKey, CancellationToken ct = default)
    {
        SessionVaultEntry? entry;
        try
        {
            IReadOnlyList<SessionVaultEntry> entries = await _vault.ReadAllAsync(ct).ConfigureAwait(false);
            SessionVaultEntry[] taken = [.. entries.Where(entry => string.Equals(ScopeKeyOf(entry), scopeKey, StringComparison.Ordinal))];
            foreach (SessionVaultEntry stored in taken)
            {
                await _vault.DeleteAsync(stored.Key, ct).ConfigureAwait(false);
            }

            entry = taken.FirstOrDefault();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new AccountRestore(AccountRestoreStatus.Fault);
        }

        if (entry is null)
        {
            return new AccountRestore(AccountRestoreStatus.NoStoredSignIn);
        }

        // Held in memory only, so that no rotated token comes back to the device.
        InMemorySessionTokenVault memory = new();
        await memory.WriteAsync(entry, ct).ConfigureAwait(false);
        AccountRestore restored = await this.RestoreAsync(entry, memory, isForSignOut: true, ct).ConfigureAwait(false);

        // The token is gone from the device whatever came of the session.
        return restored.Session is null ? new AccountRestore(AccountRestoreStatus.NoStoredSignIn) : restored;
    }

    /// <inheritdoc />
    public TimeSpan PauseBeforeRetry(int attempt) => ReconnectBackoff.DelayFor(attempt, Random.Shared.NextDouble());

    /// <inheritdoc />
    public async Task<IWorkspaceSession?> RestoreSessionAsync(Guid organizationId, CancellationToken ct = default)
    {
        SessionVaultEntry? entry = await _vault.ReadMostRecentOfOrganizationAsync(organizationId, ct).ConfigureAwait(false);
        return (await this.RestoreAsync(entry, _vault, isForSignOut: false, ct).ConfigureAwait(false)).Session;
    }

    private static ServerAccountDescriptor DescriptorOf(SessionVaultEntry entry, PinnedServerEndpoint server)
        => new()
        {
            ScopeKey = ScopeKeyOf(entry),
            Server = server,
            OrganizationId = entry.OrganizationId,
            OrganizationName = entry.OrganizationName is { Length: > 0 } stored ? stored : entry.Key.OrganizationSlug,
            OrganizationLogoObjectId = entry.OrganizationLogoObjectId,
            OrganizationSlug = entry.Key.OrganizationSlug,
            MemberId = entry.Key.MemberId,
            DisplayName = entry.DisplayName,
            Email = entry.Email,

            // Empty permissions and IsOrganizationAdmin = false (default) = fail closed until the first successful authentication.
            EffectivePermissions = new HashSet<string>(StringComparer.OrdinalIgnoreCase),
        };

    [SuppressMessage(
        "Reliability",
        "CA2000:Dispose objects before losing scope",
        Justification = "Ownership of SocketSession, SessionLifecycle and the local store transfers to the returned SocketWorkspaceSession; disposed in finally on failure.")]
    private async Task<AccountRestore> RestoreAsync(SessionVaultEntry? entry, ISessionTokenVault vault, bool isForSignOut, CancellationToken ct)
    {
        if (entry is null)
        {
            return new AccountRestore(AccountRestoreStatus.NoStoredSignIn);
        }

        ServerAccountDescriptor? known = _listed.GetValueOrDefault(ScopeKeyOf(entry));
        ISocketSession? session = null;
        SessionLifecycle? lifecycle = null;
        try
        {
            KnownHostRecord? pinned = await _knownHosts.GetAsync(entry.HostKey, ct).ConfigureAwait(false);
            if (pinned is null
                || !string.Equals(pinned.PublicKeyHex, entry.Key.ServerPublicKeyHex, StringComparison.OrdinalIgnoreCase))
            {
                // Never connect to a host that is not pinned with the same key.
                await vault.DeleteAsync(entry.Key, ct).ConfigureAwait(false);
                return new AccountRestore(AccountRestoreStatus.NoStoredSignIn);
            }

            PinnedServerEndpoint server = new()
            {
                HostKey = pinned.HostKey,
                WebSocketUrl = pinned.WebSocketUrl,
                ServerPublicKeyHex = pinned.PublicKeyHex,
            };

            ServerAccountDescriptor descriptor = DescriptorOf(entry, server);
            known = descriptor;

            session = _socketFactory(server.WebSocketUrl, server.ServerPublicKeyHex);
            string scope = descriptor.ScopeKey;
            lifecycle = new SessionLifecycle(
                new SocketSessionTransport(session),
                vault,
                new SessionServer(server.ServerPublicKeyHex, server.HostKey, server.WebSocketUrl),
                _time);

            SocketWorkspaceSession workspaceSession = new(
                descriptor,
                session,
                _loc,
                _time,
                lifecycle: lifecycle,
                mustChangePassword: entry.MustChangePassword,
                openLocalData: (share, token) => this.OpenLocalStoreAsync(scope, byHand: false, share, token));
            bool isOnlySession = isForSignOut || _privacyClients.TryAdd(descriptor.ScopeKey, (workspaceSession, new SocketPrivacyNoticeClient(session.Compliance)));
            SessionLifecycle started = lifecycle;
            session = null;
            lifecycle = null;

            // An account that already has a live session keeps it: a second one would resume with the same stored token.
            if (!isOnlySession)
            {
                await workspaceSession.DisposeAsync().ConfigureAwait(false);
                return new AccountRestore(AccountRestoreStatus.Fault, Account: descriptor);
            }

            // Resume only after the workspace session is subscribed to the lifecycle events; no network call is awaited here.
            started.Resume(entry);
            return new AccountRestore(AccountRestoreStatus.Restored, workspaceSession);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The vault entry is kept: a failure here must not sign the user out.
            return new AccountRestore(AccountRestoreStatus.Fault, Account: known);
        }
        finally
        {
            await DisposeAllAsync(lifecycle, session).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public IPrivacyNoticeClient? Find(string scopeKey)
        => scopeKey is not null && _privacyClients.TryGetValue(scopeKey, out (IWorkspaceSession Session, SocketPrivacyNoticeClient Client) entry) ? entry.Client : null;

    /// <inheritdoc />
    public void Release(IWorkspaceSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        string scopeKey = session.Account.ScopeKey;
        if (_privacyClients.TryGetValue(scopeKey, out (IWorkspaceSession Session, SocketPrivacyNoticeClient Client) entry)
            && ReferenceEquals(entry.Session, session))
        {
            _ = _privacyClients.TryRemove(new KeyValuePair<string, (IWorkspaceSession Session, SocketPrivacyNoticeClient Client)>(scopeKey, entry));
        }
    }

    private static string ScopeKeyOf(SessionVaultEntry entry)
        => ServerScopeKey.Compute(entry.HostKey, entry.OrganizationId, entry.Key.MemberId);

    // Removes the stored token and ends the server session. Does nothing when the lifecycle never signed in.
    private async Task DiscardSignInAsync(SessionLifecycle? lifecycle)
    {
        if (lifecycle is null)
        {
            return;
        }

        using CancellationTokenSource timeout = new(s_discardTimeout, _time);
        try
        {
            await lifecycle.SignOutAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The token is already removed; the server did not answer in time.
        }
    }

    private static SocketSession CreateSocket(string webSocketUrl, string serverPublicKeyHex)
        => new(new SocketSessionOptions
        {
            WebSocketUri = new Uri(webSocketUrl),
            ServerPublicKeyHex = serverPublicKeyHex,
            AllowTofuProbe = false,
            Platform = ResolveClientPlatform(),
            Build = ClientBuildInfo.Version,
        });

    private static async ValueTask DisposeAllAsync(SessionLifecycle? lifecycle, ISocketSession? session)
    {
        if (lifecycle is not null)
        {
            await lifecycle.DisposeAsync().ConfigureAwait(false);
        }

        if (session is not null)
        {
            await session.DisposeAsync().ConfigureAwait(false);
        }
    }

    // The pins of the stored accounts: the address and the key the member confirmed when signing in.
    private async Task<IReadOnlyList<KnownHostRecord>> ReadConfirmedPinsAsync(CancellationToken ct)
    {
        IReadOnlyList<SessionVaultEntry> entries;
        try
        {
            entries = await _vault.ReadAllAsync(ct).ConfigureAwait(false);
        }
        catch (SessionVaultUnavailableException ex) when (ex.InnerException is SecretKeyLostException)
        {
            // Those entries can never be read again: each server is confirmed again.
            return [];
        }

        return
        [
            .. entries
                .DistinctBy(static entry => entry.HostKey, StringComparer.OrdinalIgnoreCase)
                .Select(entry => new KnownHostRecord(entry.HostKey, entry.WebSocketUrl, entry.Key.ServerPublicKeyHex, _time.GetUtcNow())),
        ];
    }

    // Only ever with the server's value: without it the key file gives nothing and no new key is made.
    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The store transfers to the session that opened it.")]
    private async Task<OpenedLocalData> OpenLocalStoreAsync(string scopeKey, bool byHand, byte[] share, CancellationToken ct)
    {
        byte[]? key = null;
        IDisposable? lease = null;
        try
        {
            FileScopeKeyStore? files = _scopeKeyStore as FileScopeKeyStore;
            lease = files?.Unlock(scopeKey, share);
            if (byHand && files is not null)
            {
                await files.SetAsideUnreadableAsync(scopeKey, ct).ConfigureAwait(false);
            }

            if (_scopeKeyStore is not null)
            {
                key = await _scopeKeyStore.GetOrCreateDatabaseKeyAsync(scopeKey, ct).ConfigureAwait(false);
            }

            DiskLocalWorkspaceStore store = await DiskLocalWorkspaceStore
                .OpenAsync(scopeKey, files?.GetStoreDirectory(scopeKey), databaseKey: key, mediaDirectory: files?.GetMediaDirectory(scopeKey), ct: ct)
                .ConfigureAwait(false);
            this.Follow(store);
            return new OpenedLocalData(store, lease);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A corrupt or locked cache file must never block sign-in.
            return new OpenedLocalData(DiskLocalWorkspaceStore.OpenInMemory(scopeKey), lease);
        }
        catch
        {
            lease?.Dispose();
            throw;
        }
        finally
        {
            if (key is not null)
            {
                System.Security.Cryptography.CryptographicOperations.ZeroMemory(key);
            }
        }
    }

    private void Follow(DiskLocalWorkspaceStore store)
    {
        _openStores[store] = 0;
        _ = store.Closed.ContinueWith(
            _ => _openStores.TryRemove(store, out byte _),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    /// <summary>
    /// The app leaves the front or ends: each open store folds its log in when a removal waits or much was written. A
    /// store tries a failed checkpoint again by itself, so the task does not fail.
    /// </summary>
    public Task CheckpointOpenStoresAsync()
        => Task.WhenAll(_openStores.Keys.Select(static store => store.CheckpointWhenLeftAsync()));

    private static ClientPlatform ResolveClientPlatform()
        => OperatingSystem.IsWindows() ? ClientPlatform.Windows
            : OperatingSystem.IsMacOS() ? ClientPlatform.MacOs
            : OperatingSystem.IsAndroid() ? ClientPlatform.Android
            : OperatingSystem.IsIOS() ? ClientPlatform.Ios
            : ClientPlatform.Unknown;
}

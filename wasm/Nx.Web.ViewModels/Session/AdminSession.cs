// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nx.Web.ViewModels.Abstractions;
using Nx.Web.ViewModels.Configuration;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;
using Nx.Socket.Session;

namespace Nx.Web.ViewModels.Session;

/// <summary>
/// Signed-in administrator session: sign-in, persistent restore on the next visit, cross-tab sign-out,
/// reconnect with backoff and the administration access gate.
/// </summary>
/// <remarks>
/// The only persisted data is the <see cref="VaultEntry"/>. The token rotates on every restore, so the whole
/// read-vault, authenticate, write-vault sequence runs inside one cross-tab lock and always re-reads the vault first.
/// The vault is cleared only when the server answered and rejected the token, never on a network failure.
/// </remarks>
public sealed class AdminSession : IAsyncDisposable
{
    /// <summary>Name of the cross-tab lock guarding token rotation.</summary>
    public const string LockName = "nx-admin-session";

    private const string DeviceName = "Web admin";

    private static readonly TimeSpan[] s_backoff = [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5)];
    private static readonly TimeSpan s_steadyBackoff = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan s_monitorInterval = TimeSpan.FromSeconds(3);

    private readonly ServerOptions _options;
    private readonly string _pageHost;
    private readonly ISocketSessionFactory _factory;
    private readonly ISessionVault _vault;
    private readonly ICrossTabLock _lock;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _restoreGate = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();
    private readonly List<IDisposable> _subscriptions = [];

    private ISocketSession? _session;
    private IDisposable? _vaultSubscription;
    private Task? _loop;
    private Guid _deviceSessionId;
    private bool _disposed;
    private VaultEntry? _unsaved;

    /// <summary>Initializes a new <see cref="AdminSession"/>.</summary>
    /// <param name="options">Server configuration.</param>
    /// <param name="pageHost">Host name the page is served from (decides whether <c>ws://</c> is acceptable).</param>
    /// <param name="factory">Creates socket sessions.</param>
    /// <param name="vault">Browser storage for the session entry.</param>
    /// <param name="crossTabLock">Cross-tab lock.</param>
    /// <param name="time">Time source for backoff delays.</param>
    public AdminSession(
        ServerOptions options,
        string pageHost,
        ISocketSessionFactory factory,
        ISessionVault vault,
        ICrossTabLock crossTabLock,
        TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(vault);
        ArgumentNullException.ThrowIfNull(crossTabLock);
        ArgumentNullException.ThrowIfNull(time);

        _options = options;
        _pageHost = pageHost ?? string.Empty;
        _factory = factory;
        _vault = vault;
        _lock = crossTabLock;
        _time = time;
        this.ConfigStatus = options.Validate(_pageHost);
    }

    /// <summary>Raised after any observable state change.</summary>
    public event Action? Changed;

    /// <summary>Raised when the server requires a different wire protocol version (a newer portal build exists).</summary>
    public event Action? UpdateRequired;

    /// <summary>Gets the configuration validation result.</summary>
    public ServerConfigStatus ConfigStatus { get; }

    /// <summary>Gets the routing state.</summary>
    public AdminState State { get; private set; } = AdminState.Starting;

    /// <summary>Gets a value indicating whether the connection is currently lost (the "Mất kết nối" banner).</summary>
    public bool IsOffline { get; private set; }

    /// <summary>
    /// Gets a value indicating whether the current session cannot be restored after the tab is closed because
    /// browser storage refused the token. The session itself stays signed in on the in-memory token.
    /// </summary>
    public bool SessionNotSaved { get; private set; }

    /// <summary>Gets a value indicating whether the last sign-out happened because the account lacks administration rights.</summary>
    public bool NoAdminAccess { get; private set; }

    /// <summary>Gets the privacy-notice version the member is asked to acknowledge (valid in <see cref="AdminState.PrivacyNoticeRequired"/>).</summary>
    public int PrivacyNoticeVersion { get; private set; }

    /// <summary>Gets the configured organization slug (empty when the form asks for it).</summary>
    public string ConfiguredOrganizationSlug => _options.OrganizationSlug;

    /// <summary>Gets the signed-in organization slug.</summary>
    public string OrganizationSlug { get; private set; } = string.Empty;

    /// <summary>Gets the signed-in display name.</summary>
    public string DisplayName { get; private set; } = string.Empty;

    /// <summary>Gets the signed-in member id.</summary>
    public Guid MemberId { get; private set; }

    /// <summary>Gets the in-memory effective permissions.</summary>
    public PermissionSet Permissions { get; private set; } = PermissionSet.Empty;

    /// <summary>Gets the identity client of the live connection, or null when not connected.</summary>
    public IIdentitySocketClient? Client => _session;

    /// <summary>Gets the omnichannel client of the live connection, or null when not connected.</summary>
    public IOmnichannelSocketClient? Omnichannel => _session;

    /// <summary>Returns whether the signed-in member holds <paramref name="node"/>.</summary>
    public bool Can(string node) => this.Permissions.Has(node);

    /// <summary>Reads the vault and tries to restore the previous session; shows sign-in when there is none.</summary>
    public async Task StartAsync(CancellationToken ct = default)
    {
        if (this.ConfigStatus == ServerConfigStatus.Unavailable)
        {
            // Offline: the configuration is unknown, so nothing can connect. The shell shows the offline state
            // and the page reloads itself once the configuration can be downloaded again.
            this.State = AdminState.Starting;
            this.IsOffline = true;
            this.RaiseChanged();
            return;
        }

        if (this.ConfigStatus != ServerConfigStatus.Valid)
        {
            this.State = AdminState.ConfigurationError;
            this.RaiseChanged();
            return;
        }

        _vaultSubscription = _vault.SubscribeChanges(this.OnVaultChanged);

        VaultEntry? entry = await _vault.ReadAsync().ConfigureAwait(false);
        if (entry is null)
        {
            this.State = AdminState.SignedOut;
            this.RaiseChanged();
            return;
        }

        RestoreOutcome outcome = await this.AttemptRestoreAsync(ct).ConfigureAwait(false);
        if (outcome == RestoreOutcome.Restored)
        {
            this.EnsureLoop(initialDelay: false);
        }
        else if (outcome == RestoreOutcome.Unreachable)
        {
            this.IsOffline = true;
            this.RaiseChanged();
            this.EnsureLoop(initialDelay: true);
        }
        else
        {
            // Rejected or the entry vanished: the vault is already cleared by the attempt.
            this.LocalSignOut();
        }
    }

    /// <summary>Signs in with email and password. The password is never stored.</summary>
    public async Task<SignInResult> SignInAsync(
        string organizationSlug,
        string email,
        string password,
        bool remember,
        CancellationToken ct = default)
    {
        this.NoAdminAccess = false;
        (ISocketSession? session, SignInProblem problem) = await this.ConnectAsync(ct).ConfigureAwait(false);
        if (session is null)
        {
            return new SignInResult(problem);
        }

        SignInWithPasswordOutcome outcome;
        try
        {
            Guid deviceId = await _vault.GetOrCreateDeviceIdAsync().ConfigureAwait(false);
            outcome = await session
                .SignInWithPasswordAsync(organizationSlug, email, password, deviceId, DeviceName, ct)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            await session.DisposeAsync().ConfigureAwait(false);
            throw;
        }
        catch (Exception ex) when (IsTransportFailure(ex))
        {
            await session.DisposeAsync().ConfigureAwait(false);
            return new SignInResult(SignInProblem.Unreachable);
        }

        if (outcome.Status != OpStatus.Ok)
        {
            await session.DisposeAsync().ConfigureAwait(false);
            return IsTransient(outcome.Status)
                ? new SignInResult(SignInProblem.ServerBusy)
                : new SignInResult(SignInProblem.Rejected, outcome.Failure);
        }

        PermissionSet permissions = new(outcome.EffectivePermissions);
        if (!permissions.HasAdminAccess())
        {
            await this.RevokeQuietlyAsync(session, outcome.MemberId, outcome.DeviceSessionId, ct).ConfigureAwait(false);
            await session.DisposeAsync().ConfigureAwait(false);
            await _vault.ClearAsync().ConfigureAwait(false);
            this.NoAdminAccess = true;
            this.RaiseChanged();
            return new SignInResult(SignInProblem.NoAdminAccess);
        }

        this.Adopt(session, outcome.MemberId, outcome.DeviceSessionId, outcome.DisplayName, organizationSlug, permissions);

        if (outcome.MustChangePassword)
        {
            // Nothing is persisted until the temporary password is replaced.
            _pendingRemember = remember;
            _pendingToken = outcome.SessionToken;
            _pendingStored = false;
            this.State = AdminState.MustChangePassword;
            this.RaiseChanged();
            return new SignInResult(SignInProblem.None);
        }

        _pendingRemember = remember;
        _pendingToken = outcome.SessionToken;
        _pendingStored = false;
        if (!await this.CompleteSignInAsync(ct).ConfigureAwait(false))
        {
            // The notice status could not be read: stay out of SignedIn and drop the freshly created device session.
            await this.RevokeQuietlyAsync(session, outcome.MemberId, outcome.DeviceSessionId, ct).ConfigureAwait(false);
            _pendingToken = string.Empty;
            this.LocalSignOut();
            return new SignInResult(SignInProblem.Unreachable);
        }

        return new SignInResult(SignInProblem.None);
    }

    /// <summary>
    /// Finishes a sign-in whose password step is done: shows the notice gate when the current privacy notice is not
    /// acknowledged, otherwise stores the token and enters <see cref="AdminState.SignedIn"/>.
    /// </summary>
    /// <returns><see langword="false"/> when the notice status could not be read; nothing was changed then.</returns>
    private async Task<bool> CompleteSignInAsync(CancellationToken ct)
    {
        ISocketSession? session = _session;
        PrivacyNoticeStatusSnapshot? notice = session is null ? null : await ReadNoticeAsync(session, ct).ConfigureAwait(false);
        if (notice is null)
        {
            return false;
        }

        if (notice.NeedsAcknowledgement)
        {
            // Nothing is persisted and no poll loop runs until the notice is acknowledged.
            this.PrivacyNoticeVersion = notice.CurrentVersion;
            this.State = AdminState.PrivacyNoticeRequired;
            this.RaiseChanged();
            return true;
        }

        await this.EnterSignedInAsync().ConfigureAwait(false);
        return true;
    }

    private async Task EnterSignedInAsync()
    {
        if (!_pendingStored)
        {
            await this.StoreAsync(_pendingToken, _pendingRemember).ConfigureAwait(false);
        }

        _pendingToken = string.Empty;
        _pendingStored = false;
        this.State = AdminState.SignedIn;
        this.IsOffline = false;
        this.RaiseChanged();
        this.EnsureLoop(initialDelay: false);
    }

    private static async Task<PrivacyNoticeStatusSnapshot?> ReadNoticeAsync(ISocketSession session, CancellationToken ct)
    {
        try
        {
            return await session.GetPrivacyNoticeStatusAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (IsTransportFailure(ex))
        {
            return null;
        }
    }

    /// <summary>Records that the member accepted the displayed privacy notice; on success completes the sign-in.</summary>
    public async Task<OpStatus> AcknowledgePrivacyNoticeAsync(CancellationToken ct = default)
    {
        ISocketSession? session = _session;
        if (session is null || this.State != AdminState.PrivacyNoticeRequired)
        {
            return OpStatus.Unavailable;
        }

        OpStatus status;
        try
        {
            status = await session.AcknowledgePrivacyNoticeAsync(this.PrivacyNoticeVersion, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (IsTransportFailure(ex))
        {
            return OpStatus.Unavailable;
        }

        if (status == OpStatus.Ok)
        {
            await this.EnterSignedInAsync().ConfigureAwait(false);
        }

        return status;
    }

    /// <summary>Changes the caller's own password; when the sign-in required it, completes the sign-in.</summary>
    public async Task<OpStatus> ChangePasswordAsync(string currentPassword, string newPassword, CancellationToken ct = default)
    {
        ISocketSession? session = _session;
        if (session is null)
        {
            return OpStatus.Unavailable;
        }

        OpStatus status;
        try
        {
            status = await session.ChangeOwnPasswordAsync(currentPassword, newPassword, false, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (IsTransportFailure(ex))
        {
            return OpStatus.Unavailable;
        }

        if (status == OpStatus.Ok && this.State == AdminState.MustChangePassword)
        {
            if (!await this.CompleteSignInAsync(ct).ConfigureAwait(false))
            {
                // The password is already changed but the notice status is unreadable: sign in again with the new one.
                await this.RevokeQuietlyAsync(session, this.MemberId, _deviceSessionId, ct).ConfigureAwait(false);
                _pendingToken = string.Empty;
                this.LocalSignOut();
            }
        }

        return status;
    }

    /// <summary>Revokes this device session (signing out every tab) and clears the vault.</summary>
    public async Task SignOutAsync(CancellationToken ct = default)
    {
        ISocketSession? session = _session;
        if (session is not null && this.State is AdminState.SignedIn or AdminState.MustChangePassword or AdminState.PrivacyNoticeRequired)
        {
            await this.RevokeQuietlyAsync(session, this.MemberId, _deviceSessionId, ct).ConfigureAwait(false);
        }

        await _vault.ClearAsync().ConfigureAwait(false);
        this.LocalSignOut();
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await _lifetime.CancelAsync().ConfigureAwait(false);
        _vaultSubscription?.Dispose();
        this.ReleaseSession();
        if (_loop is not null)
        {
            try
            {
                await _loop.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected: the loop observes the lifetime token.
            }
        }

        _lifetime.Dispose();
        _restoreGate.Dispose();
    }

    private string _pendingToken = string.Empty;
    private bool _pendingRemember = true;
    private bool _pendingStored;

    private async Task<RestoreOutcome> AttemptRestoreAsync(CancellationToken ct)
    {
        await _restoreGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            (RestoreOutcome outcome, ISocketSession? session, SessionAuthOutcome auth, string slug) = await _lock
                .RunExclusiveAsync(LockName, () => this.RestoreLockedAsync(ct), ct)
                .ConfigureAwait(false);

            if (outcome != RestoreOutcome.Restored || session is null)
            {
                return outcome;
            }

            return await this.AdoptRestoredAsync(session, auth, slug, ct).ConfigureAwait(false);
        }
        finally
        {
            _ = _restoreGate.Release();
        }
    }

    // Runs while the cross-tab lock is held: re-read the vault, authenticate, write the rotated token.
    private async Task<(RestoreOutcome, ISocketSession?, SessionAuthOutcome, string)> RestoreLockedAsync(CancellationToken ct)
    {
        // After a refused write the newest token lives only in memory; the stored one is retired and never presented.
        VaultEntry? entry = _unsaved ?? await _vault.ReadAsync().ConfigureAwait(false);
        if (entry is null)
        {
            return (RestoreOutcome.NoEntry, null, default, string.Empty);
        }

        (ISocketSession? session, _) = await this.ConnectAsync(ct).ConfigureAwait(false);
        if (session is null)
        {
            return (RestoreOutcome.Unreachable, null, default, string.Empty);
        }

        SessionAuthOutcome auth;
        try
        {
            Guid deviceId = await _vault.GetOrCreateDeviceIdAsync().ConfigureAwait(false);
            auth = await session.AuthenticateSessionAsync(entry.Token, deviceId, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            await session.DisposeAsync().ConfigureAwait(false);
            throw;
        }
        catch (Exception ex) when (IsTransportFailure(ex))
        {
            await session.DisposeAsync().ConfigureAwait(false);
            return (RestoreOutcome.Unreachable, null, default, string.Empty);
        }

        if (auth.Status == OpStatus.Ok)
        {
            _ = await this.PersistAsync(entry with
            {
                // The rotation-overlap branch answers OK with an empty token: keep the stored one then.
                Token = string.IsNullOrEmpty(auth.RotatedSessionToken) ? entry.Token : auth.RotatedSessionToken,
                MemberId = auth.MemberId.ToString(),
                DisplayName = auth.DisplayName,
            }).ConfigureAwait(false);
            return (RestoreOutcome.Restored, session, auth, entry.OrganizationSlug);
        }

        await session.DisposeAsync().ConfigureAwait(false);
        if (IsTransient(auth.Status))
        {
            return (RestoreOutcome.Unreachable, null, default, string.Empty);
        }

        // The server answered and rejected the token: the only case that clears the vault.
        await _vault.ClearAsync().ConfigureAwait(false);
        this.ClearUnsaved();
        return (RestoreOutcome.Rejected, null, default, string.Empty);
    }

    private async Task<RestoreOutcome> AdoptRestoredAsync(
        ISocketSession session,
        SessionAuthOutcome auth,
        string slug,
        CancellationToken ct)
    {
        // The resume reply carries the effective permission set, exactly as sign-in does.
        PermissionSet permissions = new(auth.EffectivePermissions ?? []);

        if (!permissions.HasAdminAccess())
        {
            await this.RevokeQuietlyAsync(session, auth.MemberId, auth.DeviceSessionId, ct).ConfigureAwait(false);
            await session.DisposeAsync().ConfigureAwait(false);
            await _vault.ClearAsync().ConfigureAwait(false);
            this.ClearUnsaved();
            this.NoAdminAccess = true;
            return RestoreOutcome.Rejected;
        }

        PrivacyNoticeStatusSnapshot? notice = await ReadNoticeAsync(session, ct).ConfigureAwait(false);
        if (notice is null)
        {
            // Treated like any other transport failure: keep the stored session and retry with backoff.
            await session.DisposeAsync().ConfigureAwait(false);
            return RestoreOutcome.Unreachable;
        }

        this.Adopt(session, auth.MemberId, auth.DeviceSessionId, auth.DisplayName, slug, permissions);
        if (notice.NeedsAcknowledgement)
        {
            // The restored token is already stored (rotated by the restore itself); acknowledging only unlocks the UI.
            _pendingToken = string.Empty;
            _pendingStored = true;
            this.PrivacyNoticeVersion = notice.CurrentVersion;
            this.State = AdminState.PrivacyNoticeRequired;
            this.RaiseChanged();
            return RestoreOutcome.Restored;
        }

        this.State = AdminState.SignedIn;
        this.IsOffline = false;
        this.RaiseChanged();
        return RestoreOutcome.Restored;
    }

    private async Task<(ISocketSession? Session, SignInProblem Problem)> ConnectAsync(CancellationToken ct)
    {
        ISocketSession session = _factory.Create();
        try
        {
            WireHelloOutcome hello = await session.ConnectAndNegotiateAsync(ct).ConfigureAwait(false);
            if (hello.IsOk)
            {
                return (session, SignInProblem.None);
            }

            await session.DisposeAsync().ConfigureAwait(false);
            if (hello.Status == WireHelloStatus.VersionMismatch)
            {
                UpdateRequired?.Invoke();
                return (null, SignInProblem.UpdateRequired);
            }

            return (null, SignInProblem.Unreachable);
        }
        catch (OperationCanceledException)
        {
            await session.DisposeAsync().ConfigureAwait(false);
            throw;
        }
        catch (Exception ex) when (IsTransportFailure(ex))
        {
            await session.DisposeAsync().ConfigureAwait(false);
            return (null, SignInProblem.Unreachable);
        }
    }

    private void Adopt(
        ISocketSession session,
        Guid memberId,
        Guid deviceSessionId,
        string displayName,
        string slug,
        PermissionSet permissions)
    {
        this.ReleaseSession();
        _session = session;
        _deviceSessionId = deviceSessionId;
        this.MemberId = memberId;
        this.DisplayName = displayName;
        this.OrganizationSlug = slug;
        this.Permissions = permissions;
        this.NoAdminAccess = false;
        _subscriptions.Add(session.SubscribeSessionRevoked(this.OnSessionRevoked));
        _subscriptions.Add(session.SubscribeMemberPermissionsChanged(this.OnPermissionsChanged));
    }

    private void ReleaseSession()
    {
        for (int i = 0; i < _subscriptions.Count; i++)
        {
            _subscriptions[i].Dispose();
        }

        _subscriptions.Clear();
        ISocketSession? old = _session;
        _session = null;
        if (old is not null)
        {
            _ = old.DisposeAsync().AsTask().ContinueWith(
                static _ => { },
                CancellationToken.None,
                TaskContinuationOptions.None,
                TaskScheduler.Default);
        }
    }

    private async Task StoreAsync(string token, bool remember)
    {
        VaultEntry entry = new(token, this.OrganizationSlug, this.MemberId.ToString(), this.DisplayName, remember);
        _ = await _lock.RunExclusiveAsync(LockName, async () =>
        {
            _ = await this.PersistAsync(entry).ConfigureAwait(false);
            return true;
        }).ConfigureAwait(false);
    }

    // Writes the entry; when storage refuses it the retired stored token is cleared (it must never be presented
    // again) and the newest token is kept in memory, flagging the "not saved" notice.
    private async Task<bool> PersistAsync(VaultEntry entry)
    {
        if (await _vault.WriteAsync(entry).ConfigureAwait(false))
        {
            bool changed = this.SessionNotSaved;
            _unsaved = null;
            this.SessionNotSaved = false;
            if (changed)
            {
                this.RaiseChanged();
            }

            return true;
        }

        _unsaved = entry;
        this.SessionNotSaved = true;
        await _vault.ClearAsync().ConfigureAwait(false);
        this.RaiseChanged();
        return false;
    }

    private void ClearUnsaved()
    {
        _unsaved = null;
        this.SessionNotSaved = false;
    }

    private void OnSessionRevoked(SessionRevokeReason reason)
    {
        _ = reason;
        _ = this.RunTrackedAsync(async () =>
        {
            await _vault.ClearAsync().ConfigureAwait(false);
            this.LocalSignOut();
        });
    }

    private void OnPermissionsChanged(string[] nodes)
    {
        this.Permissions = new PermissionSet(nodes);
        this.RaiseChanged();
    }

    private void OnVaultChanged(bool entryRemoved)
    {
        if (!entryRemoved || this.State == AdminState.SignedOut)
        {
            // A changed entry is read under the lock on the next reconnect; nothing is remembered here.
            return;
        }

        // Another tab signed out: leave without calling the server.
        this.LocalSignOut();
    }

    private void LocalSignOut()
    {
        this.ReleaseSession();
        this.ClearUnsaved();
        _pendingStored = false;
        this.Permissions = PermissionSet.Empty;
        this.DisplayName = string.Empty;
        this.MemberId = Guid.Empty;
        this.IsOffline = false;
        this.State = AdminState.SignedOut;
        this.RaiseChanged();
    }

    private void EnsureLoop(bool initialDelay)
    {
        if (_loop is { IsCompleted: false } || _disposed)
        {
            return;
        }

        _loop = this.RunTrackedAsync(() => this.ConnectionLoopAsync(initialDelay, _lifetime.Token));
    }

    private async Task ConnectionLoopAsync(bool initialDelay, CancellationToken ct)
    {
        int attempt = 0;
        bool delayFirst = initialDelay;
        while (!ct.IsCancellationRequested
            && this.State is AdminState.Starting or AdminState.SignedIn or AdminState.MustChangePassword)
        {
            if (delayFirst)
            {
                delayFirst = false;
                await Task.Delay(BackoffFor(attempt++), _time, ct).ConfigureAwait(false);
                continue;
            }

            ISocketSession? session = _session;
            if (session is not null && session.IsNegotiated)
            {
                attempt = 0;
                await Task.Delay(s_monitorInterval, _time, ct).ConfigureAwait(false);
                continue;
            }

            if (this.State == AdminState.MustChangePassword)
            {
                return;
            }

            if (!this.IsOffline)
            {
                this.IsOffline = true;
                this.RaiseChanged();
            }

            RestoreOutcome outcome = await this.AttemptRestoreAsync(ct).ConfigureAwait(false);
            if (outcome == RestoreOutcome.Restored)
            {
                attempt = 0;
                continue;
            }

            if (outcome != RestoreOutcome.Unreachable)
            {
                this.LocalSignOut();
                return;
            }

            await Task.Delay(BackoffFor(attempt++), _time, ct).ConfigureAwait(false);
        }
    }

    private static TimeSpan BackoffFor(int attempt)
        => attempt < s_backoff.Length ? s_backoff[attempt] : s_steadyBackoff;

    private async Task RevokeQuietlyAsync(
        ISocketSession session,
        Guid memberId,
        Guid deviceSessionId,
        CancellationToken ct = default)
    {
        try
        {
            _ = await session.RevokeDeviceSessionAsync(memberId, deviceSessionId, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (IsTransportFailure(ex))
        {
            // Offline sign-out still clears the local vault; the server expires the session on its own.
        }
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Background loop must never surface an unobserved exception; failures only end the loop.")]
    private async Task RunTrackedAsync(Func<Task> work)
    {
        try
        {
            await work().ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
        catch (Exception)
        {
            // Nothing sensitive is logged; the next trigger (visibility, sign-in) restarts the loop.
        }
    }

    private static bool IsTransient(OpStatus status)
        => status is OpStatus.RateLimited or OpStatus.Unavailable or OpStatus.Fault;

    private static bool IsTransportFailure(Exception ex)
        => ex is not (OutOfMemoryException or OperationCanceledException);

    private void RaiseChanged() => Changed?.Invoke();
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Sessions;
using Nx.Socket.Sessions.Abstractions;

namespace Nx.Socket.Sessions;

/// <summary>
/// UI-free session lifecycle: sign-in, restore with token rotation, automatic reconnect with backoff,
/// server-side revocation and explicit sign-out, over one long-lived <see cref="ISessionTransport"/>.
/// Only the vault entry is ever deleted, and only while it holds a token of this session; the password is never kept.
/// </summary>
public sealed class SessionLifecycle : IAsyncDisposable
{
    private enum AttemptKind
    {
        Restored,
        Unreachable,
        Rejected,
        Aborted,
    }

    private readonly ISessionTransport _transport;
    private readonly ISessionTokenVault _vault;
    private readonly SessionServer _server;
    private static readonly TimeSpan s_abandonLimit = TimeSpan.FromSeconds(5);

    private readonly TimeProvider _time;
    private readonly Func<double> _jitter;
    private readonly Func<CancellationToken, Task>? _prepareVault;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Lock _stateLock = new();
    private readonly Lock _loopLock = new();

    // Every token this session has held: the only ones it may remove from the vault. Guarded by _stateLock.
    private readonly HashSet<string> _ownTokens = new(StringComparer.Ordinal);
    private volatile bool _signedOutByMember;

    // This session as the server knows it, and its own latest entry, whatever the vault holds by now.
    private Guid _deviceSessionId;
    private SessionVaultEntry? _current;
    private volatile bool _mustChangePassword;

    // What the server last proved about its identity: set by a failed proof, cleared by a good one. A network failure
    // says nothing about it.
    private volatile bool _serverKeyMismatch;
    private readonly IDisposable _revokedSubscription;

    private volatile SessionState _state = SessionState.SignedOut;
    private SessionState _publishedState = SessionState.SignedOut;
    private volatile SessionPrincipal? _principal;
    private SessionVaultKey? _key;
    private SessionVaultEntry? _pending;
    private CancellationTokenSource? _loopCts;
    private Task _loopTask = Task.CompletedTask;
    private TaskCompletionSource? _signOutSignal;
    private int _ended;
    private volatile bool _disposed;

    // Completed by CheckNow and replaced once the loop has taken it. When it last was is guarded by _stateLock.
    private TaskCompletionSource _checkRequest = NewRequest();
    private (long Stamp, DateTimeOffset Date)? _checkedAt;

    // The times the server showed that it is there: an authentication, or an answered ping.
    private long _proofs;

    /// <summary>Initializes a new <see cref="SessionLifecycle"/>.</summary>
    /// <param name="transport">The long-lived connection to the pinned server.</param>
    /// <param name="vault">Token vault.</param>
    /// <param name="server">The pinned server this session belongs to.</param>
    /// <param name="time">Time source for delays and timestamps.</param>
    /// <param name="jitterSample">Returns a value in [0, 1]; defaults to <see cref="Random.NextDouble"/>.</param>
    /// <param name="prepareVault">
    /// Makes the vault able to take the token of a sign-in by hand. It runs after the server accepted the password and
    /// never for a restore. When it throws, the sign-in fails and the server session is ended.
    /// </param>
    public SessionLifecycle(
        ISessionTransport transport,
        ISessionTokenVault vault,
        SessionServer server,
        TimeProvider time,
        Func<double>? jitterSample = null,
        Func<CancellationToken, Task>? prepareVault = null)
    {
        _prepareVault = prepareVault;
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(vault);
        ArgumentNullException.ThrowIfNull(server);
        ArgumentNullException.ThrowIfNull(time);

        _transport = transport;
        _vault = vault;
        _server = server;
        _time = time;
        _jitter = jitterSample ?? Random.Shared.NextDouble;
        _revokedSubscription = transport.SubscribeRevoked(this.OnRevoked);
    }

    /// <summary>Gets the current state; starts <see cref="SessionState.SignedOut"/>.</summary>
    public SessionState State => _state;

    /// <summary>Gets the authenticated principal, or <see langword="null"/> when signed out.</summary>
    public SessionPrincipal? Principal => _principal;

    /// <summary>
    /// Gets whether the member must change the password: from the sign-in or the stored session, then from each resume
    /// reply, until <see cref="PasswordChangedAsync"/>.
    /// </summary>
    public bool MustChangePassword => _mustChangePassword;

    /// <summary>Raised only when <see cref="State"/> changes.</summary>
    public event Action<SessionState>? StateChanged;

    /// <summary>Raised after every successful sign-in, restore and reconnect.</summary>
    public event Action<SessionPrincipal>? Authenticated;

    /// <summary>Raised at most once, when the server ended the session; never for an explicit sign-out.</summary>
    public event Action<SessionEndReason>? Ended;

    /// <summary>Whether the session is authenticated on a connection that is up now.</summary>
    public bool HasAuthenticatedConnection => _state == SessionState.Connected && _transport.IsConnected;

    /// <summary>
    /// How often the server has shown that it is there, by an authentication or an answered ping. It only grows:
    /// <see cref="HasAuthenticatedConnection"/> may still say that a dead link is up, and a new proof cannot.
    /// </summary>
    public long ConnectionProofs => Interlocked.Read(ref _proofs);

    /// <summary>How long a check waits for the server to answer before the connection counts as dropped.</summary>
    public static readonly TimeSpan CheckLimit = TimeSpan.FromSeconds(3);

    /// <summary>The least time between two checks that <see cref="CheckNow"/> accepts.</summary>
    public static readonly TimeSpan CheckSpacing = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Asks the running loop to look at the connection now: a connected session pings the server and, without an answer
    /// within <see cref="CheckLimit"/>, reconnects at once; a waiting one ends its wait and tries once. An attempt that
    /// is running stays the only one, and the back-off goes on where it was.
    /// </summary>
    /// <returns>
    /// <see langword="false"/> when nothing was asked: signed out, the server's key has changed, or the last check is
    /// less than <see cref="CheckSpacing"/> ago.
    /// </returns>
    public bool CheckNow()
    {
        TaskCompletionSource request;
        lock (_stateLock)
        {
            if (_disposed || _signedOutByMember || _serverKeyMismatch || _state == SessionState.SignedOut)
            {
                return false;
            }

            if (_checkedAt is { } last)
            {
                // The longer of two clocks: one may stand still while the device sleeps, one can be set back.
                TimeSpan running = _time.GetElapsedTime(last.Stamp);
                TimeSpan date = _time.GetUtcNow() - last.Date;
                if ((running > date ? running : date) < CheckSpacing)
                {
                    return false;
                }
            }

            _checkedAt = (_time.GetTimestamp(), _time.GetUtcNow());
            request = _checkRequest;
        }

        _ = request.TrySetResult();
        return true;
    }

    /// <summary>
    /// Asks the server for its half of the key of the data on this device, only while the session is authenticated and
    /// no password change is pending. Never throws for a failure of the connection; nothing of the value is kept here.
    /// </summary>
    public async Task<KeyShareReply> RequestKeyShareAsync(CancellationToken ct = default)
    {
        if (!this.HasAuthenticatedConnection || _mustChangePassword)
        {
            return KeyShareReply.TryAgain;
        }

        try
        {
            KeyShareReply reply = await _transport.GetKeyShareAsync(ct).ConfigureAwait(false);

            // A connection that dropped meanwhile answers as a stranger would be answered: that says nothing of the member.
            return reply.Status == KeyShareStatus.Refused && !this.HasAuthenticatedConnection ? KeyShareReply.TryAgain : reply;
        }
        catch (Exception ex) when (IsUnanswered(ex, ct))
        {
            return KeyShareReply.TryAgain;
        }
    }

    /// <summary>Signs in with a password and, on success, stores the token and starts monitoring the connection.</summary>
    public async Task<SessionSignInResult> SignInAsync(
        string organizationSlug,
        string email,
        string password,
        string deviceName,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(organizationSlug);
        ArgumentNullException.ThrowIfNull(email);
        ArgumentNullException.ThrowIfNull(password);
        ArgumentNullException.ThrowIfNull(deviceName);

        SessionPrincipal? signedIn = null;
        SessionSignInResult result;
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            this.CancelLoop();

            TransportConnectStatus connect;
            try
            {
                connect = await _transport.ConnectAsync(ct).ConfigureAwait(false);
            }
            catch (SessionRefusedException ex)
            {
                return Refused(ex.Status, IdentityAuthFailure.None, false);
            }
            catch (Exception ex) when (IsUnanswered(ex, ct))
            {
                return new SessionSignInResult(SessionSignInStatus.Unreachable, IdentityAuthFailure.None, false);
            }

            if (connect == TransportConnectStatus.VersionMismatch)
            {
                return new SessionSignInResult(SessionSignInStatus.UpdateRequired, IdentityAuthFailure.None, false);
            }

            if (connect == TransportConnectStatus.ServerKeyMismatch)
            {
                return new SessionSignInResult(SessionSignInStatus.ServerKeyChanged, IdentityAuthFailure.None, false);
            }

            if (connect != TransportConnectStatus.Connected)
            {
                return new SessionSignInResult(SessionSignInStatus.Unreachable, IdentityAuthFailure.None, false);
            }

            // Outside the try below: a failure of this device is not a server that did not answer.
            Guid deviceId = await _vault.GetOrCreateDeviceIdAsync(ct).ConfigureAwait(false);

            SessionAuthReply reply;
            try
            {
                reply = await _transport
                    .SignInWithPasswordAsync(organizationSlug, email, password, deviceId, deviceName, ct)
                    .ConfigureAwait(false);
            }
            catch (SessionRefusedException ex)
            {
                return Refused(ex.Status, IdentityAuthFailure.None, false);
            }
            catch (Exception ex) when (IsUnanswered(ex, ct))
            {
                return new SessionSignInResult(SessionSignInStatus.Unreachable, IdentityAuthFailure.None, false);
            }

            if (reply.Status != OpStatus.Ok)
            {
                return Refused(reply.Status, reply.Failure, reply.MustChangePassword);
            }

            if (_prepareVault is not null && !string.IsNullOrEmpty(reply.SessionToken))
            {
                try
                {
                    await _prepareVault(ct).ConfigureAwait(false);
                }
                catch
                {
                    // Whatever stopped it, cancellation too: the session the server just made must not stay.
                    await this.AbandonSignInAsync().ConfigureAwait(false);
                    throw;
                }
            }

            SessionVaultKey key = SessionVaultKey.Create(_server.ServerPublicKeyHex, organizationSlug, reply.MemberId);
            this.BeginSession(reply.SessionToken, reply.DeviceSessionId);
            if (!string.IsNullOrEmpty(reply.SessionToken))
            {
                SessionVaultEntry entry = new(
                    key,
                    _server.HostKey,
                    _server.WebSocketUrl,
                    reply.OrganizationId,
                    reply.DisplayName,
                    email.Trim(),
                    reply.SessionToken,
                    _time.GetUtcNow().ToUnixTimeMilliseconds())
                {
                    DeviceSessionId = reply.DeviceSessionId,
                    OrganizationName = reply.OrganizationName,
                    OrganizationLogoObjectId = reply.OrganizationLogoObjectId,
                    MustChangePassword = reply.MustChangePassword,
                };
                _current = entry;
                SessionVaultEntry? superseded = null;
                try
                {
                    superseded = await _vault.ReadAsync(key, ct).ConfigureAwait(false);
                    await _vault.WriteAsync(entry, ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (IsTransportFailure(ex))
                {
                    // The server already issued the token: stay signed in and persist it on a later retry.
                    _pending = entry;

                    // What this sign-in failed to replace is its to remove, or signing out would leave it behind.
                    if (superseded is not null)
                    {
                        this.OwnToken(superseded.Token);
                    }
                }
            }

            _key = key;
            _mustChangePassword = reply.MustChangePassword;
            signedIn = ToPrincipal(reply);
            _principal = signedIn;
            _state = SessionState.Connected;
            _ = Interlocked.Increment(ref _proofs);
            _ = Interlocked.Exchange(ref _ended, 0);
            this.StartLoop(key);
            result = new SessionSignInResult(SessionSignInStatus.SignedIn, IdentityAuthFailure.None, reply.MustChangePassword);
        }
        finally
        {
            _ = _gate.Release();
        }

        this.PublishState();
        this.Authenticated?.Invoke(signedIn);
        return result;
    }

    /// <summary>Starts restoring a stored session without waiting for the network. Does no I/O itself and never throws.</summary>
    public void Resume(SessionVaultEntry entry)
    {
        if (entry is null || _disposed)
        {
            return;
        }

        try
        {
            _key = entry.Key;
            this.BeginSession(entry.Token, entry.DeviceSessionId);
            _current = entry;
            _mustChangePassword = entry.MustChangePassword;
            _state = SessionState.Reconnecting;
            _ = Interlocked.Exchange(ref _ended, 0);
            this.PublishState();
            this.StartLoop(entry.Key);
        }
        catch (Exception ex) when (IsTransportFailure(ex))
        {
            // Resume never throws; the loop retries on the next attempt.
        }
    }

    /// <summary>
    /// The first step of a sign-out the member chose: removes this session's own token from the vault and ends the
    /// reconnect loop. It sends nothing and leaves the connection and the state, so that the caller can still use the
    /// connection before <see cref="SignOutAsync"/>.
    /// </summary>
    public async Task ForgetTokenAsync()
    {
        if (_state == SessionState.SignedOut)
        {
            return;
        }

        lock (_stateLock)
        {
            // From here on an attempt still running neither connects the session nor keeps a token it writes.
            _signedOutByMember = true;
        }

        this.CancelLoop();
        if (_key is { } key)
        {
            await this.DeleteOwnTokenAsync(key).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Signs out: removes this session's own token from the vault, then tells the server when connected (bounded by the
    /// server reply or the revoked push). The removal waits for nothing that <paramref name="ct"/> can cancel, and a token
    /// stored by another session stays. Raises no <see cref="Ended"/>.
    /// </summary>
    public async Task SignOutAsync(CancellationToken ct = default)
    {
        if (_state == SessionState.SignedOut)
        {
            return;
        }

        TaskCompletionSource signal = new(TaskCreationOptions.RunContinuationsAsynchronously);
        if (Interlocked.CompareExchange(ref _signOutSignal, signal, null) is not null)
        {
            return;
        }

        try
        {
            await this.ForgetTokenAsync().ConfigureAwait(false);

            try
            {
                await _gate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    if (_transport.IsConnected)
                    {
                        Task signOut = this.SendSignOutAsync(ct);
                        _ = await Task.WhenAny(signOut, signal.Task).WaitAsync(ct).ConfigureAwait(false);
                    }
                }
                finally
                {
                    _ = _gate.Release();
                }
            }
            finally
            {
                _principal = null;
                _pending = null;
                _state = SessionState.SignedOut;
                this.PublishState();
            }
        }
        finally
        {
            _ = Interlocked.Exchange(ref _signOutSignal, null);
        }
    }

    /// <summary>
    /// Records a change of the organization's name or logo that the server pushed to this session, so that the stored
    /// session shows it before the next connection. Does nothing when signed out.
    /// </summary>
    public async Task UpdateOrganizationAsync(string organizationName, Guid logoObjectId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(organizationName);

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_state == SessionState.SignedOut || _signedOutByMember)
            {
                return;
            }

            if (_principal is { } principal)
            {
                _principal = principal with { OrganizationName = organizationName, OrganizationLogoObjectId = logoObjectId };
            }

            if (_current is { } current)
            {
                SessionVaultEntry changed = WithOrganization(current, organizationName, logoObjectId);
                if (changed != current)
                {
                    _current = changed;
                    _pending = changed;
                    await this.TryPersistPendingAsync(ct).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            _ = _gate.Release();
        }
    }

    /// <summary>
    /// Records that the server accepted a new password, so that the stored session no longer asks for one. Does nothing
    /// when signed out.
    /// </summary>
    public async Task PasswordChangedAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_state == SessionState.SignedOut || _signedOutByMember)
            {
                return;
            }

            _mustChangePassword = false;
            if (_current is { MustChangePassword: true } current)
            {
                SessionVaultEntry changed = current with { MustChangePassword = false };
                _current = changed;
                _pending = changed;
                await this.TryPersistPendingAsync(ct).ConfigureAwait(false);
            }
        }
        finally
        {
            _ = _gate.Release();
        }
    }

    /// <summary>Stops the loop and the revocation subscription; sends nothing and never touches the vault.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        this.CancelLoop();
        Task loop;
        lock (_loopLock)
        {
            loop = _loopTask;
        }

        try
        {
            await loop.ConfigureAwait(false);
        }
        catch (Exception ex) when (IsTransportFailure(ex))
        {
            // Background work never surfaces exceptions.
        }

        _revokedSubscription.Dispose();
        _loopCts?.Dispose();
        _gate.Dispose();
    }

    private static TaskCompletionSource NewRequest() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static bool IsTransportFailure(Exception ex) => ex is not (OperationCanceledException or OutOfMemoryException);

    // The socket client cancels a pending request when the connection drops, without the caller having cancelled.
    private static bool IsUnanswered(Exception ex, CancellationToken ct)
        => IsTransportFailure(ex) || (ex is OperationCanceledException && !ct.IsCancellationRequested);

    private static bool IsTransient(OpStatus status) => status is OpStatus.RateLimited or OpStatus.Unavailable or OpStatus.Fault;

    // A sign-in the server answered with something other than OK, in a reply or as a refusal.
    private static SessionSignInResult Refused(OpStatus status, IdentityAuthFailure failure, bool mustChangePassword)
        => IsTransient(status)
            ? new SessionSignInResult(
                SessionSignInStatus.ServerBusy,
                status == OpStatus.RateLimited ? IdentityAuthFailure.RateLimited : IdentityAuthFailure.None,
                false)
            : new SessionSignInResult(SessionSignInStatus.Rejected, failure, mustChangePassword);

    private static SessionPrincipal ToPrincipal(SessionAuthReply reply)
        => new(
            reply.OrganizationId,
            reply.MemberId,
            reply.DisplayName ?? string.Empty,
            reply.EffectivePermissions ?? [],
            reply.IsOrganizationAdmin)
        {
            OrganizationName = reply.OrganizationName ?? string.Empty,
            OrganizationLogoObjectId = reply.OrganizationLogoObjectId,
        };

    // A reply without a name (an empty one) keeps what the entry already holds.
    private static SessionVaultEntry WithOrganization(SessionVaultEntry entry, string? name, Guid logoObjectId)
        => string.IsNullOrEmpty(name)
            ? entry
            : entry with { OrganizationName = name, OrganizationLogoObjectId = logoObjectId };

    private async Task AbandonSignInAsync()
    {
        using CancellationTokenSource limit = new(s_abandonLimit, _time);
        await this.SendSignOutAsync(limit.Token).ConfigureAwait(false);
    }

    private async Task SendSignOutAsync(CancellationToken ct)
    {
        try
        {
            _ = await _transport.SignOutAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Cancellation is observed by the caller's wait; the token is already deleted.
        }
        catch (Exception ex) when (IsTransportFailure(ex))
        {
            // A transport failure is ignored: the token is already deleted.
        }
    }

    private void BeginSession(string? token, Guid deviceSessionId)
    {
        _current = null;
        _serverKeyMismatch = false;
        lock (_stateLock)
        {
            _signedOutByMember = false;
            _deviceSessionId = deviceSessionId;
            _ownTokens.Clear();
        }

        this.OwnToken(token);
    }

    private void OwnToken(string? token)
    {
        if (!string.IsNullOrEmpty(token))
        {
            lock (_stateLock)
            {
                _ = _ownTokens.Add(token);
            }
        }
    }

    private async ValueTask DeleteOwnTokenAsync(SessionVaultKey key)
    {
        try
        {
            string[] tokens;
            Guid deviceSessionId;
            lock (_stateLock)
            {
                tokens = [.. _ownTokens];
                deviceSessionId = _deviceSessionId;
            }

            await _vault.DeleteSessionAsync(key, deviceSessionId, tokens).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsTransportFailure(ex))
        {
            // Sign-out and session end never throw.
        }
    }

    private void PublishState()
    {
        SessionState state;
        lock (_stateLock)
        {
            state = _state;
            if (state == _publishedState)
            {
                return;
            }

            _publishedState = state;
        }

        this.StateChanged?.Invoke(state);
    }

    private void RaiseEnded(SessionEndReason reason)
    {
        // A session the member is signing out of did not end by the server's doing.
        if (!_signedOutByMember && Interlocked.Exchange(ref _ended, 1) == 0)
        {
            this.Ended?.Invoke(reason);
        }
    }

    private void StartLoop(SessionVaultKey key)
    {
        lock (_loopLock)
        {
            if (_disposed)
            {
                return;
            }

            _loopCts?.Cancel();
            CancellationTokenSource cts = new();
            _loopCts = cts;
            CancellationToken token = cts.Token;
            _loopTask = Task.Run(() => this.RunLoopAsync(key, token));
        }
    }

    private void CancelLoop()
    {
        lock (_loopLock)
        {
            _loopCts?.Cancel();
        }
    }

    private async Task RunLoopAsync(SessionVaultKey key, CancellationToken ct)
    {
        int attempt = 0;
        long upSince = _time.GetTimestamp();
        try
        {
            while (!ct.IsCancellationRequested)
            {
                bool failedCheck = false;
                if (_state == SessionState.Connected && _transport.IsConnected)
                {
                    if (_pending is not null)
                    {
                        await this.RetryPendingAsync(ct).ConfigureAwait(false);
                    }

                    if (!await this.PauseAsync(ReconnectBackoff.MonitorInterval, ct).ConfigureAwait(false)
                        || (_transport.IsConnected && await this.AnswersAsync(ct).ConfigureAwait(false)))
                    {
                        continue;
                    }

                    failedCheck = true;
                }

                if (_state == SessionState.Connected)
                {
                    if (_time.GetElapsedTime(upSince) >= ReconnectBackoff.StableUptime)
                    {
                        attempt = 0;
                    }

                    await this.MarkReconnectingAsync(ct).ConfigureAwait(false);
                    if (!failedCheck)
                    {
                        _ = await this.PauseAsync(ReconnectBackoff.DelayFor(attempt++, _jitter()), ct).ConfigureAwait(false);
                    }
                }

                (AttemptKind kind, SessionPrincipal? principal) = await this.AttemptAsync(key, ct).ConfigureAwait(false);
                this.PublishState();

                // A check asked for while this attempt ran is answered by it.
                this.TakeCheckRequest();
                switch (kind)
                {
                    case AttemptKind.Restored:
                        upSince = _time.GetTimestamp();
                        this.Authenticated?.Invoke(principal!);
                        break;
                    case AttemptKind.Unreachable:
                        _ = await this.PauseAsync(ReconnectBackoff.DelayFor(attempt++, _jitter()), ct).ConfigureAwait(false);
                        break;
                    case AttemptKind.Rejected:
                        this.RaiseEnded(SessionEndReason.Rejected);
                        return;
                    case AttemptKind.Aborted:
                    default:
                        return;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Stopped by sign-out, revocation or disposal.
        }
        catch (Exception ex) when (IsTransportFailure(ex))
        {
            // Background work never lets an exception escape.
        }
    }

    // Waits out the time, or less when a check is asked for; true then.
    private async Task<bool> PauseAsync(TimeSpan time, CancellationToken ct)
    {
        Task asked;
        lock (_stateLock)
        {
            asked = _checkRequest.Task;
        }

        try
        {
            await asked.WaitAsync(time, _time, ct).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return false;
        }

        this.TakeCheckRequest();
        return true;
    }

    private void TakeCheckRequest()
    {
        lock (_stateLock)
        {
            if (_checkRequest.Task.IsCompleted)
            {
                _checkRequest = NewRequest();
            }
        }
    }

    // Anything but an answer in time counts as no connection; it never ends the session.
    private async Task<bool> AnswersAsync(CancellationToken ct)
    {
        try
        {
            bool answered = await _transport.PingAsync(CheckLimit, ct).WaitAsync(CheckLimit, _time, ct).ConfigureAwait(false);
            if (answered)
            {
                // The ping answers a check asked while it was under way, too.
                this.TakeCheckRequest();
                _ = Interlocked.Increment(ref _proofs);
            }

            return answered;
        }
        catch (Exception ex) when (IsUnanswered(ex, ct))
        {
            return false;
        }
    }

    private async Task MarkReconnectingAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_state == SessionState.Connected)
            {
                _state = SessionState.Reconnecting;
            }
        }
        finally
        {
            _ = _gate.Release();
        }

        this.PublishState();
    }

    private async Task RetryPendingAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await this.TryPersistPendingAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _ = _gate.Release();
        }
    }

    private async Task<(AttemptKind Kind, SessionPrincipal? Principal)> AttemptAsync(SessionVaultKey key, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_state == SessionState.SignedOut || !this.TryEnter(this.WaitingState()))
            {
                return (AttemptKind.Aborted, null);
            }

            this.PublishState();
            try
            {
                // An entry whose rotated token could not be persisted yet is newer than whatever is on disk.
                SessionVaultEntry? entry = _pending ?? await _vault.ReadAsync(key, ct).ConfigureAwait(false);

                // The vault is keyed by account: what a later sign-in stored is not this session's to use or rotate.
                if (entry is not null && this.IsAnotherSessions(entry))
                {
                    entry = _current;
                }

                if (_signedOutByMember)
                {
                    return (AttemptKind.Aborted, null);
                }

                if (entry is null)
                {
                    this.EndSession();
                    return (AttemptKind.Rejected, null);
                }

                TransportConnectStatus connect;
                try
                {
                    connect = await _transport.ConnectAsync(ct).ConfigureAwait(false);
                }
                catch (SessionRefusedException)
                {
                    // A refusal answers the hello, which follows the handshake.
                    connect = TransportConnectStatus.ProvedUnanswered;
                }

                if (connect != TransportConnectStatus.Unreachable)
                {
                    // Every other answer comes after the handshake, so it says whether the server holds the pinned key.
                    _serverKeyMismatch = connect == TransportConnectStatus.ServerKeyMismatch;
                    if (!this.TryEnter(this.WaitingState()))
                    {
                        return (AttemptKind.Aborted, null);
                    }

                    this.PublishState();
                }

                if (connect != TransportConnectStatus.Connected)
                {
                    return (AttemptKind.Unreachable, null);
                }

                Guid deviceId = await _vault.GetOrCreateDeviceIdAsync(ct).ConfigureAwait(false);
                SessionAuthReply reply = await _transport.AuthenticateAsync(entry.Token, deviceId, ct).ConfigureAwait(false);

                if (IsTransient(reply.Status))
                {
                    return (AttemptKind.Unreachable, null);
                }

                if (reply.Status != OpStatus.Ok)
                {
                    if (_signedOutByMember)
                    {
                        return (AttemptKind.Aborted, null);
                    }

                    this.OwnToken(entry.Token);
                    await this.DeleteOwnTokenAsync(key).ConfigureAwait(false);
                    this.EndSession();
                    return (AttemptKind.Rejected, null);
                }

                this.OwnToken(entry.Token);
                lock (_stateLock)
                {
                    _deviceSessionId = reply.DeviceSessionId;
                }

                _mustChangePassword = reply.MustChangePassword;
                SessionVaultEntry named = WithOrganization(entry, reply.OrganizationName, reply.OrganizationLogoObjectId);
                SessionVaultEntry authenticated = named with { MustChangePassword = reply.MustChangePassword };
                bool storedFieldsChanged = authenticated != entry;
                _current = authenticated with { DeviceSessionId = reply.DeviceSessionId };
                if (!string.IsNullOrEmpty(reply.SessionToken))
                {
                    this.OwnToken(reply.SessionToken);

                    // The server has already rotated the token: from here on only the new one is valid.
                    SessionVaultEntry rotated = authenticated with
                    {
                        Token = reply.SessionToken,
                        DisplayName = string.IsNullOrEmpty(reply.DisplayName) ? entry.DisplayName : reply.DisplayName,
                        LastUsedAtUnixMs = _time.GetUtcNow().ToUnixTimeMilliseconds(),
                        DeviceSessionId = reply.DeviceSessionId,
                    };
                    _current = rotated;
                    _pending = rotated;
                    await this.TryPersistPendingAsync(ct).ConfigureAwait(false);
                }
                else
                {
                    // The overlap branch keeps the token; a name, logo or password flag that changed meanwhile is still stored.
                    _pending = storedFieldsChanged ? _current : null;
                    await this.TryPersistPendingAsync(ct).ConfigureAwait(false);
                }

                SessionPrincipal principal = ToPrincipal(reply);
                _principal = principal;
                if (!this.TryEnter(SessionState.Connected))
                {
                    _principal = null;
                    return (AttemptKind.Aborted, null);
                }

                _ = Interlocked.Increment(ref _proofs);

                return (AttemptKind.Restored, principal);
            }
            catch (Exception ex) when (IsUnanswered(ex, ct))
            {
                return (AttemptKind.Unreachable, null);
            }
        }
        finally
        {
            _ = _gate.Release();
        }
    }

    /// <summary>
    /// Writes the in-memory rotated entry. A failure keeps it in memory (and the previous on-disk entry untouched)
    /// so the next attempt authenticates with the valid token instead of the retired one.
    /// </summary>
    private async ValueTask TryPersistPendingAsync(CancellationToken ct)
    {
        SessionVaultEntry? pending = _pending;
        if (pending is null || _signedOutByMember)
        {
            return;
        }

        try
        {
            SessionVaultEntry? stored = await _vault.ReadAsync(pending.Key, ct).ConfigureAwait(false);
            if (stored is not null && this.IsAnotherSessions(stored))
            {
                _pending = null;
                return;
            }

            await _vault.WriteAsync(pending, ct).ConfigureAwait(false);
            _pending = null;

            // A sign-out that began during the write has removed the earlier token already: remove this one too.
            if (_signedOutByMember)
            {
                await this.DeleteOwnTokenAsync(pending.Key).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (IsTransportFailure(ex))
        {
            // Retried on the next monitor tick or attempt; nothing token-like is reported.
        }
    }

    // Whether another sign-in of this account stored the entry. A token this session has held, or one its own sign-in
    // failed to replace, is not another's.
    private bool IsAnotherSessions(SessionVaultEntry stored)
    {
        lock (_stateLock)
        {
            return stored.DeviceSessionId != Guid.Empty
                && _deviceSessionId != Guid.Empty
                && stored.DeviceSessionId != _deviceSessionId
                && !_ownTokens.Contains(stored.Token);
        }
    }

    private SessionState WaitingState() => _serverKeyMismatch ? SessionState.ServerKeyChanged : SessionState.Reconnecting;

    // Enters a live state, unless the member signed out meanwhile.
    private bool TryEnter(SessionState state)
    {
        lock (_stateLock)
        {
            if (_signedOutByMember)
            {
                return false;
            }

            _state = state;
            return true;
        }
    }

    private void EndSession()
    {
        _pending = null;
        _principal = null;
        _state = SessionState.SignedOut;
    }

    private void OnRevoked(SessionRevokeReason reason)
    {
        TaskCompletionSource? signOut = Volatile.Read(ref _signOutSignal);
        if (signOut is not null)
        {
            _ = signOut.TrySetResult();
            return;
        }

        if (_disposed || _state == SessionState.SignedOut || _signedOutByMember)
        {
            return;
        }

        this.CancelLoop();
        _ = Task.Run(this.HandleRevokedAsync);
    }

    private async Task HandleRevokedAsync()
    {
        try
        {
            bool ended = false;
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (_state != SessionState.SignedOut && Volatile.Read(ref _signOutSignal) is null && !_signedOutByMember)
                {
                    if (_key is { } key)
                    {
                        await this.DeleteOwnTokenAsync(key).ConfigureAwait(false);
                    }

                    this.EndSession();
                    ended = true;
                }
            }
            finally
            {
                _ = _gate.Release();
            }

            if (ended)
            {
                this.PublishState();
                this.RaiseEnded(SessionEndReason.Revoked);
            }
        }
        catch (Exception ex) when (IsTransportFailure(ex))
        {
            // Background work never lets an exception escape.
        }
    }
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Connection;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Sessions;
using Nx.Web.ViewModels.Abstractions;

namespace Nx.Web.ViewModels.Session;

/// <summary>The result of one restore attempt made under the cross-tab lock.</summary>
/// <param name="Outcome">Restored, unreachable, rejected or no stored entry.</param>
/// <param name="Session">The authenticated session when <paramref name="Outcome"/> is restored.</param>
/// <param name="Auth">The authentication reply (permissions, identifiers) when restored.</param>
/// <param name="OrganizationSlug">The organization slug of the stored entry when restored.</param>
internal readonly record struct RestoreAttempt(RestoreOutcome Outcome, ISocketSession? Session, SessionAuthOutcome Auth, string OrganizationSlug);

/// <summary>
/// Restores the previous session. The whole read-vault, authenticate, write-vault sequence runs inside one cross-tab
/// lock and always re-reads the vault first; the vault is cleared only when the server rejected the token.
/// </summary>
internal sealed class SessionRestorer : IDisposable
{
    private static readonly TimeSpan s_revokeTimeout = TimeSpan.FromSeconds(5);

    private readonly SessionConnector _connector;
    private readonly SessionVaultKeeper _keeper;
    private readonly ISessionVault _vault;
    private readonly ICrossTabLock _lock;
    private readonly Func<int> _signOuts;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _restoreGate = new(1, 1);
    private bool _disposed;

    /// <summary>Initializes the restorer. <paramref name="signOuts"/> counts the sign-outs seen so far.</summary>
    internal SessionRestorer(
        SessionConnector connector,
        SessionVaultKeeper keeper,
        ISessionVault vault,
        ICrossTabLock crossTabLock,
        Func<int> signOuts,
        TimeProvider time)
    {
        _signOuts = signOuts;
        _time = time;
        _connector = connector;
        _keeper = keeper;
        _vault = vault;
        _lock = crossTabLock;
    }

    /// <summary>
    /// Attempts one restore. <paramref name="adopt"/> runs while the restore gate is still held and only after a
    /// successful restore; its outcome is returned.
    /// </summary>
    internal async Task<RestoreOutcome> AttemptAsync(Func<RestoreAttempt, Task<RestoreOutcome>> adopt, CancellationToken ct)
    {
        await _restoreGate.WaitAsync(ct).ConfigureAwait(false);
        int signOuts = _signOuts();
        RestoreAttempt held = default;
        try
        {
            RestoreAttempt attempt = await _lock
                .RunExclusiveAsync(AdminSession.LockName, async () => held = await this.RestoreLockedAsync(signOuts, ct).ConfigureAwait(false), ct)
                .ConfigureAwait(false);

            return attempt.Outcome != RestoreOutcome.Restored || attempt.Session is null
                ? attempt.Outcome
                : await adopt(attempt).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (held.Session is not null)
        {
            // Cancelled before the session was adopted: nothing else holds it.
            await this.AbandonAsync(held.Session, held.Auth, revoke: _signOuts() != signOuts).ConfigureAwait(false);
            throw;
        }
        finally
        {
            // The page can close while the start restore is still unwinding.
            if (!_disposed)
            {
                _ = _restoreGate.Release();
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _disposed = true;
        _restoreGate.Dispose();
    }

    // A session nobody will adopt. After a sign-out its token is kept nowhere, so the server session is ended too.
    private async Task AbandonAsync(ISocketSession session, SessionAuthOutcome auth, bool revoke)
    {
        if (revoke)
        {
            using CancellationTokenSource timeout = new(s_revokeTimeout, _time);
            try
            {
                _ = await session.DeviceSessions
                    .RevokeDeviceSessionAsync(auth.MemberId, auth.DeviceSessionId, timeout.Token)
                    .WaitAsync(timeout.Token)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (SessionTransport.IsTransportFailure(ex) || ex is OperationCanceledException)
            {
                // Unreachable: the server expires the session on its own.
            }
        }

        await session.DisposeAsync().ConfigureAwait(false);
    }

    // Runs while the cross-tab lock is held: re-read the vault, authenticate, write the rotated token. The body goes on
    // when the caller stops waiting for the lock, so it looks for itself whether its result is still wanted.
    private async Task<RestoreAttempt> RestoreLockedAsync(int signOuts, CancellationToken ct)
    {
        RestoreAttempt signedOut = new(RestoreOutcome.NoEntry, null, default, string.Empty);
        RestoreAttempt superseded = new(RestoreOutcome.Unreachable, null, default, string.Empty);
        VaultEntry? entry = await _keeper.ReadForRestoreAsync().ConfigureAwait(false);
        if (entry is null)
        {
            return new RestoreAttempt(RestoreOutcome.NoEntry, null, default, string.Empty);
        }

        (ISocketSession? session, _) = await _connector.ConnectAsync(ct).ConfigureAwait(false);
        if (session is null)
        {
            return new RestoreAttempt(RestoreOutcome.Unreachable, null, default, string.Empty);
        }

        SessionAuthOutcome auth;
        try
        {
            Guid deviceId = await _vault.GetOrCreateDeviceIdAsync().ConfigureAwait(false);
            auth = await session.DeviceSessions.AuthenticateSessionAsync(entry.Token, deviceId, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            await session.DisposeAsync().ConfigureAwait(false);
            throw;
        }
        catch (Exception ex) when (SessionTransport.IsUnanswered(ex, ct))
        {
            await session.DisposeAsync().ConfigureAwait(false);

            // A refusal is classified like a failed status in the reply: retrying cannot help a rejected token.
            if (RequestRejectionMapper.TryMap(ex, out OpStatus refusal) && !SessionTransport.IsTransient(refusal))
            {
                await _keeper.ClearAllAsync().ConfigureAwait(false);
                return new RestoreAttempt(RestoreOutcome.Rejected, null, default, string.Empty);
            }

            return new RestoreAttempt(RestoreOutcome.Unreachable, null, default, string.Empty);
        }

        if (auth.Status == OpStatus.Ok)
        {
            // The entry that was presented must still be there: another tab may have signed out or in meanwhile.
            VaultEntry? stored = _keeper.SessionNotSaved ? entry : await _vault.ReadAsync().ConfigureAwait(false);
            if (stored is null || _signOuts() != signOuts)
            {
                await this.AbandonAsync(session, auth, revoke: true).ConfigureAwait(false);
                return signedOut;
            }

            if (!string.Equals(stored.Token, entry.Token, StringComparison.Ordinal))
            {
                await this.AbandonAsync(session, auth, revoke: false).ConfigureAwait(false);
                return superseded;
            }

            // The rotation-overlap branch answers OK with an empty token: keep the stored one then.
            string token = string.IsNullOrEmpty(auth.RotatedSessionToken) ? entry.Token : auth.RotatedSessionToken;
            _ = await _keeper.PersistAsync(entry with
            {
                Token = token,
                MemberId = auth.MemberId.ToString(),
                DisplayName = auth.DisplayName,
            }).ConfigureAwait(false);

            // A sign-out during the write: take back what was written.
            if (_signOuts() != signOuts)
            {
                await _keeper.RemoveAsync(token).ConfigureAwait(false);
                await this.AbandonAsync(session, auth, revoke: true).ConfigureAwait(false);
                return signedOut;
            }

            // Cancelled for another reason (the page closes, another server is chosen): the stored token stays.
            if (ct.IsCancellationRequested)
            {
                await this.AbandonAsync(session, auth, revoke: false).ConfigureAwait(false);
                return superseded;
            }

            return new RestoreAttempt(RestoreOutcome.Restored, session, auth, entry.OrganizationSlug);
        }

        await session.DisposeAsync().ConfigureAwait(false);
        if (SessionTransport.IsTransient(auth.Status))
        {
            return new RestoreAttempt(RestoreOutcome.Unreachable, null, default, string.Empty);
        }

        // The server answered and rejected the token: the only case that clears the vault.
        await _keeper.ClearAllAsync().ConfigureAwait(false);
        return new RestoreAttempt(RestoreOutcome.Rejected, null, default, string.Empty);
    }
}

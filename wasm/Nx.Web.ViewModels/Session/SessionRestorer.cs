// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Abstractions;
using Nx.Socket.Connection;
using Nx.Socket.Identity;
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
    private readonly SessionConnector _connector;
    private readonly SessionVaultKeeper _keeper;
    private readonly ISessionVault _vault;
    private readonly ICrossTabLock _lock;
    private readonly SemaphoreSlim _restoreGate = new(1, 1);

    /// <summary>Initializes the restorer.</summary>
    internal SessionRestorer(SessionConnector connector, SessionVaultKeeper keeper, ISessionVault vault, ICrossTabLock crossTabLock)
    {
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
        try
        {
            RestoreAttempt attempt = await _lock
                .RunExclusiveAsync(AdminSession.LockName, () => this.RestoreLockedAsync(ct), ct)
                .ConfigureAwait(false);

            if (attempt.Outcome != RestoreOutcome.Restored || attempt.Session is null)
            {
                return attempt.Outcome;
            }

            try
            {
                return await adopt(attempt).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Cancelled before the session was adopted: nothing else holds it.
                await attempt.Session.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }
        finally
        {
            _ = _restoreGate.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose() => _restoreGate.Dispose();

    // Runs while the cross-tab lock is held: re-read the vault, authenticate, write the rotated token.
    private async Task<RestoreAttempt> RestoreLockedAsync(CancellationToken ct)
    {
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
            _ = await _keeper.PersistAsync(entry with
            {
                // The rotation-overlap branch answers OK with an empty token: keep the stored one then.
                Token = string.IsNullOrEmpty(auth.RotatedSessionToken) ? entry.Token : auth.RotatedSessionToken,
                MemberId = auth.MemberId.ToString(),
                DisplayName = auth.DisplayName,
            }).ConfigureAwait(false);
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

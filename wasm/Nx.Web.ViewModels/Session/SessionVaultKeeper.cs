// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nx.Web.ViewModels.Abstractions;

namespace Nx.Web.ViewModels.Session;

/// <summary>
/// The only writer of the vault. When browser storage refuses a write, the newest token is kept in memory (and the
/// stored one retired) so the session stays signed in; the "not saved" notice is raised until storage recovers.
/// </summary>
internal sealed class SessionVaultKeeper
{
    private readonly ISessionVault _vault;
    private readonly ICrossTabLock _lock;
    private readonly Action _changed;
    private VaultEntry? _unsaved;
    private string? _written;

    /// <summary>Initializes the keeper.</summary>
    /// <param name="vault">Browser storage for the session entry.</param>
    /// <param name="crossTabLock">Cross-tab lock guarding token rotation.</param>
    /// <param name="changed">Raised when <see cref="SessionNotSaved"/> flips.</param>
    internal SessionVaultKeeper(ISessionVault vault, ICrossTabLock crossTabLock, Action changed)
    {
        _vault = vault;
        _lock = crossTabLock;
        _changed = changed;
    }

    /// <summary>Gets a value indicating whether the newest token could not be written to browser storage.</summary>
    internal bool SessionNotSaved { get; private set; }

    // After a refused write the newest token lives only in memory; the stored one is retired and never presented.
    /// <summary>Reads the entry a restore presents: the in-memory newest token after a refused write, else the vault.</summary>
    internal async ValueTask<VaultEntry?> ReadForRestoreAsync() => _unsaved ?? await _vault.ReadAsync().ConfigureAwait(false);

    /// <summary>Stores <paramref name="entry"/> under the cross-tab lock.</summary>
    internal async Task StoreAsync(VaultEntry entry)
    {
        _ = await _lock.RunExclusiveAsync(AdminSession.LockName, async () =>
        {
            _ = await this.PersistAsync(entry).ConfigureAwait(false);
            return true;
        }).ConfigureAwait(false);
    }

    // Writes the entry; when storage refuses it the retired stored token is cleared (it must never be presented
    // again) and the newest token is kept in memory, flagging the "not saved" notice.
    internal async Task<bool> PersistAsync(VaultEntry entry)
    {
        if (await _vault.WriteAsync(entry).ConfigureAwait(false))
        {
            _written = entry.Token;
            bool changed = this.SessionNotSaved;
            _unsaved = null;
            this.SessionNotSaved = false;
            if (changed)
            {
                _changed();
            }

            return true;
        }

        _unsaved = entry;
        this.SessionNotSaved = true;
        await _vault.ClearAsync().ConfigureAwait(false);
        _changed();
        return false;
    }

    /// <summary>Clears the vault and forgets the in-memory token.</summary>
    internal async Task ClearAllAsync()
    {
        await _vault.ClearAsync().ConfigureAwait(false);
        this.ClearUnsaved();
    }

    /// <summary>Removes <paramref name="token"/> wherever it is kept; an entry with another token stays.</summary>
    internal async Task RemoveAsync(string token)
    {
        if (string.Equals(_unsaved?.Token, token, StringComparison.Ordinal))
        {
            this.ClearUnsaved();
        }

        VaultEntry? stored = await _vault.ReadAsync().ConfigureAwait(false);
        if (string.Equals(stored?.Token, token, StringComparison.Ordinal))
        {
            await _vault.ClearAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Removes the token this page wrote last, if the vault still holds it.</summary>
    internal Task RemoveWrittenAsync() => _written is null ? Task.CompletedTask : this.RemoveAsync(_written);

    /// <summary>Forgets the in-memory token and the "not saved" notice.</summary>
    internal void ClearUnsaved()
    {
        _unsaved = null;
        this.SessionNotSaved = false;
    }
}

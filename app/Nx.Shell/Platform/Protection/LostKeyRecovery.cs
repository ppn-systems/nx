// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Nx.Socket.Sessions.Protection;
using Nx.UI.Storage.LocalStore;

namespace Nx.Shell.Platform.Protection;

/// <summary>
/// After the key of the operating system is gone for good: renames what it protected (the vault, its previous generation,
/// each database key with its database and media) and makes a new key. Files another key still opens stay. For a sign-in by
/// hand only.
/// </summary>
internal static class LostKeyRecovery
{
    /// <summary>Does nothing while the key works. A failure puts back what was renamed and reaches the caller.</summary>
    /// <param name="vault">The session vault.</param>
    /// <param name="scopeKeys">The database keys, if they are files.</param>
    /// <param name="ct">Cancellation.</param>
    /// <returns>A task.</returns>
    internal static async Task RunAsync(FileSessionTokenVault vault, FileScopeKeyStore? scopeKeys, CancellationToken ct)
    {
        try
        {
            if (!vault.IsKeyLost())
            {
                return;
            }
        }
        catch (IOException) when (!vault.SawLostKey)
        {
            // No key was found lost: the save that follows meets the same failure and keeps the session in memory.
            return;
        }

        SetAsideMoves moves = new(vault.BeforeSetAside);
        try
        {
            if (scopeKeys is not null)
            {
                foreach (string scopeKey in scopeKeys.ListScopeKeys())
                {
                    await scopeKeys.SetAsideAsync(scopeKey, moves, static ex => ex is SecretKeyLostException, ct).ConfigureAwait(false);
                }
            }

            vault.SetAsideLost(moves);

            // A store that answers "no key" may still refuse to make one: then everything goes back.
            vault.CreateKey();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            moves.Undo();
            throw;
        }
    }
}

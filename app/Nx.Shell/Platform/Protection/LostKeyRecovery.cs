// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Nx.Shell.Platform.Vault;
using Nx.Socket.Sessions.Protection;
using Nx.UI.Storage.LocalStore.ScopeKeys;

namespace Nx.Shell.Platform.Protection;

/// <summary>
/// After the key of the operating system is gone for good: renames what it protected (the vault, its previous generation,
/// each database key with its database and media) and makes a new key. Files another key still opens stay; a damaged file
/// of a key scheme, which no key opens, goes with the lost ones; a file of a newer app never does. For a sign-in by hand
/// only.
/// </summary>
internal static class LostKeyRecovery
{
    /// <summary>
    /// Does nothing while the key works. Any failure, cancellation too, puts back what was renamed and reaches the caller, except
    /// that of a Keystore entry which stays in the way of a new key: the sign-in then goes on without saving.
    /// </summary>
    /// <param name="vault">The session vault.</param>
    /// <param name="scopeKeys">The database keys, if they are files.</param>
    /// <param name="databaseOpen">Whether an account of this app is signed in: its open database is never renamed.</param>
    /// <param name="ct">Cancellation.</param>
    /// <returns>A task.</returns>
    /// <exception cref="IOException">Nothing was set aside: a file could not be read, or an account is signed in.</exception>
    internal static async Task RunAsync(FileSessionTokenVault vault, FileScopeKeyStore? scopeKeys, bool databaseOpen, CancellationToken ct)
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

        if (databaseOpen)
        {
            throw new IOException("An account of this app is signed in; nothing was set aside.");
        }

        SetAsideMoves moves = new(vault.BeforeSetAside);
        try
        {
            if (scopeKeys is not null)
            {
                foreach (string scopeKey in scopeKeys.ListScopeKeys())
                {
                    await scopeKeys.SetAsideAsync(scopeKey, moves, static (ex, stored) => ex is SecretKeyLostException || (ex is CryptographicException && IsUnderAKey(stored)), ct).ConfigureAwait(false);
                }
            }

            vault.SetAsideLost(moves);

            // A store that answers "no key" may still refuse to make one: then everything goes back.
            vault.CreateKey();
        }
        catch (SecretKeyLostException ex) when (ex.InnerException is KeystoreEntryKeptException)
        {
            // No new key goes over the entry: every file goes back, and the sign-in keeps its session in memory.
            moves.Undo();
        }
        catch
        {
            moves.Undo();
            throw;
        }
    }

    /// <summary>Whether <paramref name="stored"/> says that a key of a key scheme protected it, however damaged the rest is.</summary>
    internal static bool IsUnderAKey(ReadOnlySpan<byte> stored)
        => SecretEnvelope.TryParse(stored, out SecretEnvelopeHeader header, out _)
            && header.Scheme is SecretScheme.AesGcmWrapKey or SecretScheme.AndroidKeystore;
}

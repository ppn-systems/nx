// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using Nx.Socket.Sessions.Protection;
using Nx.UI.Core.Storage;

namespace Nx.Shell.Platform.Protection;

/// <summary>
/// Answers "does protected data already exist?" by reading only the first bytes of the vault, its backup and every scope's <c>db.key</c>.
/// A wrap key must never be created while such data exists, because a lost key would silently orphan it.
/// </summary>
internal static class ProtectedDataProbe
{
    /// <summary>Returns <see langword="true"/> when any stored secret is an envelope accepted by <paramref name="match"/>; <see langword="true"/> as well when this cannot be determined.</summary>
    /// <param name="match">Receives the envelope header and the first payload byte (the key source for wrap-key envelopes).</param>
    /// <param name="vaultPath">The vault file; the installation's by default.</param>
    /// <param name="scopesDirectory">The scopes folder; the installation's by default.</param>
    /// <returns>Whether matching protected data exists.</returns>
    internal static bool Exists(Func<SecretEnvelopeHeader, byte, bool> match, string? vaultPath = null, string? scopesDirectory = null)
    {
        try
        {
            string vault = vaultPath ?? ClientStoragePaths.SessionVaultFilePath;
            string scopes = scopesDirectory ?? ClientStoragePaths.ScopesDirectory;
            if (Matches(vault, match) || Matches(vault + ".bak", match))
            {
                return true;
            }

            if (!Directory.Exists(scopes))
            {
                return false;
            }

            foreach (string scope in Directory.EnumerateDirectories(scopes))
            {
                if (Matches(Path.Combine(scope, "db.key"), match))
                {
                    return true;
                }
            }

            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    private static bool Matches(string path, Func<SecretEnvelopeHeader, byte, bool> match)
    {
        if (!File.Exists(path))
        {
            return false;
        }

        Span<byte> head = stackalloc byte[SecretEnvelope.HeaderLength + 1];
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return stream.Read(head) == head.Length
            && SecretEnvelope.TryParse(head, out SecretEnvelopeHeader header, out ReadOnlySpan<byte> payload)
            && match(header, payload[0]);
    }
}

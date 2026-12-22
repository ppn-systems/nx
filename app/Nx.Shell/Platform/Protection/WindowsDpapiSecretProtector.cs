// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Security.Cryptography;
using Nx.Socket.Sessions.Abstractions;
using Nx.Socket.Sessions.Protection;

namespace Nx.Shell.Platform.Protection;

/// <summary>
/// <see cref="SecretScheme.WindowsDpapi"/>: DPAPI (current user) inside an envelope. A non-envelope input is the legacy raw DPAPI blob
/// (the entropy strings are unchanged byte-for-byte, so it still decodes) and reports <c>needsUpgrade</c>.
/// </summary>
internal sealed class WindowsDpapiSecretProtector : ISecretProtector
{
    private static readonly byte[] s_vaultEntropy = "Nx.session.vault.v1"u8.ToArray();
    private static readonly byte[] s_databaseEntropy = "Nx.workspace.db.v1"u8.ToArray();

    private readonly Func<byte[], byte[], byte[]> _protect;
    private readonly Func<byte[], byte[], byte[]> _unprotect;

    /// <summary>Initializes a new <see cref="WindowsDpapiSecretProtector"/>.</summary>
    /// <param name="protect">Test seam for <c>ProtectedData.Protect(data, entropy)</c>; defaults to the real DPAPI call.</param>
    /// <param name="unprotect">Test seam for <c>ProtectedData.Unprotect(data, entropy)</c>; defaults to the real DPAPI call.</param>
    public WindowsDpapiSecretProtector(Func<byte[], byte[], byte[]>? protect = null, Func<byte[], byte[], byte[]>? unprotect = null)
    {
        _protect = protect ?? ProtectWindows;
        _unprotect = unprotect ?? UnprotectWindows;
    }

    /// <inheritdoc />
    public SecretScheme Scheme => SecretScheme.WindowsDpapi;

    /// <inheritdoc />
    public byte[] Protect(byte[] plain, SecretPurpose purpose)
    {
        ArgumentNullException.ThrowIfNull(plain);
        byte[] blob = _protect(plain, Entropy(purpose));
        try
        {
            return SecretEnvelope.Write(SecretScheme.WindowsDpapi, purpose, blob);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(blob);
        }
    }

    /// <inheritdoc />
    public byte[] Unprotect(byte[] stored, SecretPurpose purpose, out bool needsUpgrade)
    {
        ArgumentNullException.ThrowIfNull(stored);
        if (!SecretEnvelope.TryParse(stored, out SecretEnvelopeHeader header, out ReadOnlySpan<byte> payload))
        {
            needsUpgrade = true;
            return _unprotect(stored, Entropy(purpose));
        }

        if (header.Scheme != SecretScheme.WindowsDpapi || header.Purpose != purpose)
        {
            throw new CryptographicException("The stored secret has a different scheme or purpose.");
        }

        needsUpgrade = false;
        return _unprotect(payload.ToArray(), Entropy(purpose));
    }

    private static byte[] Entropy(SecretPurpose purpose)
        => purpose == SecretPurpose.SessionVault ? s_vaultEntropy : s_databaseEntropy;

    private static byte[] ProtectWindows(byte[] data, byte[] entropy)
        => OperatingSystem.IsWindows()
            ? ProtectedData.Protect(data, entropy, DataProtectionScope.CurrentUser)
            : throw new PlatformNotSupportedException();

    private static byte[] UnprotectWindows(byte[] data, byte[] entropy)
        => OperatingSystem.IsWindows()
            ? ProtectedData.Unprotect(data, entropy, DataProtectionScope.CurrentUser)
            : throw new PlatformNotSupportedException();
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Security.Cryptography;
using Nx.Socket.Sessions.Abstractions;
using Nx.Socket.Sessions.Protection;

namespace Nx.Shell.Platform.Protection;

/// <summary>The protector chosen for this process.</summary>
/// <param name="Protector">The protector to use for the vault and the database key.</param>
/// <param name="Scheme">The scheme it writes.</param>
/// <param name="FallbackReason">Why a weaker store was chosen (diagnostics only; never contains secrets), or <see langword="null"/>.</param>
internal sealed record SecretProtectorSelection(ISecretProtector Protector, SecretScheme Scheme, string? FallbackReason)
{
    /// <summary>Gets the kind of store behind the protector: <c>dpapi</c>, <c>keychain</c>, <c>libsecret</c>, <c>file</c> or <c>host</c>.</summary>
    public string StoreName { get; init; } = "unknown";

    /// <summary>Returns <see langword="true"/> when <paramref name="stored"/> is already in the form this protector writes. A failure to decode counts as current (nothing is rewritten).</summary>
    /// <param name="stored">The stored bytes.</param>
    /// <param name="purpose">What the bytes are.</param>
    /// <returns>Whether no upgrade is needed.</returns>
    public bool IsCurrent(byte[] stored, SecretPurpose purpose)
    {
        if (SecretEnvelope.IsNewerVersion(stored))
        {
            // Written by a newer app: never rewrite it.
            return true;
        }

        if (this.Protector is EnvelopeSecretProtector probe)
        {
            return probe.IsCurrent(stored, purpose);
        }

        try
        {
            byte[] plain = this.Protector.Unprotect(stored, purpose, out bool needsUpgrade);
            CryptographicOperations.ZeroMemory(plain);
            return !needsUpgrade;
        }
        catch (Exception ex) when (ex is System.IO.IOException or CryptographicException)
        {
            return true;
        }
    }
}

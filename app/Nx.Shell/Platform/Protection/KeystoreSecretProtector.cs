// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Security.Cryptography;
using System.Threading;
using Nx.Shell.Platform.Protection.Abstractions;
using Nx.Socket.Sessions.Abstractions;
using Nx.Socket.Sessions.Protection;

namespace Nx.Shell.Platform.Protection;

/// <summary>
/// <see cref="SecretScheme.AndroidKeystore"/>: AES-256-GCM under a Keystore key, payload <c>iv(12) | ciphertext+tag</c>.
/// A key is made only while no Keystore-protected data exists, and an entry is replaced only when the platform says that its key
/// is gone for good. A failure that the platform does not explain is transient for <see cref="UnclearTries"/> calls (one load of
/// the vault can spend them all) and then a lost key that keeps its entry, so that a start never changes a file and a sign-in by
/// hand still gets the member in.
/// Legacy plaintext (JSON or 32 raw key bytes) is read and reported for upgrade. Nothing is logged.
/// </summary>
/// <typeparam name="TKey">The platform's key.</typeparam>
/// <param name="access">The Keystore.</param>
/// <param name="hasProtectedData">Whether anything is stored under a Keystore key.</param>
public sealed class KeystoreSecretProtector<TKey>(IKeystoreAccess<TKey> access, Func<bool> hasProtectedData) : ISecretProtector
    where TKey : class
{
    private const int IvLength = 12;

    // Calls, not loads or time: the vault reads three times before it gives up, so its first load stays "try again later" and
    // the next call in the same process already gets the final answer.
    private const int UnclearTries = 3;

    private readonly Lock _gate = new();
    private int _unanswered;

    /// <inheritdoc />
    public SecretScheme Scheme => SecretScheme.AndroidKeystore;

    /// <inheritdoc />
    public byte[] Protect(byte[] plain, SecretPurpose purpose)
    {
        ArgumentNullException.ThrowIfNull(plain);
        lock (_gate)
        {
            try
            {
                byte[] payload;
                try
                {
                    payload = access.Encrypt(this.GetOrCreateKey(), plain, Header(purpose));
                }
                catch (Exception ex) when (this.IsGone(ex) && !hasProtectedData())
                {
                    // The key can never be used again and nothing it protected is left under its own name.
                    access.Delete();
                    payload = access.Encrypt(this.GetOrCreateKey(), plain, Header(purpose));
                }

                _unanswered = 0;
                try
                {
                    return SecretEnvelope.Write(SecretScheme.AndroidKeystore, purpose, payload);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(payload);
                }
            }
            catch (Exception ex) when (access.Read(ex) is KeystoreFault fault)
            {
                throw this.Failure(fault, ex);
            }
        }
    }

    /// <inheritdoc />
    public byte[] Unprotect(byte[] stored, SecretPurpose purpose, out bool needsUpgrade)
    {
        ArgumentNullException.ThrowIfNull(stored);
        if (SecretEnvelope.IsNewerVersion(stored))
        {
            throw new SecretEnvelopeVersionException();
        }

        if (SecretEnvelope.IsLegacyPlaintext(purpose, stored))
        {
            needsUpgrade = true;
            return (byte[])stored.Clone();
        }

        if (!SecretEnvelope.TryParse(stored, out SecretEnvelopeHeader header, out ReadOnlySpan<byte> payload)
            || header.Scheme != SecretScheme.AndroidKeystore
            || header.Purpose != purpose
            || payload.Length <= IvLength)
        {
            throw new CryptographicException("The stored secret is not in a format the Android Keystore can read.");
        }

        needsUpgrade = false;
        lock (_gate)
        {
            try
            {
                TKey key = this.FindKey()
                    ?? throw new SecretKeyLostException("The Keystore key is absent; it is never regenerated over existing data.");
                byte[] plain = access.Decrypt(key, payload.ToArray(), Header(purpose));
                _unanswered = 0;
                return plain;
            }
            catch (Exception ex) when (access.Read(ex) is KeystoreFault fault)
            {
                throw this.Failure(fault, ex);
            }
        }
    }

    private static byte[] Header(SecretPurpose purpose)
        => SecretEnvelope.AssociatedData(new SecretEnvelopeHeader(SecretEnvelope.CurrentVersion, SecretScheme.AndroidKeystore, purpose));

    // The key first: only when none is given does it matter what is under the alias.
    private TKey? FindKey()
    {
        try
        {
            if (access.GetKey() is TKey key)
            {
                return key;
            }
        }
        catch (InvalidCastException ex)
        {
            throw NotASecretKey(ex);
        }

        if (access.ContainsAlias())
        {
            throw NotASecretKey(null);
        }

        // Before Android 12 a Keystore that does not answer says the same as one without the key.
        return access.ApiLevel < KeystoreFailureClassifier.FirstApiThatSaysNotFound && hasProtectedData() && ++_unanswered <= UnclearTries
            ? throw KeystoreFailureMapper.Map(KeystoreFailureKind.Transient, "no key answered", null)
            : null;
    }

    // Something else under the alias is not an absent key: no new key goes over it, and nothing stored is touched.
    private static Exception NotASecretKey(Exception? inner)
        => KeystoreFailureMapper.Map(KeystoreFailureKind.Transient, "not a secret key", inner);

    private TKey GetOrCreateKey()
    {
        if (this.FindKey() is TKey existing)
        {
            return existing;
        }

        // A lost key must never be replaced while Keystore-protected data exists: that would orphan it.
        return hasProtectedData()
            ? throw new SecretKeyLostException("The Keystore key is absent while protected data exists; no key was created.")
            : access.Generate();
    }

    private bool IsGone(Exception ex)
        => access.Read(ex) is KeystoreFault fault && KeystoreFailureClassifier.Classify(fault, access.ApiLevel) == KeystoreFailureKind.KeyLost;

    private Exception Failure(KeystoreFault fault, Exception ex)
    {
        string name = fault.Code is int code ? ex.GetType().Name + ", code " + code.ToString(System.Globalization.CultureInfo.InvariantCulture) : ex.GetType().Name;
        KeystoreFailureKind kind = KeystoreFailureClassifier.Classify(fault, access.ApiLevel);
        return kind == KeystoreFailureKind.Unclear && ++_unanswered > UnclearTries
            ? KeystoreFailureMapper.Map(KeystoreFailureKind.KeyLost, name, new KeystoreEntryKeptException(ex))
            : KeystoreFailureMapper.Map(kind, name, ex);
    }
}

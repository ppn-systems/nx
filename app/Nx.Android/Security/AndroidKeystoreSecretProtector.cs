// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Security.Cryptography;
using System.Threading;
using Android.Runtime;
using Android.Security.Keystore;
using Java.Security;
using Javax.Crypto;
using Javax.Crypto.Spec;
using Nx.Shell.Platform.Protection;
using Nx.Socket.Sessions.Abstractions;
using Nx.Socket.Sessions.Protection;
using JavaCipherMode = Javax.Crypto.CipherMode;

namespace Nx.Android.Security;

/// <summary>
/// <see cref="SecretScheme.AndroidKeystore"/>: AES-256-GCM under a non-exportable Android Keystore key (alias <c>nx.secret.wrap.v1</c>,
/// StrongBox first, no user-authentication requirement). Payload: <c>iv(12) | ciphertext+tag</c>. The key never leaves the Keystore; it is
/// created only when no Keystore-protected data exists, and only an invalidated key without such data is replaced. A permanently invalidated or unrecoverable key makes
/// the data unreadable (<see cref="CryptographicException"/>); a provider or keystore failure while reading is transient
/// (<see cref="SecretStoreUnavailableException"/>). Legacy plaintext (JSON or 32 raw key bytes) is read and reported for upgrade.
/// Uses the Android bindings only (no reflection); nothing is logged.
/// </summary>
public sealed class AndroidKeystoreSecretProtector : ISecretProtector
{
    private const string Provider = "AndroidKeyStore";
    private const string KeyAlias = "nx.secret.wrap.v1";
    private const string Transformation = "AES/GCM/NoPadding";
    private const int TagBits = 128;
    private const int IvLength = 12;

    private readonly Lock _gate = new();

    /// <inheritdoc />
    public SecretScheme Scheme => SecretScheme.AndroidKeystore;

    /// <inheritdoc />
    public byte[] Protect(byte[] plain, SecretPurpose purpose)
    {
        ArgumentNullException.ThrowIfNull(plain);
        try
        {
            Cipher cipher = this.InitForEncryption();
            cipher.UpdateAAD(Header(purpose));
            byte[] iv = cipher.GetIV()!;
            byte[] sealedBytes = cipher.DoFinal(plain)!;
            byte[] payload = new byte[iv.Length + sealedBytes.Length];
            iv.CopyTo(payload, 0);
            sealedBytes.CopyTo(payload, iv.Length);
            try
            {
                return SecretEnvelope.Write(SecretScheme.AndroidKeystore, purpose, payload);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(sealedBytes);
                CryptographicOperations.ZeroMemory(payload);
            }
        }
        catch (Exception ex) when (Classify(ex) is KeystoreFailureKind kind)
        {
            throw KeystoreFailureMapper.Map(kind, ex.GetType().Name, ex);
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
        try
        {
            ISecretKey key = this.FindKey()
                ?? throw new SecretKeyLostException("The Keystore key is absent; it is never regenerated over existing data.");

            Cipher cipher = Cipher.GetInstance(Transformation)!;
            using GCMParameterSpec spec = new(TagBits, payload[..IvLength].ToArray());
            cipher.Init(JavaCipherMode.DecryptMode, key, spec);
            cipher.UpdateAAD(Header(purpose));
            return cipher.DoFinal(payload[IvLength..].ToArray())!;
        }
        catch (Exception ex) when (Classify(ex) is KeystoreFailureKind kind)
        {
            throw KeystoreFailureMapper.Map(kind, ex.GetType().Name, ex);
        }
    }

    /// <summary>
    /// Classifies a Java failure around <c>Cipher.Init</c>, encryption, decryption and key lookup. Order matters: the permanent cases
    /// (<see cref="KeyPermanentlyInvalidatedException"/> is an <see cref="InvalidKeyException"/>) are tested before the general transient ones.
    /// Returns <see langword="null"/> for exceptions that are not Keystore failures (they propagate unchanged).
    /// </summary>
    private static KeystoreFailureKind? Classify(Exception ex)
        => ex switch
        {
            KeyPermanentlyInvalidatedException => KeystoreFailureKind.KeyLost,
            UnrecoverableKeyException or AEADBadTagException or BadPaddingException or IllegalBlockSizeException => KeystoreFailureKind.Permanent,
            InvalidKeyException or ProviderException or KeyStoreException or GeneralSecurityException or Java.IO.IOException => KeystoreFailureKind.Transient,
            _ => null,
        };

    private static byte[] Header(SecretPurpose purpose)
        => SecretEnvelope.AssociatedData(new SecretEnvelopeHeader(SecretEnvelope.CurrentVersion, SecretScheme.AndroidKeystore, purpose));

    private static KeyStore OpenKeyStore()
    {
        KeyStore store = KeyStore.GetInstance(Provider)!;
        store.Load(null);
        return store;
    }

    private ISecretKey? FindKey()
    {
        lock (_gate)
        {
            using KeyStore store = OpenKeyStore();
            if (!store.ContainsAlias(KeyAlias))
            {
                return null;
            }

            // The binding declares IKey, and the Java class of a Keystore key has no binding of its own, so the object here
            // wraps IKey alone: a C# cast to ISecretKey gives null for the key that is there. JavaCast asks Java.
            try
            {
                return store.GetKey(KeyAlias, null)?.JavaCast<ISecretKey>() ?? throw NotASecretKey(null);
            }
            catch (InvalidCastException ex)
            {
                throw NotASecretKey(ex);
            }
        }
    }

    // Something else under the alias is not an absent key: no new key goes over it, and nothing stored is touched.
    private static Exception NotASecretKey(Exception? inner)
        => KeystoreFailureMapper.Map(KeystoreFailureKind.Transient, "not a secret key", inner);

    // An invalidated key can encrypt nothing again. It is replaced only when nothing it protected is left under its own name.
    private Cipher InitForEncryption()
    {
        Cipher cipher = Cipher.GetInstance(Transformation)!;
        try
        {
            cipher.Init(JavaCipherMode.EncryptMode, this.GetOrCreateKey());
        }
        catch (KeyPermanentlyInvalidatedException) when (!SecretProtectorHost.HasProtectedData(SecretScheme.AndroidKeystore))
        {
            lock (_gate)
            {
                using KeyStore store = OpenKeyStore();
                store.DeleteEntry(KeyAlias);
            }

            cipher.Init(JavaCipherMode.EncryptMode, this.GetOrCreateKey());
        }

        return cipher;
    }

    private ISecretKey GetOrCreateKey()
    {
        lock (_gate)
        {
            ISecretKey? existing = this.FindKey();
            if (existing is not null)
            {
                return existing;
            }

            // A lost key must never be replaced while Keystore-protected data exists: that would orphan it.
            if (SecretProtectorHost.HasProtectedData(SecretScheme.AndroidKeystore))
            {
                throw new SecretKeyLostException("The Keystore key is absent while protected data exists; no key was created.");
            }

            if (OperatingSystem.IsAndroidVersionAtLeast(28))
            {
                try
                {
                    return Generate(strongBox: true);
                }
                catch (StrongBoxUnavailableException)
                {
                    // Fall through to the TEE-backed key.
                }
            }

            return Generate(strongBox: false);
        }
    }

    private static ISecretKey Generate(bool strongBox)
    {
        using KeyGenParameterSpec.Builder builder = new(KeyAlias, KeyStorePurpose.Encrypt | KeyStorePurpose.Decrypt);
        _ = builder.SetBlockModes(KeyProperties.BlockModeGcm);
        _ = builder.SetEncryptionPaddings(KeyProperties.EncryptionPaddingNone);
        _ = builder.SetKeySize(256);
        _ = builder.SetRandomizedEncryptionRequired(true);
        _ = builder.SetUserAuthenticationRequired(false);
        if (strongBox && OperatingSystem.IsAndroidVersionAtLeast(28))
        {
            _ = builder.SetIsStrongBoxBacked(true);
        }

        KeyGenerator generator = KeyGenerator.GetInstance(KeyProperties.KeyAlgorithmAes, Provider)!;
        generator.Init(builder.Build());
        return generator.GenerateKey()!;
    }
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Security.Cryptography;
using Android.Runtime;
using Android.Security.Keystore;
using Java.Security;
using Javax.Crypto;
using Javax.Crypto.Spec;
using Nx.Shell.Platform.Protection;
using Nx.Shell.Platform.Protection.Abstractions.Abstractions;
using Nx.Socket.Sessions.Abstractions;
using Nx.Socket.Sessions.Protection;
using JavaCipherMode = Javax.Crypto.CipherMode;
using PlatformKeyStoreException = Android.Security.KeyStoreException;

namespace Nx.Android.Security;

/// <summary>
/// <see cref="SecretScheme.AndroidKeystore"/> on the device: a non-exportable Keystore key (alias <c>nx.secret.wrap.v1</c>,
/// StrongBox first, no user-authentication requirement). What a missing key or a failure means is decided by
/// <see cref="KeystoreSecretProtector{TKey}"/>; this class only makes the Java calls and reads their exceptions.
/// Uses the Android bindings only (no reflection); nothing is logged.
/// </summary>
public sealed class AndroidKeystoreSecretProtector : ISecretProtector
{
    private readonly KeystoreSecretProtector<ISecretKey> _protector =
        new(new Keystore(), static () => SecretProtectorHost.HasProtectedData(SecretScheme.AndroidKeystore));

    /// <inheritdoc />
    public SecretScheme Scheme => _protector.Scheme;

    /// <inheritdoc />
    public byte[] Protect(byte[] plain, SecretPurpose purpose) => _protector.Protect(plain, purpose);

    /// <inheritdoc />
    public byte[] Unprotect(byte[] stored, SecretPurpose purpose, out bool needsUpgrade)
        => _protector.Unprotect(stored, purpose, out needsUpgrade);

    private sealed class Keystore : IKeystoreAccess<ISecretKey>
    {
        private const string Provider = "AndroidKeyStore";
        private const string KeyAlias = "nx.secret.wrap.v1";
        private const string Transformation = "AES/GCM/NoPadding";
        private const int TagBits = 128;
        private const int IvLength = 12;

        public int ApiLevel => (int)global::Android.OS.Build.VERSION.SdkInt;

        public ISecretKey? GetKey()
        {
            using KeyStore store = Open();
            IKey? key = store.GetKey(KeyAlias, null);

            // The binding declares IKey, and the Java class of a Keystore key has no binding of its own, so the object here
            // wraps IKey alone: a C# cast to ISecretKey gives null for the key that is there. JavaCast asks Java.
            return key is null ? null : key.JavaCast<ISecretKey>() ?? throw new InvalidCastException("Not a secret key.");
        }

        public bool ContainsAlias()
        {
            using KeyStore store = Open();
            return store.ContainsAlias(KeyAlias);
        }

        public void Delete()
        {
            using KeyStore store = Open();
            store.DeleteEntry(KeyAlias);
        }

        public byte[] Encrypt(ISecretKey key, byte[] plain, byte[] associatedData)
        {
            Cipher cipher = Cipher.GetInstance(Transformation)!;
            cipher.Init(JavaCipherMode.EncryptMode, key);
            cipher.UpdateAAD(associatedData);
            byte[] iv = cipher.GetIV()!;
            byte[] sealedBytes = cipher.DoFinal(plain)!;
            byte[] payload = new byte[iv.Length + sealedBytes.Length];
            iv.CopyTo(payload, 0);
            sealedBytes.CopyTo(payload, iv.Length);
            CryptographicOperations.ZeroMemory(sealedBytes);
            return payload;
        }

        public byte[] Decrypt(ISecretKey key, byte[] payload, byte[] associatedData)
        {
            Cipher cipher = Cipher.GetInstance(Transformation)!;
            using GCMParameterSpec spec = new(TagBits, payload[..IvLength]);
            cipher.Init(JavaCipherMode.DecryptMode, key, spec);
            cipher.UpdateAAD(associatedData);
            return cipher.DoFinal(payload[IvLength..])!;
        }

        public ISecretKey Generate()
        {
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

        // Order matters: the narrower types come first (KeyPermanentlyInvalidatedException is an InvalidKeyException,
        // AEADBadTagException a BadPaddingException, UnrecoverableKeyException a GeneralSecurityException).
        public KeystoreFault? Read(Exception exception)
            => exception switch
            {
                KeyPermanentlyInvalidatedException => new KeystoreFault(KeystoreError.Invalidated),
                AEADBadTagException => new KeystoreFault(KeystoreError.BadTag),
                UnrecoverableKeyException ex => Read(KeystoreError.UnrecoverableKey, ex.Cause),
                IllegalBlockSizeException ex => Read(KeystoreError.FailedOperation, ex.Cause),
                BadPaddingException ex => Read(KeystoreError.FailedOperation, ex.Cause),
                InvalidKeyException or ProviderException or KeyStoreException or GeneralSecurityException or Java.IO.IOException
                    => new KeystoreFault(KeystoreError.Other),
                _ => null,
            };

        private static KeystoreFault Read(KeystoreError error, Java.Lang.Throwable? cause)
        {
            if (cause is KeyPermanentlyInvalidatedException)
            {
                return new KeystoreFault(KeystoreError.Invalidated);
            }

            // The platform's own exception is public, with its code, from API 33.
            return OperatingSystem.IsAndroidVersionAtLeast(33) && cause is PlatformKeyStoreException platform
                ? new KeystoreFault(error, HasCause: true, platform.NumericErrorCode, platform.IsTransientFailure)
                : new KeystoreFault(error, HasCause: cause is not null);
        }

        private static KeyStore Open()
        {
            KeyStore store = KeyStore.GetInstance(Provider)!;
            store.Load(null);
            return store;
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
}

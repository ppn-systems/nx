// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Nx.Shell.Platform.Protection;
using Nx.Socket.Sessions.Protection;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Protection;

public sealed class WrapKeySecretProtectorTests : IDisposable
{
    private const string ScopeKey = "0123456789abcdef";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "nx-wrap-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Theory]
    [InlineData(SecretPurpose.SessionVault)]
    [InlineData(SecretPurpose.DatabaseKey)]
    public void ProtectUnprotect_RoundTrips(SecretPurpose purpose)
    {
        Assert.True(AesGcm.IsSupported);
        FakeWrapKeyStore store = new();
        WrapKeySecretProtector protector = new(store, WrapKeySecretProtector.OsStoreSource, static () => false);
        byte[] plain = RandomNumberGenerator.GetBytes(32);

        byte[] blob = protector.Protect(plain, purpose);
        byte[] back = protector.Unprotect(blob, purpose, out bool needsUpgrade);

        Assert.Equal(plain, back);
        Assert.False(needsUpgrade);
        Assert.Equal(1, store.CreateCount);
        Assert.True(SecretEnvelope.TryParse(blob, out SecretEnvelopeHeader header, out _));
        Assert.Equal(SecretScheme.AesGcmWrapKey, header.Scheme);
        Assert.NotEqual(plain, blob);
    }

    [Fact]
    public void Unprotect_TamperedCiphertext_ThrowsCryptographic()
    {
        FakeWrapKeyStore store = new();
        WrapKeySecretProtector protector = new(store, WrapKeySecretProtector.OsStoreSource, static () => false);
        byte[] blob = protector.Protect([1, 2, 3, 4, 5, 6, 7, 8], SecretPurpose.SessionVault);
        blob[SecretEnvelope.HeaderLength + 1 + 12] ^= 0x01;

        _ = Assert.ThrowsAny<CryptographicException>(() => protector.Unprotect(blob, SecretPurpose.SessionVault, out _));
    }

    [Fact]
    public void Unprotect_PurposeSwapped_ThrowsCryptographic()
    {
        FakeWrapKeyStore store = new();
        WrapKeySecretProtector protector = new(store, WrapKeySecretProtector.OsStoreSource, static () => false);
        byte[] vaultBlob = protector.Protect(RandomNumberGenerator.GetBytes(32), SecretPurpose.SessionVault);
        byte[] forged = (byte[])vaultBlob.Clone();
        forged[6] = (byte)SecretPurpose.DatabaseKey;

        _ = Assert.ThrowsAny<CryptographicException>(() => protector.Unprotect(vaultBlob, SecretPurpose.DatabaseKey, out _));
        _ = Assert.ThrowsAny<CryptographicException>(() => protector.Unprotect(forged, SecretPurpose.DatabaseKey, out _));
    }

    [Fact]
    public void Unprotect_KeyStoreUnavailable_ThrowsSecretStoreUnavailable_AndNeverCreatesKey()
    {
        FakeWrapKeyStore store = new();
        WrapKeySecretProtector protector = new(store, WrapKeySecretProtector.OsStoreSource, static () => false);
        byte[] blob = protector.Protect(RandomNumberGenerator.GetBytes(32), SecretPurpose.DatabaseKey);
        int created = store.CreateCount;
        store.Unavailable = true;

        _ = Assert.Throws<SecretStoreUnavailableException>(() => protector.Unprotect(blob, SecretPurpose.DatabaseKey, out _));
        _ = Assert.Throws<SecretStoreUnavailableException>(() => protector.Protect([1, 2, 3], SecretPurpose.DatabaseKey));

        Assert.Equal(created, store.CreateCount);
    }

    [Fact]
    public async Task Create_KeyAbsentButDataExists_Throws_AndDoesNotCreateKey()
    {
        FakeWrapKeyStore original = new();
        byte[] blob = new WrapKeySecretProtector(original, WrapKeySecretProtector.OsStoreSource, static () => false).Protect(RandomNumberGenerator.GetBytes(32), SecretPurpose.DatabaseKey);
        string keyFile = Path.Combine(_root, ScopeKey, "db.key");
        _ = Directory.CreateDirectory(Path.GetDirectoryName(keyFile)!);
        await File.WriteAllBytesAsync(keyFile, blob).ConfigureAwait(true);

        // The OS key was lost: a new store holds no key while protected data exists.
        FakeWrapKeyStore lost = new();
        WrapKeySecretProtector protector = new(lost, WrapKeySecretProtector.OsStoreSource, static () => true);

        _ = Assert.ThrowsAny<CryptographicException>(() => protector.Protect([1, 2, 3], SecretPurpose.SessionVault));
        _ = Assert.ThrowsAny<CryptographicException>(() => protector.Unprotect(blob, SecretPurpose.DatabaseKey, out _));
        FileScopeKeyStore keys = new(_root, protect: k => protector.Protect(k, SecretPurpose.DatabaseKey), unprotect: b => protector.Unprotect(b, SecretPurpose.DatabaseKey, out _));
        _ = keys.Unlock(ScopeKey, LocalDataKey.Share);
        _ = await Assert.ThrowsAsync<ScopeKeyUnavailableException>(async () => await keys.GetOrCreateDatabaseKeyAsync(ScopeKey).ConfigureAwait(true)).ConfigureAwait(true);

        Assert.Equal(0, lost.CreateCount);
        Assert.False(lost.HasKey);
        Assert.Equal(blob, await File.ReadAllBytesAsync(keyFile).ConfigureAwait(true));
    }

    [Fact]
    public async Task Create_KeyAbsentAndDataExists_ForNewKeyFile_DoesNotCreateWrapKey()
    {
        FakeWrapKeyStore lost = new();
        WrapKeySecretProtector protector = new(lost, WrapKeySecretProtector.OsStoreSource, static () => true);
        FileScopeKeyStore keys = new(_root, protect: k => protector.Protect(k, SecretPurpose.DatabaseKey), unprotect: b => protector.Unprotect(b, SecretPurpose.DatabaseKey, out _));

        _ = keys.Unlock(ScopeKey, LocalDataKey.Share);
        _ = await Assert.ThrowsAnyAsync<CryptographicException>(async () => await keys.GetOrCreateDatabaseKeyAsync(ScopeKey).ConfigureAwait(true)).ConfigureAwait(true);

        Assert.Equal(0, lost.CreateCount);
        Assert.False(File.Exists(Path.Combine(_root, ScopeKey, "db.key")));
    }

    [Fact]
    public void Protect_UsesFreshNoncePerCall()
    {
        FakeWrapKeyStore store = new();
        WrapKeySecretProtector protector = new(store, WrapKeySecretProtector.OsStoreSource, static () => false);
        byte[] plain = RandomNumberGenerator.GetBytes(32);

        byte[] first = protector.Protect(plain, SecretPurpose.DatabaseKey);
        byte[] second = protector.Protect(plain, SecretPurpose.DatabaseKey);

        Assert.NotEqual(first, second);
        int nonceStart = SecretEnvelope.HeaderLength + 1;
        Assert.NotEqual(first.AsSpan(nonceStart, 12).ToArray(), second.AsSpan(nonceStart, 12).ToArray());
    }

    [Fact]
    public void Unprotect_OtherKeySource_ThrowsCryptographic_NotUnavailable()
    {
        FakeWrapKeyStore store = new();
        byte[] fileBlob = new WrapKeySecretProtector(store, WrapKeySecretProtector.FileSource, static () => false).Protect([1, 2, 3], SecretPurpose.SessionVault);
        WrapKeySecretProtector osProtector = new(store, WrapKeySecretProtector.OsStoreSource, static () => false);

        _ = Assert.Throws<CryptographicException>(() => osProtector.Unprotect(fileBlob, SecretPurpose.SessionVault, out _));
    }
}

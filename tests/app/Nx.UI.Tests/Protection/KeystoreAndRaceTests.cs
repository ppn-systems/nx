// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Nx.Shell.Platform;
using Nx.Shell.Platform.Protection;
using Nx.Socket.Sessions.Protection;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Protection;

public sealed class KeystoreAndRaceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "nx-race-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public void Map_Permanent_IsCryptographic_NotUnavailable()
    {
        Exception mapped = KeystoreFailureMapper.Map(KeystoreFailureKind.Permanent, "KeyPermanentlyInvalidatedException", new InvalidOperationException("inner-secret-text"));

        _ = Assert.IsType<CryptographicException>(mapped);
        Assert.DoesNotContain("inner-secret-text", mapped.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Map_KeyLost_IsTheLostKeyThatASignInByHandReplaces()
    {
        Exception mapped = KeystoreFailureMapper.Map(KeystoreFailureKind.KeyLost, "KeyPermanentlyInvalidatedException", new InvalidOperationException("inner-secret-text"));

        _ = Assert.IsType<SecretKeyLostException>(mapped);
        Assert.DoesNotContain("inner-secret-text", mapped.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Map_Transient_IsSecretStoreUnavailable_AnIoException()
    {
        Exception mapped = KeystoreFailureMapper.Map(KeystoreFailureKind.Transient, "ProviderException", null);

        _ = Assert.IsType<SecretStoreUnavailableException>(mapped);
        _ = Assert.IsType<IOException>(mapped, exactMatch: false);
    }

    [Fact]
    public async Task FileWrapKeyStore_ConcurrentCreators_ConvergeOnOneKey()
    {
        string path = Path.Combine(_dir, "secret-wrap.key");
        using Barrier barrier = new(8);

        // Each creator has a thread of its own: all eight wait at the barrier, and a busy pool would not give them eight.
        byte[][] keys = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Factory.StartNew(
            () =>
            {
                FileWrapKeyStore store = new(path);
                Assert.True(barrier.SignalAndWait(TimeSpan.FromSeconds(30)));
                return store.CreateKey();
            },
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default))).ConfigureAwait(true);

        Assert.All(keys, k => Assert.Equal(keys[0], k));
        Assert.True(new FileWrapKeyStore(path).TryGetKey(out byte[]? stored));
        Assert.Equal(keys[0], stored);
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
    }

    [Fact]
    public async Task NewerEnvelopeVersion_Vault_IsLeftUntouched_NotQuarantined_AndPermanentlyUnavailable()
    {
        string path = Path.Combine(_dir, "sessions.bin");
        _ = Directory.CreateDirectory(_dir);
        byte[] newer = SecretEnvelope.Write(SecretScheme.AesGcmWrapKey, SecretPurpose.SessionVault, new byte[60]);
        newer[4] = 2;
        await File.WriteAllBytesAsync(path, newer).ConfigureAwait(true);
        EnvelopeSecretProtector protector = new(new FakeProtector(), legacyDpapi: null);
        FileSessionTokenVault vault = new(path, unprotect: stored => protector.Unprotect(stored, SecretPurpose.SessionVault, out _), retryDelay: static _ => { });

        SessionVaultUnavailableException ex = await Assert.ThrowsAsync<SessionVaultUnavailableException>(async () => await vault.ReadMostRecentAsync().ConfigureAwait(true)).ConfigureAwait(true);

        Assert.True(ex.IsPermanent);
        Assert.Equal(newer, await File.ReadAllBytesAsync(path).ConfigureAwait(true));
        Assert.Equal([path], Directory.GetFiles(_dir));
    }

    [Fact]
    public void NewerEnvelopeVersion_Protector_ThrowsVersionException_NotCryptographic()
    {
        EnvelopeSecretProtector protector = new(new FakeProtector(), legacyDpapi: null);
        byte[] newer = SecretEnvelope.Write(SecretScheme.AesGcmWrapKey, SecretPurpose.DatabaseKey, new byte[60]);
        newer[4] = 9;

        _ = Assert.Throws<SecretEnvelopeVersionException>(() => protector.Unprotect(newer, SecretPurpose.DatabaseKey, out _));
        Assert.True(new SecretProtectorSelection(protector, protector.Scheme, null).IsCurrent(newer, SecretPurpose.DatabaseKey));
    }

    [Fact]
    public void IsCurrent_UsesHeaderOnly()
    {
        FakeWrapKeyStore store = new();
        WrapKeySecretProtector writer = new(store, WrapKeySecretProtector.OsStoreSource, static () => false);
        EnvelopeSecretProtector protector = new EnvelopeSecretProtector(writer, legacyDpapi: null).WithReader(SecretScheme.AesGcmWrapKey, WrapKeySecretProtector.OsStoreSource, writer);
        byte[] blob = protector.Protect(RandomNumberGenerator.GetBytes(32), SecretPurpose.DatabaseKey);
        store.Unavailable = true;

        Assert.True(protector.IsCurrent(blob, SecretPurpose.DatabaseKey));
        Assert.False(protector.IsCurrent(RandomNumberGenerator.GetBytes(32), SecretPurpose.DatabaseKey));
        Assert.False(protector.IsCurrent(SecretEnvelope.Write(SecretScheme.AesGcmWrapKey, SecretPurpose.DatabaseKey, [WrapKeySecretProtector.FileSource, .. new byte[40]]), SecretPurpose.DatabaseKey));
    }
}

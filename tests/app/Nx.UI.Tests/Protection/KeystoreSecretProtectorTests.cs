// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.IO;
using System.Security.Cryptography;
using Nx.Shell.Platform.Protection;
using Nx.Socket.Sessions.Protection;
using Xunit;

namespace Nx.UI.Tests.Protection;

public sealed class KeystoreSecretProtectorTests
{
    private static readonly KeystoreFault s_unclear = new(KeystoreError.UnrecoverableKey, HasCause: true);
    private static readonly KeystoreFault s_corrupted = new(KeystoreError.UnrecoverableKey, HasCause: true, Code: 7);

    private readonly FakeKeystore _keystore = new();
    private bool _hasData;

    private KeystoreSecretProtector<byte[]> Protector() => new(_keystore, () => _hasData);

    private byte[] Stored()
    {
        byte[] stored = this.Protector().Protect([1, 2, 3], SecretPurpose.SessionVault);
        _hasData = true;
        return stored;
    }

    [Theory]
    [InlineData(30)]
    [InlineData(34)]
    public void AWorkingKeystore_MakesOneKey_AndReadsBackWhatItWrote(int apiLevel)
    {
        _keystore.ApiLevel = apiLevel;
        byte[] stored = this.Stored();

        byte[] plain = this.Protector().Unprotect(stored, SecretPurpose.SessionVault, out bool needsUpgrade);

        Assert.Equal([1, 2, 3], plain);
        Assert.False(needsUpgrade);
        Assert.Equal(1, _keystore.Generated);
    }

    [Theory]
    [InlineData(30)]
    [InlineData(34)]
    public void SomethingElseUnderTheAlias_IsNeitherReadAsAbsentNorWrittenOver(int apiLevel)
    {
        _keystore.ApiLevel = apiLevel;
        _keystore.CertificateOnly = true;

        _ = Assert.Throws<SecretStoreUnavailableException>(() => this.Protector().Protect([1], SecretPurpose.SessionVault));
        Assert.Equal(0, _keystore.Generated);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AKeyThatDoesNotEncryptAgain_IsReplacedOnlyWithoutProtectedData(bool hasData)
    {
        _ = this.Stored();
        _hasData = hasData;
        byte[] old = _keystore.Entry!;
        _keystore.EncryptFails = new KeystoreFault(KeystoreError.Invalidated);

        if (hasData)
        {
            _ = Assert.Throws<SecretKeyLostException>(() => this.Protector().Protect([1], SecretPurpose.SessionVault));
            Assert.Same(old, _keystore.Entry);
            Assert.Equal(0, _keystore.Deleted);
        }
        else
        {
            _ = this.Protector().Protect([1], SecretPurpose.SessionVault);
            Assert.Equal(1, _keystore.Deleted);
            Assert.NotEqual(old, _keystore.Entry);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACorruptedEntry_IsReplacedOnlyWithoutProtectedData(bool hasData)
    {
        _ = this.Stored();
        _hasData = hasData;
        _keystore.GetKeyFails = s_corrupted;

        if (hasData)
        {
            _ = Assert.Throws<SecretKeyLostException>(() => this.Protector().Protect([1], SecretPurpose.SessionVault));
            Assert.Equal(0, _keystore.Deleted);
        }
        else
        {
            _ = this.Protector().Protect([1], SecretPurpose.SessionVault);
            Assert.Equal(1, _keystore.Deleted);
            Assert.Equal(2, _keystore.Generated);
        }
    }

    [Fact]
    public void AnUnclearFailure_IsTransientThreeTimes_ThenALostKeyWhoseEntryStays()
    {
        byte[] stored = this.Stored();
        _keystore.GetKeyFails = s_unclear;
        KeystoreSecretProtector<byte[]> protector = this.Protector();

        for (int i = 0; i < 3; i++)
        {
            _ = Assert.Throws<SecretStoreUnavailableException>(() => protector.Unprotect(stored, SecretPurpose.SessionVault, out _));
        }

        SecretKeyLostException lost = Assert.Throws<SecretKeyLostException>(() => protector.Unprotect(stored, SecretPurpose.SessionVault, out _));
        _ = Assert.IsType<KeystoreEntryKeptException>(lost.InnerException);

        // Still no new key over it, with or without data.
        _hasData = false;
        _ = Assert.Throws<SecretKeyLostException>(() => protector.Protect([1], SecretPurpose.SessionVault));
        Assert.Equal(0, _keystore.Deleted);
        Assert.Equal(1, _keystore.Generated);
    }

    [Theory]
    [InlineData("Protect")]
    [InlineData("Unprotect")]
    public void AnAnswer_StartsTheUnclearCountAgain(string answered)
    {
        byte[] stored = this.Stored();
        KeystoreSecretProtector<byte[]> protector = this.Protector();

        for (int round = 0; round < 2; round++)
        {
            _keystore.GetKeyFails = s_unclear;
            for (int i = 0; i < 3; i++)
            {
                _ = Assert.Throws<SecretStoreUnavailableException>(() => protector.Unprotect(stored, SecretPurpose.SessionVault, out _));
            }

            _keystore.GetKeyFails = null;
            _ = answered == "Protect"
                ? protector.Protect([1], SecretPurpose.SessionVault)
                : protector.Unprotect(stored, SecretPurpose.SessionVault, out _);
        }
    }

    [Fact]
    public void BeforeAndroid12_AKeyNobodyAnswersFor_IsAskedForThreeTimesBeforeItCountsAsAbsent()
    {
        byte[] stored = this.Stored();
        _keystore.ApiLevel = 30;
        _keystore.Silent = true;
        KeystoreSecretProtector<byte[]> protector = this.Protector();

        for (int i = 0; i < 3; i++)
        {
            _ = Assert.Throws<SecretStoreUnavailableException>(() => protector.Unprotect(stored, SecretPurpose.SessionVault, out _));
        }

        SecretKeyLostException lost = Assert.Throws<SecretKeyLostException>(() => protector.Unprotect(stored, SecretPurpose.SessionVault, out _));
        Assert.Null(lost.InnerException);
        Assert.Equal(1, _keystore.Generated);
    }

    [Fact]
    public void FromAndroid12_NoKeyIsAnAnswer()
    {
        byte[] stored = this.Stored();
        _keystore.Entry = null;

        _ = Assert.Throws<SecretKeyLostException>(() => this.Protector().Unprotect(stored, SecretPurpose.SessionVault, out _));
    }

    [Fact]
    public void NoKeyIsMadeWhileProtectedDataExists()
    {
        _ = this.Stored();
        _keystore.Entry = null;

        _ = Assert.Throws<SecretKeyLostException>(() => this.Protector().Protect([1], SecretPurpose.SessionVault));
        Assert.Equal(1, _keystore.Generated);
    }

    [Fact]
    public void AFailureMessage_HoldsTheTypeAndTheCodeOnly()
    {
        byte[] stored = this.Stored();
        _keystore.DecryptFails = new KeystoreFault(KeystoreError.FailedOperation, HasCause: true, Code: 10, IsTransient: true);

        SecretStoreUnavailableException failure = Assert.Throws<SecretStoreUnavailableException>(() => this.Protector().Unprotect(stored, SecretPurpose.SessionVault, out _));

        Assert.Equal("The Android Keystore could not be used (FakeKeystoreException, code 10).", failure.Message);
        _ = Assert.IsType<IOException>(failure, exactMatch: false);
    }

    [Fact]
    public void DamagedBytes_AreDamagedData_NotALostKey()
    {
        byte[] stored = this.Stored();
        stored[^1] ^= 0x01;

        _ = Assert.Throws<CryptographicException>(() => this.Protector().Unprotect(stored, SecretPurpose.SessionVault, out _));
    }

    [Fact]
    public void ANewerEnvelope_IsLeftToTheNewerApp()
    {
        byte[] stored = this.Stored();
        stored[4] = SecretEnvelope.CurrentVersion + 1;

        _ = Assert.Throws<SecretEnvelopeVersionException>(() => this.Protector().Unprotect(stored, SecretPurpose.SessionVault, out _));
    }

    [Fact]
    public void AnotherSchemeOrPurpose_IsRefused_AndLegacyPlaintextAsksForAnUpgrade()
    {
        byte[] stored = this.Stored();
        _ = Assert.Throws<CryptographicException>(() => this.Protector().Unprotect(stored, SecretPurpose.DatabaseKey, out _));
        _ = Assert.Throws<CryptographicException>(() => this.Protector().Unprotect(SecretEnvelope.Write(SecretScheme.AesGcmWrapKey, SecretPurpose.SessionVault, new byte[60]), SecretPurpose.SessionVault, out _));

        byte[] key = RandomNumberGenerator.GetBytes(32);
        Assert.Equal(key, this.Protector().Unprotect(key, SecretPurpose.DatabaseKey, out bool needsUpgrade));
        Assert.True(needsUpgrade);
    }
}

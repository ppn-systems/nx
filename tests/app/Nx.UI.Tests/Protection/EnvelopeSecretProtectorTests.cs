// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Nx.Shell.Platform.Protection;
using Nx.Socket.Sessions.Protection;
using Xunit;

namespace Nx.UI.Tests.Protection;

public sealed class EnvelopeSecretProtectorTests
{
    private static EnvelopeSecretProtector WrapKeyBased(out FakeWrapKeyStore store)
    {
        store = new FakeWrapKeyStore();
        WrapKeySecretProtector writer = new(store, WrapKeySecretProtector.OsStoreSource, static () => false);
        return new EnvelopeSecretProtector(writer, legacyDpapi: null).WithReader(SecretScheme.AesGcmWrapKey, WrapKeySecretProtector.OsStoreSource, writer);
    }

    [Fact]
    public void LegacyPlaintextVaultJson_Unprotects_NeedsUpgrade()
    {
        EnvelopeSecretProtector protector = WrapKeyBased(out FakeWrapKeyStore store);
        byte[] json = Encoding.UTF8.GetBytes("{\"DeviceId\":\"00000000-0000-0000-0000-000000000000\",\"Entries\":[]}");

        byte[] plain = protector.Unprotect(json, SecretPurpose.SessionVault, out bool needsUpgrade);

        Assert.True(needsUpgrade);
        Assert.Equal(json, plain);
        Assert.Equal(0, store.CreateCount);
    }

    [Fact]
    public void LegacyThirtyTwoByteKey_Unprotects_NeedsUpgrade()
    {
        EnvelopeSecretProtector protector = WrapKeyBased(out _);
        byte[] key = RandomNumberGenerator.GetBytes(32);

        byte[] plain = protector.Unprotect(key, SecretPurpose.DatabaseKey, out bool needsUpgrade);

        Assert.True(needsUpgrade);
        Assert.Equal(key, plain);
    }

    [Fact]
    public void CurrentEnvelope_Unprotects_NoUpgrade()
    {
        EnvelopeSecretProtector protector = WrapKeyBased(out _);
        byte[] key = RandomNumberGenerator.GetBytes(32);

        byte[] back = protector.Unprotect(protector.Protect(key, SecretPurpose.DatabaseKey), SecretPurpose.DatabaseKey, out bool needsUpgrade);

        Assert.Equal(key, back);
        Assert.False(needsUpgrade);
    }

    [Fact]
    public void LegacyDpapiBlob_RoutesToWindowsProtector_NeedsUpgrade()
    {
        // Fake DPAPI pair: "protect" prefixes the DPAPI-like header bytes, "unprotect" strips them; runs on every OS.
        static byte[] FakeProtect(byte[] data, byte[] entropy) => [1, 0, 0, 0, .. data];
        static byte[] FakeUnprotect(byte[] data, byte[] entropy) => data.Length > 4 && data[0] == 1 ? data[4..] : throw new CryptographicException("not dpapi");
        WindowsDpapiSecretProtector dpapi = new(FakeProtect, FakeUnprotect);
        EnvelopeSecretProtector protector = new EnvelopeSecretProtector(dpapi, dpapi).WithReader(SecretScheme.WindowsDpapi, 0, dpapi);
        byte[] secret = RandomNumberGenerator.GetBytes(32);
        byte[] legacy = FakeProtect(secret, []);

        byte[] legacyPlain = protector.Unprotect(legacy, SecretPurpose.DatabaseKey, out bool legacyUpgrade);
        byte[] current = protector.Protect(secret, SecretPurpose.DatabaseKey);
        byte[] currentPlain = protector.Unprotect(current, SecretPurpose.DatabaseKey, out bool currentUpgrade);

        Assert.Equal(secret, legacyPlain);
        Assert.True(legacyUpgrade);
        Assert.Equal(secret, currentPlain);
        Assert.False(currentUpgrade);
        Assert.Equal((byte)SecretScheme.WindowsDpapi, current[5]);
    }

    [Fact]
    public void UnknownScheme_ThrowsCryptographic()
    {
        EnvelopeSecretProtector protector = WrapKeyBased(out _);
        byte[] blob = SecretEnvelope.Write((SecretScheme)99, SecretPurpose.SessionVault, new byte[48]);

        _ = Assert.Throws<CryptographicException>(() => protector.Unprotect(blob, SecretPurpose.SessionVault, out _));
    }

    [Fact]
    public void ForeignOsScheme_ThrowsCryptographic_NotUnavailable()
    {
        EnvelopeSecretProtector protector = WrapKeyBased(out _);
        byte[] androidBlob = SecretEnvelope.Write(SecretScheme.AndroidKeystore, SecretPurpose.SessionVault, new byte[48]);
        byte[] dpapiBlob = SecretEnvelope.Write(SecretScheme.WindowsDpapi, SecretPurpose.SessionVault, new byte[48]);

        _ = Assert.Throws<CryptographicException>(() => protector.Unprotect(androidBlob, SecretPurpose.SessionVault, out _));
        _ = Assert.Throws<CryptographicException>(() => protector.Unprotect(dpapiBlob, SecretPurpose.SessionVault, out _));
    }

    [Fact]
    public void NonEnvelopeNonPlaintextWithoutDpapi_ThrowsCryptographic()
    {
        EnvelopeSecretProtector protector = WrapKeyBased(out _);

        _ = Assert.Throws<CryptographicException>(() => protector.Unprotect([.. Enumerable.Repeat((byte)1, 80)], SecretPurpose.SessionVault, out _));
    }
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Client.Sessions.Protection;
using Xunit;

namespace Nx.Client.Sessions.Tests;

public sealed class SecretEnvelopeTests
{
    [Theory]
    [InlineData(SecretScheme.WindowsDpapi, SecretPurpose.SessionVault)]
    [InlineData(SecretScheme.AesGcmWrapKey, SecretPurpose.DatabaseKey)]
    [InlineData(SecretScheme.AndroidKeystore, SecretPurpose.SessionVault)]
    public void RoundTrip_AllSchemes_PreservesPurposeAndPayload(SecretScheme scheme, SecretPurpose purpose)
    {
        byte[] payload = [1, 2, 3, 4, 5, 6, 7, 8, 9];

        byte[] envelope = SecretEnvelope.Write(scheme, purpose, payload);

        Assert.Equal(0x89, envelope[0]);
        Assert.True(SecretEnvelope.TryParse(envelope, out SecretEnvelopeHeader header, out ReadOnlySpan<byte> parsed));
        Assert.Equal(SecretEnvelope.CurrentVersion, header.Version);
        Assert.Equal(scheme, header.Scheme);
        Assert.Equal(purpose, header.Purpose);
        Assert.True(parsed.SequenceEqual(payload));
    }

    [Fact]
    public void TryParse_TruncatedOrBadMagic_ReturnsFalse()
    {
        byte[] good = SecretEnvelope.Write(SecretScheme.AesGcmWrapKey, SecretPurpose.SessionVault, [1, 2, 3]);
        byte[] badMagic = (byte[])good.Clone();
        badMagic[1] = (byte)'Z';
        byte[] badVersion = (byte[])good.Clone();
        badVersion[4] = 9;

        Assert.False(SecretEnvelope.TryParse(good.AsSpan(0, SecretEnvelope.HeaderLength), out _, out _));
        Assert.False(SecretEnvelope.TryParse(good.AsSpan(0, 3), out _, out _));
        Assert.False(SecretEnvelope.TryParse([], out _, out _));
        Assert.False(SecretEnvelope.TryParse(badMagic, out _, out _));
        Assert.False(SecretEnvelope.TryParse(badVersion, out _, out _));
    }

    [Fact]
    public void JsonVaultBytes_AreLegacyNotEnvelope()
    {
        byte[] json = """{"DeviceId":"00000000-0000-0000-0000-000000000000","Entries":[]}"""u8.ToArray();

        Assert.True(SecretEnvelope.IsLegacyVault(json));
        Assert.True(SecretEnvelope.IsLegacyPlaintext(SecretPurpose.SessionVault, json));
        Assert.False(SecretEnvelope.TryParse(json, out _, out _));
    }

    [Fact]
    public void ThirtyTwoRawBytes_AreLegacyDatabaseKey()
    {
        byte[] key = new byte[32];
        key.AsSpan().Fill(0x89);

        Assert.True(SecretEnvelope.IsLegacyDatabaseKey(key));
        Assert.True(SecretEnvelope.IsLegacyPlaintext(SecretPurpose.DatabaseKey, key));
        Assert.False(SecretEnvelope.IsLegacyPlaintext(SecretPurpose.DatabaseKey, SecretEnvelope.Write(SecretScheme.AesGcmWrapKey, SecretPurpose.DatabaseKey, new byte[60])));
    }

    [Fact]
    public void DpapiLookingBlob_IsLegacyNotEnvelope()
    {
        byte[] dpapi = new byte[120];
        dpapi[0] = 0x01;

        Assert.True(SecretEnvelope.IsLegacyVault(dpapi));
        Assert.True(SecretEnvelope.IsLegacyDatabaseKey(dpapi));
        Assert.False(SecretEnvelope.IsLegacyPlaintext(SecretPurpose.SessionVault, dpapi));
        Assert.False(SecretEnvelope.TryParse(dpapi, out _, out _));
    }

    [Fact]
    public void NewerVersion_IsDetected_AndIsNotParsedOrLegacyPlaintext()
    {
        byte[] newer = SecretEnvelope.Write(SecretScheme.AesGcmWrapKey, SecretPurpose.SessionVault, new byte[40]);
        newer[4] = SecretEnvelope.CurrentVersion + 1;

        Assert.True(SecretEnvelope.IsNewerVersion(newer));
        Assert.False(SecretEnvelope.TryParse(newer, out _, out _));
        Assert.False(SecretEnvelope.IsNewerVersion(SecretEnvelope.Write(SecretScheme.AesGcmWrapKey, SecretPurpose.SessionVault, new byte[40])));
        Assert.False(SecretEnvelope.IsNewerVersion("{}"u8));
    }

    [Fact]
    public void AssociatedData_DiffersByPurpose()
    {
        byte[] vault = SecretEnvelope.AssociatedData(new SecretEnvelopeHeader(1, SecretScheme.AesGcmWrapKey, SecretPurpose.SessionVault));
        byte[] key = SecretEnvelope.AssociatedData(new SecretEnvelopeHeader(1, SecretScheme.AesGcmWrapKey, SecretPurpose.DatabaseKey));

        Assert.Equal(SecretEnvelope.HeaderLength, vault.Length);
        Assert.NotEqual(vault, key);
    }
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Text;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Security;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Accounts;

public sealed class PageTokenProtectorTests
{
    private const string Token = "EAAFAKE.page_token~value-1";
    private static readonly OrganizationId s_organization = new(Guid.Parse("01930000-0000-7000-8000-00000000a001"));
    private static readonly Guid s_account = Guid.Parse("01930000-0000-7000-8000-00000000a201");

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not base64!!")]
    [InlineData("AAAA")]
    public void TryCreate_RejectsNullEmptyNonBase64AndWrongLength(string? key)
    {
        bool created = ChaChaPageTokenProtector.TryCreate(key, out ChaChaPageTokenProtector? protector);
        protector?.Dispose();
        Assert.False(created);
        Assert.Null(protector);
    }

    [Fact]
    public void TryCreate_RejectsLongerAndShorterKeys()
    {
        Assert.False(ChaChaPageTokenProtector.TryCreate(Convert.ToBase64String(new byte[31]), out _));
        Assert.False(ChaChaPageTokenProtector.TryCreate(Convert.ToBase64String(new byte[33]), out _));
        Assert.True(ChaChaPageTokenProtector.TryCreate(Convert.ToBase64String(new byte[32]), out ChaChaPageTokenProtector? ok));
        ok!.Dispose();
    }

    [Fact]
    public void ProtectThenTryUnprotect_RoundTripsAndBlobStartsWith0x01Length29PlusTokenBytes()
    {
        using ChaChaPageTokenProtector protector = AccessTokenHarness.CreateProtector(1);

        byte[] blob = protector.Protect(s_organization, s_account, Token);

        Assert.Equal(0x01, blob[0]);
        Assert.Equal(29 + Encoding.UTF8.GetByteCount(Token), blob.Length);
        Assert.True(protector.TryUnprotect(s_organization, s_account, blob, out string? token));
        Assert.Equal(Token, token);
    }

    [Fact]
    public void AfterDispose_ProtectThrowsAndTryUnprotectReturnsFalse()
    {
        ChaChaPageTokenProtector protector = AccessTokenHarness.CreateProtector(1);
        byte[] blob = protector.Protect(s_organization, s_account, Token);

        protector.Dispose();

        _ = Assert.Throws<ObjectDisposedException>(() => protector.Protect(s_organization, s_account, Token));
        Assert.False(protector.TryUnprotect(s_organization, s_account, blob, out string? token));
        Assert.Null(token);
    }

    [Fact]
    public void Protect_TwiceForSameInput_ProducesDifferentBlobs()
    {
        using ChaChaPageTokenProtector protector = AccessTokenHarness.CreateProtector(1);

        Assert.NotEqual(protector.Protect(s_organization, s_account, Token), protector.Protect(s_organization, s_account, Token));
    }

    [Fact]
    public void TryUnprotect_WrongOrganization_WrongAccount_WrongKey_TamperedByte_Truncated_ReturnFalse()
    {
        using ChaChaPageTokenProtector protector = AccessTokenHarness.CreateProtector(1);
        using ChaChaPageTokenProtector other = AccessTokenHarness.CreateProtector(2);
        byte[] blob = protector.Protect(s_organization, s_account, Token);

        Assert.False(protector.TryUnprotect(new OrganizationId(Guid.Parse("01930000-0000-7000-8000-00000000b001")), s_account, blob, out string? a));
        Assert.Null(a);
        Assert.False(protector.TryUnprotect(s_organization, Guid.Parse("01930000-0000-7000-8000-00000000a202"), blob, out string? b));
        Assert.Null(b);
        Assert.False(other.TryUnprotect(s_organization, s_account, blob, out string? c));
        Assert.Null(c);

        for (int i = 0; i < blob.Length; i++)
        {
            byte[] tampered = (byte[])blob.Clone();
            tampered[i] ^= 0x01;
            Assert.False(protector.TryUnprotect(s_organization, s_account, tampered, out string? d));
            Assert.Null(d);
        }

        Assert.False(protector.TryUnprotect(s_organization, s_account, blob.AsSpan(0, blob.Length - 1), out _));
        Assert.False(protector.TryUnprotect(s_organization, s_account, blob.AsSpan(0, 29), out _));
        Assert.False(protector.TryUnprotect(s_organization, s_account, ReadOnlySpan<byte>.Empty, out _));
    }

    [Fact]
    public void Blob_DoesNotContainTheTokenBytes()
    {
        using ChaChaPageTokenProtector protector = AccessTokenHarness.CreateProtector(1);

        byte[] blob = protector.Protect(s_organization, s_account, Token);

        Assert.True(blob.AsSpan().IndexOf(Encoding.UTF8.GetBytes(Token)) < 0);
    }

    [Fact]
    public void ZaloAesGcmBlobIsNotAcceptedAsAPageTokenBlob()
    {
        using ChaChaPageTokenProtector protector = AccessTokenHarness.CreateProtector(1);
        byte[] zaloLike = new byte[64];
        zaloLike[0] = 0x01;
        for (int i = 1; i < zaloLike.Length; i++)
        {
            zaloLike[i] = (byte)(i * 7);
        }

        Assert.False(protector.TryUnprotect(s_organization, s_account, zaloLike, out string? token));
        Assert.Null(token);
        zaloLike[0] = 0x02;
        Assert.False(protector.TryUnprotect(s_organization, s_account, zaloLike, out _));
    }
}

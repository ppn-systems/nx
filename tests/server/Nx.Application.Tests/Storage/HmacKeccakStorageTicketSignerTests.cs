// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Domain.Identifiers;
using Nx.Domain.Storage;
using Nx.Infrastructure.Storage;
using Xunit;

namespace Nx.Application.Tests.Storage;

public sealed class HmacKeccakStorageTicketSignerTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 8, 0, 0, TimeSpan.Zero);
    private readonly HmacKeccakStorageTicketSigner _signer = new("unit-test-storage-secret-key-2026");

    private static StoragePresignTicket NewTicket(string method, string objectKey = "tenant/purpose/obj.bin", string contentType = "image/svg+xml", long expiresAtUnixMs = 0)
        => new()
        {
            Method = method,
            OrganizationId = OrganizationId.NewVersion7(),
            ObjectId = StorageObjectId.NewVersion7(),
            ObjectKey = objectKey,
            ContentType = contentType,
            SizeBytes = 123456789,
            ExpiresAtUnixMs = expiresAtUnixMs == 0 ? s_now.AddMinutes(5).ToUnixTimeMilliseconds() : expiresAtUnixMs,
        };

    [Theory]
    [InlineData(StoragePresignMethod.Put)]
    [InlineData(StoragePresignMethod.Get)]
    [InlineData(StoragePresignMethod.Head)]
    [InlineData(StoragePresignMethod.Delete)]
    public void Sign_ThenVerify_RoundTripsEveryField(string method)
    {
        StoragePresignTicket original = NewTicket(method, "a/b/c/obj.bin", "image/svg+xml; x=y+z;");
        string encoded = _signer.Sign(original);

        Assert.True(_signer.TryVerify(encoded, s_now, out StoragePresignTicket? verified));
        Assert.NotNull(verified);
        Assert.Equal(original.Method, verified.Method);
        Assert.Equal(original.OrganizationId, verified.OrganizationId);
        Assert.Equal(original.ObjectId, verified.ObjectId);
        Assert.Equal(original.ObjectKey, verified.ObjectKey);
        Assert.Equal(original.ContentType, verified.ContentType);
        Assert.Equal(original.SizeBytes, verified.SizeBytes);
        Assert.Equal(original.ExpiresAtUnixMs, verified.ExpiresAtUnixMs);
    }

    [Fact]
    public void Verify_TamperedPayloadOrTag_ReturnsFalse()
    {
        string encoded = _signer.Sign(NewTicket(StoragePresignMethod.Put));
        int dot = encoded.IndexOf('.', StringComparison.Ordinal);
        string payload = encoded[..dot];
        string tag = encoded[(dot + 1)..];

        Assert.False(_signer.TryVerify(Flip(payload, 5) + "." + tag, s_now, out _));
        Assert.False(_signer.TryVerify(payload + "." + Flip(tag, 5), s_now, out _));
    }

    [Fact]
    public void Verify_ExpiredTicket_ReturnsFalse()
    {
        StoragePresignTicket ticket = NewTicket(StoragePresignMethod.Get);
        string encoded = _signer.Sign(ticket);

        Assert.False(_signer.TryVerify(encoded, DateTimeOffset.FromUnixTimeMilliseconds(ticket.ExpiresAtUnixMs + 1), out _));
    }

    [Fact]
    public void Verify_AtExactExpiry_ReturnsTrue()
    {
        StoragePresignTicket ticket = NewTicket(StoragePresignMethod.Get);
        string encoded = _signer.Sign(ticket);

        Assert.True(_signer.TryVerify(encoded, DateTimeOffset.FromUnixTimeMilliseconds(ticket.ExpiresAtUnixMs), out _));
    }

    [Fact]
    public void Verify_UnknownMethod_ReturnsFalse()
    {
        Assert.False(_signer.TryVerify(_signer.Sign(NewTicket("POST")), s_now, out StoragePresignTicket? ticket));
        Assert.Null(ticket);
        Assert.False(_signer.TryVerify(_signer.Sign(NewTicket("put")), s_now, out _));
    }

    [Fact]
    public void Verify_WrongFieldCount_ReturnsFalse()
    {
        Assert.False(_signer.TryVerify(_signer.Sign(NewTicket(StoragePresignMethod.Put, "a|b")), s_now, out _));
        Assert.False(_signer.TryVerify(_signer.Sign(NewTicket(StoragePresignMethod.Put, "a", "text|plain")), s_now, out _));
        Assert.False(_signer.TryVerify(_signer.Sign(NewTicket(StoragePresignMethod.Put, "a|b|c|d")), s_now, out _));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("a.b")]
    [InlineData("!!!.???")]
    [InlineData("AAAA.AAAA")]
    public void Verify_MalformedInput_ReturnsFalseWithoutThrowing(string? encoded)
        => Assert.False(_signer.TryVerify(encoded, s_now, out StoragePresignTicket? ticket) || ticket is not null);

    [Fact]
    public void Verify_OversizedParts_ReturnFalseWithoutThrowing()
    {
        string signed = _signer.Sign(NewTicket(StoragePresignMethod.Put));
        string validTag = signed[(signed.IndexOf('.', StringComparison.Ordinal) + 1)..];

        Assert.False(_signer.TryVerify(new string('A', 3000) + "." + validTag, s_now, out _));
        Assert.False(_signer.TryVerify("AAAA." + new string('A', 100), s_now, out _));
    }

    private static string Flip(string value, int index)
    {
        char[] chars = value.ToCharArray();
        chars[index] = chars[index] == 'A' ? 'B' : 'A';
        return new string(chars);
    }
}

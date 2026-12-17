// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Security.Cryptography;
using Nx.Socket.Trust;
using Xunit;

namespace Nx.Socket.Tests;

public sealed class ServerKeyFingerprintTests
{
    [Theory]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef", true)]
    [InlineData("0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF", true)]
    [InlineData("  0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef  ", true)]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("0123456789abcdef", false)]
    [InlineData("zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz", false)]
    public void IsValidHexKey32_ValidatesLengthAndHexChars(string? input, bool expected)
    {
        bool actual = ServerKeyFingerprint.IsValidHexKey32(input);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void ComputeSshSha256_ReturnsUnpaddedBase64WithSha256Prefix()
    {
        byte[] raw = new byte[32];
        for (int i = 0; i < raw.Length; i++)
        {
            raw[i] = (byte)(i + 1);
        }

        string hex = Convert.ToHexString(raw);
        string expectedB64 = Convert.ToBase64String(SHA256.HashData(raw)).TrimEnd('=');

        string fingerprint = ServerKeyFingerprint.ComputeSshSha256(hex);

        Assert.Equal("SHA256:" + expectedB64, fingerprint);
        Assert.False(fingerprint.EndsWith('='), "SSH SHA256 fingerprint should omit Base64 padding.");
    }

    [Fact]
    public void ComputeSshSha256_InvalidHex_ThrowsArgumentException()
        => _ = Assert.Throws<ArgumentException>(() => ServerKeyFingerprint.ComputeSshSha256("not-a-key"));

    [Fact]
    public void FormatShortHex_FormatsPrefixAndSuffix()
    {
        string hex = "0123456789abcdef00000000000000000000000000000000fedcba9876543210";

        string formatted = ServerKeyFingerprint.FormatShortHex(hex);

        Assert.Equal("01234567…76543210", formatted);
    }
}

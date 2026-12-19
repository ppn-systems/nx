// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Security.Cryptography;
using System.Text;
using Nx.Sidecar.Messenger;
using Xunit;

namespace Nx.Sidecar.Tests;

public sealed class MessengerSignatureVerifierTests
{
    private static readonly byte[] s_body = Encoding.UTF8.GetBytes("{\"object\":\"page\"}");

    private static string Sign(byte[] body, string secret)
        => "sha256=" + Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body)).ToLowerInvariant();

    [Fact]
    public void ValidSignature_Accepted()
        => Assert.True(MessengerSignatureVerifier.IsValidSignature(s_body, Sign(s_body, "s1"), "s1", null));

    [Fact]
    public void WrongSecret_Rejected()
        => Assert.False(MessengerSignatureVerifier.IsValidSignature(s_body, Sign(s_body, "other"), "s1", null));

    [Fact]
    public void TamperedBody_Rejected()
        => Assert.False(MessengerSignatureVerifier.IsValidSignature(Encoding.UTF8.GetBytes("{\"object\":\"user\"}"), Sign(s_body, "s1"), "s1", null));

    [Fact]
    public void MissingHeader_Rejected()
        => Assert.False(MessengerSignatureVerifier.IsValidSignature(s_body, null, "s1", null));

    [Fact]
    public void HeaderWithoutSha256Prefix_Rejected()
        => Assert.False(MessengerSignatureVerifier.IsValidSignature(s_body, Sign(s_body, "s1")["sha256=".Length..], "s1", null));

    [Fact]
    public void HeaderNotHex_Rejected()
        => Assert.False(MessengerSignatureVerifier.IsValidSignature(s_body, "sha256=" + new string('z', 64), "s1", null));

    [Fact]
    public void HeaderWrongLength_Rejected()
        => Assert.False(MessengerSignatureVerifier.IsValidSignature(s_body, Sign(s_body, "s1")[..^2], "s1", null));

    [Fact]
    public void PreviousSecret_AcceptedDuringRotation()
    {
        string header = Sign(s_body, "old");
        Assert.True(MessengerSignatureVerifier.IsValidSignature(s_body, header, "new", "old"));
        Assert.False(MessengerSignatureVerifier.IsValidSignature(s_body, header, "new", null));
    }

    [Fact]
    public void VerifyToken_EqualAccepted_DifferentRejected_NullRejected()
    {
        Assert.True(MessengerSignatureVerifier.IsValidVerifyToken("tok", "tok"));
        Assert.False(MessengerSignatureVerifier.IsValidVerifyToken("tok2", "tok"));
        Assert.False(MessengerSignatureVerifier.IsValidVerifyToken(null, "tok"));
    }
}

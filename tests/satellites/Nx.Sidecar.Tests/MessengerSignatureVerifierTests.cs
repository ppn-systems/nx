// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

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

    [Fact]
    public void IsValidSignature_AllPaths_DoNotAllocate()
    {
        string valid = Sign(s_body, "s1");
        string wrong = Sign(s_body, "other");
        byte[] tampered = Encoding.UTF8.GetBytes("{\"object\":\"user\"}");
        string previous = Sign(s_body, "old");

        void Run()
        {
            _ = MessengerSignatureVerifier.IsValidSignature(s_body, valid, "s1", null);
            _ = MessengerSignatureVerifier.IsValidSignature(s_body, wrong, "s1", null);
            _ = MessengerSignatureVerifier.IsValidSignature(tampered, valid, "s1", null);
            _ = MessengerSignatureVerifier.IsValidSignature(s_body, previous, "s1", "old");
        }

        for (int i = 0; i < 10; i++)
        {
            Run();
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++)
        {
            Run();
        }

        long perCall = (GC.GetAllocatedBytesForCurrentThread() - before) / 4000;
        Assert.True(perCall < 32, $"allocated {perCall} bytes per call");
    }

    [Fact]
    public void IsValidVerifyToken_DoesNotAllocate()
    {
        static void Run()
        {
            _ = MessengerSignatureVerifier.IsValidVerifyToken("tok", "tok");
            _ = MessengerSignatureVerifier.IsValidVerifyToken("tok2", "tok");
            _ = MessengerSignatureVerifier.IsValidVerifyToken(null, "tok");
        }

        for (int i = 0; i < 10; i++)
        {
            Run();
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++)
        {
            Run();
        }

        long perCall = (GC.GetAllocatedBytesForCurrentThread() - before) / 3000;
        Assert.True(perCall < 32, $"allocated {perCall} bytes per call");
    }

    [Fact]
    public void IsValidSignature_SecretLongerThanStackBuffer_StillVerifies()
    {
        string longSecret = new('a', 600);
        string otherLong = new('b', 600);
        Assert.True(MessengerSignatureVerifier.IsValidSignature(s_body, Sign(s_body, longSecret), longSecret, null));
        Assert.False(MessengerSignatureVerifier.IsValidSignature(s_body, Sign(s_body, otherLong), longSecret, null));
    }

    [Fact]
    public void IsValidSignature_UppercaseHexHeader_Accepted()
    {
        string header = "sha256=" + Sign(s_body, "s1")["sha256=".Length..].ToUpperInvariant();
        Assert.True(MessengerSignatureVerifier.IsValidSignature(s_body, header, "s1", null));
    }

    [Fact]
    public void IsValidSignature_NonAsciiSecret_Verifies()
        => Assert.True(MessengerSignatureVerifier.IsValidSignature(s_body, Sign(s_body, "bí-mật-ệ"), "bí-mật-ệ", null));
}

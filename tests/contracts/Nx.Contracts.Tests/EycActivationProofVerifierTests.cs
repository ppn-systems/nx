// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using Nx.Contracts.Common;
using Nx.Contracts.Common.Activation;
using Nx.Contracts.Common.Discovery;
using Xunit;

namespace Nx.Contracts.Tests;

public sealed class EycActivationProofVerifierTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void TryVerify_ValidEcdsaP256Proof_ReturnsTrue()
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        ServerDiscoveryDocument doc = CreateDocument();
        EycActivationProofPayload payload = CreatePayload(doc, "eyc-root-1", s_now.AddMinutes(-5), s_now.AddDays(30));
        string token = EycActivationProofVerifier.CreateSignedProofBase64(payload, key);

        Dictionary<string, byte[]> trusted = new(StringComparer.Ordinal)
        {
            ["eyc-root-1"] = key.ExportSubjectPublicKeyInfo(),
        };

        bool ok = EycActivationProofVerifier.TryVerify(token, doc, trusted, s_now, out EycActivationProofPayload? verified);

        Assert.True(ok);
        Assert.NotNull(verified);
        Assert.Equal(doc.ServerId, verified.ServerId);
    }

    [Fact]
    public void TryVerify_TamperedWebSocketUrl_ReturnsFalse()
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        ServerDiscoveryDocument doc = CreateDocument();
        EycActivationProofPayload payload = CreatePayload(doc, "eyc-root-1", s_now.AddMinutes(-5), s_now.AddDays(30));
        string token = EycActivationProofVerifier.CreateSignedProofBase64(payload, key);
        doc.WebSocketUrl = "wss://evil.example.com/ws/";

        Dictionary<string, byte[]> trusted = new(StringComparer.Ordinal)
        {
            ["eyc-root-1"] = key.ExportSubjectPublicKeyInfo(),
        };

        bool ok = EycActivationProofVerifier.TryVerify(token, doc, trusted, s_now, out _);

        Assert.False(ok);
    }

    [Fact]
    public void TryVerify_ExpiredOrFutureProof_ReturnsFalse()
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        ServerDiscoveryDocument doc = CreateDocument();
        Dictionary<string, byte[]> trusted = new(StringComparer.Ordinal)
        {
            ["eyc-root-1"] = key.ExportSubjectPublicKeyInfo(),
        };

        EycActivationProofPayload expired = CreatePayload(doc, "eyc-root-1", s_now.AddDays(-10), s_now.AddMinutes(-1));
        string expiredToken = EycActivationProofVerifier.CreateSignedProofBase64(expired, key);
        Assert.False(EycActivationProofVerifier.TryVerify(expiredToken, doc, trusted, s_now, out _));

        EycActivationProofPayload future = CreatePayload(doc, "eyc-root-1", s_now.AddMinutes(5), s_now.AddDays(10));
        string futureToken = EycActivationProofVerifier.CreateSignedProofBase64(future, key);
        Assert.False(EycActivationProofVerifier.TryVerify(futureToken, doc, trusted, s_now, out _));
    }

    [Fact]
    public void TryVerify_UnknownKeyOrWrongKey_ReturnsFalse()
    {
        using ECDsa signingKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using ECDsa otherKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        ServerDiscoveryDocument doc = CreateDocument();
        EycActivationProofPayload payload = CreatePayload(doc, "eyc-root-1", s_now.AddMinutes(-5), s_now.AddDays(30));
        string token = EycActivationProofVerifier.CreateSignedProofBase64(payload, signingKey);

        Dictionary<string, byte[]> wrongKeyMap = new(StringComparer.Ordinal)
        {
            ["eyc-root-1"] = otherKey.ExportSubjectPublicKeyInfo(),
        };
        Assert.False(EycActivationProofVerifier.TryVerify(token, doc, wrongKeyMap, s_now, out _));

        Dictionary<string, byte[]> unknownKeyIdMap = new(StringComparer.Ordinal)
        {
            ["eyc-root-2"] = signingKey.ExportSubjectPublicKeyInfo(),
        };
        Assert.False(EycActivationProofVerifier.TryVerify(token, doc, unknownKeyIdMap, s_now, out _));
        Assert.False(EycActivationProofVerifier.TryVerify("not-valid-base64!", doc, wrongKeyMap, s_now, out _));
    }

    private static ServerDiscoveryDocument CreateDocument()
        => new()
        {
            ServerId = Guid.Parse("01930000-0000-7000-8000-000000000099"),
            ServerName = "EYC Main",
            WireProtocolVersion = WireProtocol.Version,
            WebSocketUrl = "wss://chat.eyc.vn/ws/",
            ServerPublicKeyHex = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
            AuthProviders = ["google"],
            EycActivationToken = "placeholder",
        };

    private static EycActivationProofPayload CreatePayload(
        ServerDiscoveryDocument doc,
        string keyId,
        DateTimeOffset notBefore,
        DateTimeOffset notAfter)
        => new()
        {
            Version = 1,
            ServerId = doc.ServerId,
            PublicHostname = "chat.eyc.vn",
            ServerPublicKeyHex = doc.ServerPublicKeyHex,
            WebSocketUrl = doc.WebSocketUrl,
            WireProtocolVersion = doc.WireProtocolVersion,
            NotBeforeUnixSeconds = notBefore.ToUnixTimeSeconds(),
            NotAfterUnixSeconds = notAfter.ToUnixTimeSeconds(),
            KeyId = keyId,
        };
}

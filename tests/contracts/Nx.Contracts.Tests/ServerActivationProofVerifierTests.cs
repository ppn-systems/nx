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

public sealed class ServerActivationProofVerifierTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void TryVerify_ValidEcdsaP256Proof_ReturnsTrue()
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        ServerDiscoveryDocument doc = CreateDocument();
        ServerActivationProofPayload payload = CreatePayload(doc, "nx-root-1", s_now.AddMinutes(-5), s_now.AddDays(30));
        string token = ServerActivationProofVerifier.CreateSignedProofBase64(payload, key);

        Dictionary<string, byte[]> trusted = new(StringComparer.Ordinal)
        {
            ["nx-root-1"] = key.ExportSubjectPublicKeyInfo(),
        };

        bool ok = ServerActivationProofVerifier.TryVerify(token, doc, trusted, s_now, out ServerActivationProofPayload? verified);

        Assert.True(ok);
        Assert.NotNull(verified);
        Assert.Equal(doc.ServerId, verified.ServerId);
    }

    [Fact]
    public void TryVerify_TamperedWebSocketUrl_ReturnsFalse()
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        ServerDiscoveryDocument doc = CreateDocument();
        ServerActivationProofPayload payload = CreatePayload(doc, "nx-root-1", s_now.AddMinutes(-5), s_now.AddDays(30));
        string token = ServerActivationProofVerifier.CreateSignedProofBase64(payload, key);
        doc.WebSocketUrl = "wss://evil.example.com/ws/";

        Dictionary<string, byte[]> trusted = new(StringComparer.Ordinal)
        {
            ["nx-root-1"] = key.ExportSubjectPublicKeyInfo(),
        };

        bool ok = ServerActivationProofVerifier.TryVerify(token, doc, trusted, s_now, out _);

        Assert.False(ok);
    }

    [Fact]
    public void TryVerify_ExpiredOrFutureProof_ReturnsFalse()
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        ServerDiscoveryDocument doc = CreateDocument();
        Dictionary<string, byte[]> trusted = new(StringComparer.Ordinal)
        {
            ["nx-root-1"] = key.ExportSubjectPublicKeyInfo(),
        };

        ServerActivationProofPayload expired = CreatePayload(doc, "nx-root-1", s_now.AddDays(-10), s_now.AddMinutes(-1));
        string expiredToken = ServerActivationProofVerifier.CreateSignedProofBase64(expired, key);
        Assert.False(ServerActivationProofVerifier.TryVerify(expiredToken, doc, trusted, s_now, out _));

        ServerActivationProofPayload future = CreatePayload(doc, "nx-root-1", s_now.AddMinutes(5), s_now.AddDays(10));
        string futureToken = ServerActivationProofVerifier.CreateSignedProofBase64(future, key);
        Assert.False(ServerActivationProofVerifier.TryVerify(futureToken, doc, trusted, s_now, out _));
    }

    [Fact]
    public void TryVerify_UnknownKeyOrWrongKey_ReturnsFalse()
    {
        using ECDsa signingKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using ECDsa otherKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        ServerDiscoveryDocument doc = CreateDocument();
        ServerActivationProofPayload payload = CreatePayload(doc, "nx-root-1", s_now.AddMinutes(-5), s_now.AddDays(30));
        string token = ServerActivationProofVerifier.CreateSignedProofBase64(payload, signingKey);

        Dictionary<string, byte[]> wrongKeyMap = new(StringComparer.Ordinal)
        {
            ["nx-root-1"] = otherKey.ExportSubjectPublicKeyInfo(),
        };
        Assert.False(ServerActivationProofVerifier.TryVerify(token, doc, wrongKeyMap, s_now, out _));

        Dictionary<string, byte[]> unknownKeyIdMap = new(StringComparer.Ordinal)
        {
            ["nx-root-2"] = signingKey.ExportSubjectPublicKeyInfo(),
        };
        Assert.False(ServerActivationProofVerifier.TryVerify(token, doc, unknownKeyIdMap, s_now, out _));
        Assert.False(ServerActivationProofVerifier.TryVerify("not-valid-base64!", doc, wrongKeyMap, s_now, out _));
    }

    private static ServerDiscoveryDocument CreateDocument()
        => new()
        {
            ServerId = Guid.Parse("01930000-0000-7000-8000-000000000099"),
            ServerName = "Nx Main",
            WireProtocolVersion = WireProtocol.Version,
            WebSocketUrl = "wss://chat.nx.local/ws/",
            ServerPublicKeyHex = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
            AuthProviders = ["google"],
            ActivationToken = "placeholder",
        };

    private static ServerActivationProofPayload CreatePayload(
        ServerDiscoveryDocument doc,
        string keyId,
        DateTimeOffset notBefore,
        DateTimeOffset notAfter)
        => new()
        {
            Version = 1,
            ServerId = doc.ServerId,
            PublicHostname = "chat.nx.local",
            ServerPublicKeyHex = doc.ServerPublicKeyHex,
            WebSocketUrl = doc.WebSocketUrl,
            WireProtocolVersion = doc.WireProtocolVersion,
            NotBeforeUnixSeconds = notBefore.ToUnixTimeSeconds(),
            NotAfterUnixSeconds = notAfter.ToUnixTimeSeconds(),
            KeyId = keyId,
        };
}

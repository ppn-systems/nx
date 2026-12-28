// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Updates;
using Xunit;

namespace Nx.UI.Tests.Updates;

public sealed class ReleaseManifestTests
{
    [Fact]
    public void ReleaseVersion_ComparesStablePrereleaseAndPrefixesCorrectly()
    {
        Assert.True(ReleaseVersion.TryParse("v1.2.3", out ReleaseVersion stable));
        Assert.True(ReleaseVersion.TryParse("1.2.3-rc.1+build.9", out ReleaseVersion rc));
        Assert.True(ReleaseVersion.TryParse("1.3.0", out ReleaseVersion newer));
        Assert.True(ReleaseVersion.TryParse("1.2", out ReleaseVersion twoPart));

        Assert.True(stable > rc);
        Assert.True(newer > stable);
        Assert.Equal("1.2.0", twoPart.ToString());
        Assert.False(ReleaseVersion.TryParse("not-a-version", out _));
    }

    [Fact]
    public void ReleaseManifestVerifier_VerifiesSignedManifestAndRejectsTampering()
    {
        using ECDsa ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        string spkiBase64 = Convert.ToBase64String(ecdsa.ExportSubjectPublicKeyInfo());

        ReleaseChannelManifest manifest = new()
        {
            SchemaVersion = 1,
            Brand = "sto",
            Channel = "stable",
            Version = "1.4.0",
            PublishedAtUtc = "2026-12-28T00:00:00Z",
            ReleaseNotesUrl = "https://github.com/ppn-systems/nx/releases/tag/v1.4.0",
            MinimumSupportedVersion = "1.2.0",
            Artifacts = new Dictionary<string, ReleaseArtifactEntry>(StringComparer.OrdinalIgnoreCase)
            {
                ["win-x64"] = new ReleaseArtifactEntry
                {
                    Url = "https://github.com/ppn-systems/nx/releases/download/v1.4.0/STO-1.4.0-windows-x64.zip",
                    Sha256 = new string('a', 64),
                    SizeBytes = 1024,
                    FileName = "STO-1.4.0-windows-x64.zip",
                },
            },
        };

        byte[] canonicalBytes = ReleaseManifestVerifier.ComputeCanonicalPayloadBytes(manifest);
        byte[] sigBytes = ecdsa.SignData(canonicalBytes, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        manifest.Signature = Convert.ToBase64String(sigBytes);

        string json = JsonSerializer.Serialize(manifest, ReleaseChannelManifestJsonContext.Default.ReleaseChannelManifest);

        bool valid = ReleaseManifestVerifier.TryDeserializeAndVerify(
            json,
            expectedBrandSlug: "sto",
            publicKeySpkiBase64: spkiBase64,
            out ReleaseChannelManifest? verified,
            out string? error);

        Assert.True(valid, error);
        Assert.NotNull(verified);
        Assert.Equal("1.4.0", verified.Version);

        string tamperedJson = json.Replace("1.4.0", "9.9.9", StringComparison.Ordinal);
        bool tamperedValid = ReleaseManifestVerifier.TryDeserializeAndVerify(
            tamperedJson,
            expectedBrandSlug: "sto",
            publicKeySpkiBase64: spkiBase64,
            out _,
            out _);

        Assert.False(tamperedValid);
    }

    [Fact]
    public void ReleaseManifestVerifier_RejectsNonHttpsUrls()
    {
        ReleaseChannelManifest manifest = new()
        {
            SchemaVersion = 1,
            Brand = "nx",
            Channel = "stable",
            Version = "1.0.1",
            Artifacts = new Dictionary<string, ReleaseArtifactEntry>(StringComparer.OrdinalIgnoreCase)
            {
                ["win-x64"] = new ReleaseArtifactEntry
                {
                    Url = "http://insecure.example.com/Nx.zip",
                    Sha256 = new string('b', 64),
                    SizeBytes = 42,
                    FileName = "Nx.zip",
                },
            },
        };

        string json = JsonSerializer.Serialize(manifest, ReleaseChannelManifestJsonContext.Default.ReleaseChannelManifest);
        bool valid = ReleaseManifestVerifier.TryDeserializeAndVerify(json, "nx", publicKeySpkiBase64: null, out _, out string? error);

        Assert.False(valid);
        Assert.Contains("HTTPS", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ComputeSha256HexAsync_ReturnsLowercaseHexDigest()
    {
        MemoryStream ms = new(Encoding.UTF8.GetBytes("nx-update"));
        await using (ms.ConfigureAwait(true))
        {
            string hex = await ReleaseManifestVerifier.ComputeSha256HexAsync(ms, CancellationToken.None).ConfigureAwait(true);
            Assert.Equal(64, hex.Length);
            Assert.True(ReleaseManifestVerifier.IsValidSha256Hex(hex));
        }
    }
}

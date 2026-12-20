// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Text guards for the Sidecar webhook hot path and its HTTP surface.</summary>
public sealed partial class SidecarWebhookStructureTests
{
    [GeneratedRegex(@"Map(Get|Post|Put|Delete|Patch|Methods)\(\s*""([^""]+)""", RegexOptions.CultureInvariant)]
    private static partial Regex MapRoute();

    private static string Read(string relative) => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative));

    private static IEnumerable<string> SidecarSources()
    {
        string root = Path.Combine(RepositoryLayout.Root, "satellites", "Nx.Sidecar");
        string sep = Path.DirectorySeparatorChar.ToString();
        return Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(sep + "obj" + sep, StringComparison.Ordinal) && !f.Contains(sep + "bin" + sep, StringComparison.Ordinal));
    }

    [Fact]
    public void WebhookEndpoint_DoesNotRentTheBodyBufferItself()
    {
        string text = Read("satellites/Nx.Sidecar/Endpoints/MessengerWebhookEndpoints.cs");
        Assert.Contains("MessengerWebhookBodyReader.ReadAsync", text, StringComparison.Ordinal);
        Assert.DoesNotContain("ArrayPool", text, StringComparison.Ordinal);
    }

    [Fact]
    public void SidecarArrayPoolReturns_AlwaysClearTheBuffer()
    {
        foreach (string file in SidecarSources())
        {
            string text = File.ReadAllText(file);
            Assert.DoesNotContain("Rent(MessengerMaxBodyBytes", text, StringComparison.Ordinal);

            int index = 0;
            while ((index = text.IndexOf("ArrayPool<byte>.Shared.Return(", index, StringComparison.Ordinal)) >= 0)
            {
                int end = text.IndexOf(';', index);
                string statement = text[index..end];
                Assert.True(statement.Contains("clearArray: true", StringComparison.Ordinal), $"{file}: Return without clearArray: true");
                index = end;
            }
        }
    }

    [Fact]
    public void SignatureVerifier_StaysFixedTimeAndAllocationFree()
    {
        string text = Read("satellites/Nx.Sidecar/Messenger/MessengerSignatureVerifier.cs");
        Assert.Contains("CryptographicOperations.FixedTimeEquals", text, StringComparison.Ordinal);
        Assert.Contains("stackalloc", text, StringComparison.Ordinal);
        foreach (string forbidden in new[] { "SequenceEqual", "string.Equals(", "HMACSHA256.HashData(", "SHA256.HashData(", "FromHexString(headerValue.AsSpan(Prefix.Length))" })
        {
            Assert.DoesNotContain(forbidden, text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Sidecar_MapsOnlyTheThreeAllowedSurfaces()
    {
        HashSet<string> allowed = new(StringComparer.Ordinal)
        {
            "/webhooks/facebook",
            "/storage/presign",
            "/storage/objects/{organizationId:guid}/{objectId:guid}",
            "/healthz",
        };
        HashSet<string> found = new(StringComparer.Ordinal);
        foreach (string file in SidecarSources())
        {
            foreach (Match m in MapRoute().Matches(File.ReadAllText(file)))
            {
                _ = found.Add(m.Groups[2].Value);
            }
        }

        Assert.NotEmpty(found);
        Assert.True(found.IsSubsetOf(allowed), "Unexpected routes: " + string.Join(", ", found.Except(allowed)));
    }
}

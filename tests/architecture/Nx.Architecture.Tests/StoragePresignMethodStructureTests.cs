// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Text guards for the presign method vocabulary, the ticket verifier and the upload request member read.</summary>
public sealed class StoragePresignMethodStructureTests
{
    private static string Read(string relative) => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative));

    private static IEnumerable<string> Sources(string relativeDirectory)
    {
        string root = Path.Combine(RepositoryLayout.Root, relativeDirectory);
        string sep = Path.DirectorySeparatorChar.ToString();
        return Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(sep + "obj" + sep, StringComparison.Ordinal) && !f.Contains(sep + "bin" + sep, StringComparison.Ordinal));
    }

    [Fact]
    public void PresignMethodLiterals_LiveOnlyInTheDomainPolicy()
    {
        string[] literals = ["\"PUT\"", "\"GET\"", "\"HEAD\"", "\"DELETE\""];
        string[] roots = ["server/Nx.Application/Storage", "server/Nx.Infrastructure/Storage", "satellites/Nx.Sidecar"];
        List<string> offenders = [];
        foreach (string file in roots.SelectMany(Sources))
        {
            string text = File.ReadAllText(file);
            foreach (string literal in literals)
            {
                if (text.Contains(literal, StringComparison.Ordinal))
                {
                    offenders.Add($"{Path.GetRelativePath(RepositoryLayout.Root, file)} contains {literal}");
                }
            }
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public void StoragePresignMethod_IsPureDomain()
    {
        string text = Read("server/Nx.Domain/Storage/StoragePresignMethod.cs");
        foreach (string member in new[] { "public const string Put", "public const string Get", "public const string Head", "public const string Delete", "IsKnown", "IsClientMethod" })
        {
            Assert.Contains(member, text, StringComparison.Ordinal);
        }

        foreach (string forbidden in new[] { "using Microsoft", "Nalix", "Nx.Infrastructure", "Nx.Application" })
        {
            Assert.DoesNotContain(forbidden, text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void TicketVerifier_DoesNotSplitTheDecodedPayload()
    {
        string text = Read("server/Nx.Infrastructure/Storage/HmacKeccakStorageTicketSigner.cs");
        Assert.DoesNotContain(".Split(", text, StringComparison.Ordinal);
        Assert.DoesNotContain("GetString(payloadSpan)", text, StringComparison.Ordinal);
        Assert.True(CountOccurrences(text, "new byte[32]") <= 1, "Only Sign may allocate a 32-byte tag array.");
    }

    [Fact]
    public void UploadRequest_ReadsTheCallerOncePerRoomScopedPath()
    {
        string text = Read("server/Nx.Application/Storage/StorageService.cs");
        Assert.Contains("roomScoped", text, StringComparison.Ordinal);
        Assert.Equal(1, CountOccurrences(text, "GetActiveCallerAsync"));
    }

    private static int CountOccurrences(string text, string needle)
    {
        int count = 0;
        int index = 0;
        while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }

        return count;
    }
}

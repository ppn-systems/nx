// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Keeps the batched permanent failure of pending outbound jobs on one database session.</summary>
public sealed class OutboundFailBatchingStructureTests
{
    private const string StoreFile = "server/Nx.Infrastructure/Persistence/Omnichannel/PostgresOutboundJobStore.cs";

    [Fact]
    public void PostgresOutboundJobStore_BatchedFailOpensOneSession()
    {
        string body = MethodBody(ReadRepositoryFile(StoreFile), "public async Task FailOutboundJobsAsync");

        int opens = Occurrences(body, "OrganizationDbSession") - Occurrences(body, "OrganizationDbSession session");
        Assert.True(opens == 1, $"{StoreFile}: FailOutboundJobsAsync must open exactly one session, found {opens}.");
        Assert.DoesNotContain("foreach", body, StringComparison.Ordinal);
        Assert.DoesNotContain("for (", body, StringComparison.Ordinal);
    }

    private static string ReadRepositoryFile(string relative)
        => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative.Replace('/', Path.DirectorySeparatorChar)));

    private static int Occurrences(string text, string needle)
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

    private static string MethodBody(string text, string signature)
    {
        int start = text.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, $"Method '{signature}' not found.");
        int open = text.IndexOf('{', start);
        int depth = 0;
        for (int i = open; i < text.Length; i++)
        {
            if (text[i] == '{')
            {
                depth++;
            }
            else if (text[i] == '}' && --depth == 0)
            {
                return text[open..(i + 1)];
            }
        }

        throw new InvalidOperationException($"Unbalanced braces after '{signature}'.");
    }
}

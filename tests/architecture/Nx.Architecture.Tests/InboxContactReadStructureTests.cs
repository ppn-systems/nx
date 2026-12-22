// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Pins the one-deferred-statement shape of the inbox contact profile read.</summary>
public sealed class InboxContactReadStructureTests
{
    private static string OmnichannelPersistence
        => Path.Combine(RepositoryLayout.Root, "server", "Nx.Infrastructure", "Persistence", "Omnichannel");

    [Fact]
    public void GetContactAsync_IsOneDeferredStatement()
    {
        string body = Body(File.ReadAllText(Path.Combine(OmnichannelPersistence, "PostgresInboxQueryStore.cs")), "GetContactAsync");

        Assert.Contains("OpenDeferredAsync", body, StringComparison.Ordinal);
        Assert.Contains("CreateFirstCommand(InboxQuerySql.GetContactProfile)", body, StringComparison.Ordinal);
        foreach (string forbidden in new[] { ".OpenAsync(", "ReadProfileAsync(", "ResolveAsync(", "new NpgsqlCommand(", "NpgsqlCommand " })
        {
            Assert.DoesNotContain(forbidden, body, StringComparison.Ordinal);
        }
    }

    private static bool IsMemberStart(string line)
        => line.StartsWith("    public ", StringComparison.Ordinal)
            || line.StartsWith("    private ", StringComparison.Ordinal)
            || line.StartsWith("    internal ", StringComparison.Ordinal);

    private static string Body(string source, string method)
    {
        string[] lines = source.Split('\n');
        int start = Array.FindIndex(lines, l => IsMemberStart(l) && l.Contains(method + "(", StringComparison.Ordinal));
        if (start < 0)
        {
            throw new InvalidOperationException($"Method {method} not found.");
        }

        int end = Array.FindIndex(lines, start + 1, IsMemberStart);
        return string.Join('\n', end < 0 ? lines[start..] : lines[start..end]);
    }
}

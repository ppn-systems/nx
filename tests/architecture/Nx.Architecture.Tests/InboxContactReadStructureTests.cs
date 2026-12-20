// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Pins the one-deferred-statement shape of the inbox contact profile read.</summary>
public sealed class InboxContactReadStructureTests
{
    private static Assembly Infrastructure
        => RepositoryLayout.Assemblies.Single(a => a.Project.AssemblyName == "Nx.Infrastructure").Assembly;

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

    [Fact]
    public void UpdateAndMerge_StillShareTheTransactionalProfileRead()
    {
        string source = File.ReadAllText(Path.Combine(OmnichannelPersistence, "PostgresInboxQueryStore.cs"));

        Assert.Contains("ReadProfileAsync(", Body(source, "UpdateContactAsync"), StringComparison.Ordinal);
        Assert.Contains("ReadProfileAsync(", Body(source, "TryMergeAsync"), StringComparison.Ordinal);
    }

    [Fact]
    public void GetContactProfile_FusesResolveAndConversationIds()
    {
        Type sql = Infrastructure.GetType("Nx.Infrastructure.Persistence.Omnichannel.InboxQuerySql", throwOnError: true)!;
        string profile = (string)sql.GetField("GetContactProfile", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!.GetValue(null)!;
        string resolve = (string)sql.GetField("ResolveContact", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!.GetValue(null)!;

        Assert.Contains("WITH RECURSIVE", profile, StringComparison.Ordinal);
        Assert.Contains("omni_conversation", profile, StringComparison.Ordinal);
        Assert.Contains("array_agg", profile, StringComparison.Ordinal);
        Assert.Contains("WITH RECURSIVE", resolve, StringComparison.Ordinal);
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

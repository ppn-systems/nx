// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Keeps the connection registry's member lookups on the organization-scoped index instead of a node-wide scan.</summary>
public sealed class ConnectionRegistryIndexStructureTests
{
    private static string ReadRegistry()
        => File.ReadAllText(Path.Combine(RepositoryLayout.Root, "server", "Nx.Handlers", "Session", "ConnectionRegistry.cs"));

    private static string ExtractBody(string source, string method)
    {
        int signature = source.IndexOf(" " + method + "(", StringComparison.Ordinal);
        Assert.True(signature >= 0, method + ": signature not found.");

        int open = source.IndexOf('{', signature);
        Assert.True(open >= 0, method + ": body not found.");

        int depth = 0;
        for (int i = open; i < source.Length; i++)
        {
            if (source[i] == '{')
            {
                depth++;
            }
            else if (source[i] == '}')
            {
                depth--;
                if (depth == 0)
                {
                    return source.Substring(open, i - open + 1);
                }
            }
        }

        throw new InvalidOperationException(method + ": unbalanced braces.");
    }

    [Fact]
    public void ConnectionRegistry_LookupMethodsDoNotScanAllStates()
    {
        string source = ReadRegistry();

        foreach (string method in new[] { "FindConnectionsByMember", "FindConnectionsByDeviceSession", "UpdateMemberPermissions" })
        {
            string body = ExtractBody(source, method);
            Assert.False(body.Contains("_states.Values", StringComparison.Ordinal), method + ": scans every connection state; use the member index.");
        }

        string find = ExtractBody(source, "FindConnectionsByMember");
        Assert.False(find.Contains("new List<", StringComparison.Ordinal), "FindConnectionsByMember: allocates a List per call.");
        Assert.False(find.Contains("[]", StringComparison.Ordinal), "FindConnectionsByMember: allocates a collection per call.");
    }
}

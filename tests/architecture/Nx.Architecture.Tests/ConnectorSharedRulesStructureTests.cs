// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Domain.Omnichannel;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Locks the one-transaction connector command claim.</summary>
public sealed class ConnectorSharedRulesStructureTests
{
    private const string StoreFile = "server/Nx.Infrastructure/Persistence/Omnichannel/PostgresConnectorCommandStore.cs";

    [Fact]
    public void ConnectorCommandStore_ClaimsAndExpiresInOneTransaction()
    {
        Assert.Null(typeof(IConnectorCommandStore).GetMethod("ExpireStaleConnectorCommandsAsync"));
        MethodInfo? claim = typeof(IConnectorCommandStore).GetMethod("ClaimConnectorCommandsAsync");
        Assert.NotNull(claim);
        Assert.Equal(typeof(Task<ConnectorCommandClaim>), claim.ReturnType);

        string body = MethodBody(ReadRepositoryFile(StoreFile), "public async Task<ConnectorCommandClaim> ClaimConnectorCommandsAsync");

        Assert.Contains("OmnichannelSql.ExpireStaleConnectorCommands", body, StringComparison.Ordinal);
        Assert.Contains("OmnichannelSql.ClaimConnectorCommands", body, StringComparison.Ordinal);
        int opens = Occurrences(body, "OrganizationDbSession") - Occurrences(body, "OrganizationDbSession session");
        Assert.True(opens == 1, $"{StoreFile}: ClaimConnectorCommandsAsync must open exactly one session, found {opens}.");
        Assert.DoesNotContain("foreach", body, StringComparison.Ordinal);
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

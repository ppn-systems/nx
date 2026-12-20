// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Domain.Identifiers;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Locks the batched permanent failure of the pending outbound jobs of a logged-out account.</summary>
public sealed class OutboundFailBatchingStructureTests
{
    // Where each connector's FailPendingAsync body lives (Messenger runs on the shared loop).
    private static readonly string[] s_senderFiles =
    [
        "satellites/Nx.Connector.Zalo/Outbound/ZaloOutboundSender.cs",
        "satellites/Nx.Satellites.Runtime/Outbound/OutboundDeliveryLoop.cs",
    ];

    // Where each connector records a single-job failure (Messenger goes through the shared ledger).
    private static readonly string[] s_failRecordingFiles =
    [
        "satellites/Nx.Connector.Zalo/Outbound/ZaloOutboundSender.cs",
        "satellites/Nx.Satellites.Runtime/Outbound/OutboundJobLedger.cs",
    ];

    private const string StoreFile = "server/Nx.Infrastructure/Persistence/Omnichannel/PostgresOutboundJobStore.cs";

    [Fact]
    public void OutboundJobStore_ExposesBatchedFailMethod()
    {
        MethodInfo? method = typeof(IOutboundJobStore).GetMethod("FailOutboundJobsAsync");

        Assert.NotNull(method);
        Type[] parameters = [.. method.GetParameters().Select(static p => p.ParameterType)];
        Assert.Equal(
            [typeof(OrganizationId), typeof(IReadOnlyCollection<Guid>), typeof(string), typeof(System.Threading.CancellationToken)],
            parameters);
    }

    [Fact]
    public void ConnectorFailPending_DoesNotLoopOverPerJobFailCalls()
    {
        foreach (string file in s_senderFiles)
        {
            string body = MethodBody(ReadRepositoryFile(file), "public async Task FailPendingAsync");

            Assert.True(body.Contains("FailOutboundJobsAsync(", StringComparison.Ordinal), $"{file}: FailPendingAsync must call FailOutboundJobsAsync.");
            foreach (string forbidden in new[] { "foreach", "for (", "FailAsync(", "FailOutboundJobAsync(" })
            {
                Assert.False(body.Contains(forbidden, StringComparison.Ordinal), $"{file}: FailPendingAsync must not contain '{forbidden}'.");
            }
        }
    }

    [Fact]
    public void ConnectorSenders_CallSingleJobFailOnlyThroughFailAsync()
    {
        foreach (string file in s_failRecordingFiles)
        {
            string text = ReadRepositoryFile(file);
            int count = Occurrences(text, "FailOutboundJobAsync(");

            Assert.True(count == 1, $"{file}: expected exactly one FailOutboundJobAsync( call site (inside FailAsync), found {count}.");
        }
    }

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

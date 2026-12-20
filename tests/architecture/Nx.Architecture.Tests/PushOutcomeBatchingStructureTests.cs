// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Nx.Abstractions.Persistence.Push;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Structural guard: push outcomes are persisted by the worker in one batched port call, never per job by the dispatcher.</summary>
public sealed partial class PushOutcomeBatchingStructureTests
{
    private static readonly string[] s_removedPortMethods =
    [
        "MarkPushJobSentAsync", "MarkPushJobNoDeviceAsync", "RetryPushJobAsync", "FailPushJobAsync", "InvalidateDeviceAsync",
    ];

    [Fact]
    public void Port_HasBatchMethod_AndNoPerRowMethods()
    {
        string[] names = [.. typeof(IPushDeliveryStore).GetMethods().Select(static m => m.Name)];

        Assert.Contains("RecordPushOutcomesAsync", names);
        foreach (string removed in s_removedPortMethods)
        {
            Assert.DoesNotContain(removed, names);
        }
    }

    [Fact]
    public void Dispatcher_DoesNotPersist()
    {
        string text = Read("satellites/Nx.FCM/Delivery/PushDispatcher.cs");

        Assert.DoesNotContain("IPushDeliveryStore", text, StringComparison.Ordinal);
        Assert.DoesNotContain("_store", text, StringComparison.Ordinal);
        Assert.DoesNotContain("this.store", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Worker_RecordsOutcomesAtExactlyOneCallSite()
    {
        string text = Read("satellites/Nx.FCM/Delivery/PushWorker.cs");

        Assert.Equal(1, CallSite().Count(text));
        Assert.DoesNotContain("MarkPushJob", text, StringComparison.Ordinal);
    }

    [Fact]
    public void PushSql_HasOnlyBatchStatements()
    {
        string text = Read("server/Nx.Infrastructure/Persistence/Push/PushSql.cs");

        Assert.DoesNotContain("MarkPushJobSent ", text, StringComparison.Ordinal);
        Assert.DoesNotContain("MarkPushJobTerminal ", text, StringComparison.Ordinal);
        Assert.DoesNotContain("RetryPushJob ", text, StringComparison.Ordinal);
        Assert.DoesNotContain("const string InvalidateDevice =", text, StringComparison.Ordinal);
        Assert.Contains("MarkPushJobsSent", text, StringComparison.Ordinal);
        Assert.Contains("MarkPushJobsTerminal", text, StringComparison.Ordinal);
        Assert.Contains("RetryPushJobs", text, StringComparison.Ordinal);
        Assert.Contains("const string InvalidateDevices =", text, StringComparison.Ordinal);
    }

    [Fact]
    public void FcmSatellite_OnlyCompositionRoot_ReferencesInfrastructure()
    {
        string root = Path.Combine(RepositoryLayout.Root, "satellites", "Nx.FCM");
        foreach (string file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                || file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            {
                continue;
            }

            if (string.Equals(Path.GetFileName(file), "Program.cs", StringComparison.Ordinal))
            {
                continue; // composition root wires PostgresPushDeliveryStore
            }

            Assert.DoesNotContain("Nx.Infrastructure", File.ReadAllText(file), StringComparison.Ordinal);
        }
    }

    [GeneratedRegex(@"\.RecordPushOutcomesAsync\(", RegexOptions.CultureInvariant)]
    private static partial Regex CallSite();

    private static string Read(string relative)
        => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative.Replace('/', Path.DirectorySeparatorChar)));
}

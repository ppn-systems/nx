// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using Nx.Abstractions.Persistence.Push;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Structural guard: the push delivery port stays batched and the FCM satellite reaches Infrastructure only at its composition root.</summary>
public sealed class PushOutcomeBatchingStructureTests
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
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Reflection;
using Nx.Abstractions.Persistence.Push;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Keeps the push satellite free of a local retry policy and the maintenance sweep at one store round trip.</summary>
public sealed class PushDeliveryPolicyStructureTests
{
    private static string Read(string relative)
        => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative.Replace('/', Path.DirectorySeparatorChar)));

    [Fact]
    public void Satellite_HasNoLocalRetryPolicyOrOutcomeEnum()
    {
        Assert.False(File.Exists(Path.Combine(RepositoryLayout.Root, "satellites", "Nx.FCM", "Delivery", "PushRetryPolicy.cs")));
        string root = Path.Combine(RepositoryLayout.Root, "satellites", "Nx.FCM");
        foreach (string file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                || file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            {
                continue;
            }

            string text = File.ReadAllText(file);
            Assert.DoesNotContain("enum PushOutcome", text, StringComparison.Ordinal);
            Assert.DoesNotContain("PushRetryPolicy", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Port_HasOneRecoveryMethod_AndWorkerCallsItOnce()
    {
        MethodInfo[] methods = typeof(IPushDeliveryStore).GetMethods();
        Assert.Contains(methods, m => m.Name == "RecoverPushJobsAsync");
        Assert.DoesNotContain(methods, m => m.Name == "ReleaseStaleClaimsAsync");
        Assert.DoesNotContain(methods, m => m.Name == "ExpireStalePushJobsAsync");

        string worker = Read("satellites/Nx.FCM/Delivery/PushWorker.cs");
        int start = worker.IndexOf("ProcessOrganizationAsync(", StringComparison.Ordinal);
        Assert.True(start >= 0);
        int end = worker.IndexOf("private async", start, StringComparison.Ordinal);
        Assert.True(end > start);
        string body = worker[start..end];
        Assert.Equal(1, CountOf(body, "RecoverPushJobsAsync("));
        Assert.Equal(1, CountOf(body, "ClaimPushJobsAsync("));
        Assert.DoesNotContain("ReleaseStaleClaims", body, StringComparison.Ordinal);
        Assert.DoesNotContain("ExpireStale", body, StringComparison.Ordinal);
    }

    private static int CountOf(string text, string needle)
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

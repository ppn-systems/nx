// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Push;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Keeps the push delivery decision in a pure Domain policy and the maintenance sweep at one store round trip.</summary>
public sealed class PushDeliveryPolicyStructureTests
{
    private static string Read(string relative)
        => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative.Replace('/', Path.DirectorySeparatorChar)));

    private static bool IsAsync(Type ret)
        => ret == typeof(Task) || ret == typeof(ValueTask)
            || (ret.IsGenericType && (ret.GetGenericTypeDefinition() == typeof(Task<>) || ret.GetGenericTypeDefinition() == typeof(ValueTask<>)));

    [Fact]
    public void PushDeliveryPolicy_IsAPureStaticDomainPolicy()
    {
        Assembly domain = RepositoryLayout.Assemblies.Single(pair => pair.Project.AssemblyName == "Nx.Domain").Assembly;
        Type? type = domain.GetType("Nx.Domain.Push.PushDeliveryPolicy");
        Assert.NotNull(type);
        Assert.True(type.IsAbstract && type.IsSealed, "PushDeliveryPolicy must be a static class.");

        MethodInfo[] methods = type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly);
        Assert.Contains(methods, m => m.Name == "Decide");
        Assert.Contains(methods, m => m.Name == "NextDelay");
        foreach (MethodInfo method in methods)
        {
            Assert.False(IsAsync(method.ReturnType), $"{method.Name} must not be asynchronous.");
            Assert.DoesNotContain(method.GetParameters(), p => p.ParameterType == typeof(CancellationToken) || p.ParameterType == typeof(TimeProvider));
        }
    }

    [Fact]
    public void Dispatcher_DelegatesTheDecisionToTheDomainPolicy()
    {
        string text = Read("satellites/Nx.FCM/Delivery/PushDispatcher.cs");
        Assert.Contains("PushDeliveryPolicy.Decide(", text, StringComparison.Ordinal);
        foreach (string forbidden in new[] { "PushRetryPolicy", "bool accepted", "bool retry", "bool rejected", "\"retries_exhausted\"", "\"rejected\"", "\"all_tokens_invalid\"", "\"no_device\"", "\"provider_disabled\"" })
        {
            Assert.DoesNotContain(forbidden, text, StringComparison.Ordinal);
        }
    }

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
    public void PushSql_DerivesBudgetAndCodesFromTheDomain()
    {
        string sql = Read("server/Nx.Infrastructure/Persistence/Push/PushSql.cs");
        Assert.DoesNotContain("attempts >= 5", sql, StringComparison.Ordinal);
        foreach (string literal in new[] { "'retries_exhausted'", "'stale_claim'", "'expired'" })
        {
            Assert.DoesNotContain(literal, sql, StringComparison.Ordinal);
        }

        foreach (string required in new[] { "PushDeliveryFailureCodes.RetriesExhausted", "PushDeliveryFailureCodes.StaleClaim", "PushDeliveryFailureCodes.Expired", "attempts >= $3::int" })
        {
            Assert.Contains(required, sql, StringComparison.Ordinal);
        }

        Assert.Contains("PushDeliveryPolicy.MaxAttempts", Read("server/Nx.Infrastructure/Persistence/Push/PostgresPushDeliveryStore.cs"), StringComparison.Ordinal);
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

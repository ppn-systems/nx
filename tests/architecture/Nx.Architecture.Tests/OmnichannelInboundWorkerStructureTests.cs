// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// Enforces the split of the omnichannel inbound pipeline: the worker owns only the listen/sweep/claim loop and
/// <c>InboundEventProcessor</c> owns event processing.
/// </summary>
public sealed class OmnichannelInboundWorkerStructureTests
{
    private const string OmnichannelNamespace = "Nx.Host.Omnichannel";

    private static string OmnichannelFolder => Path.Combine(RepositoryLayout.Root, "server", "Nx.Host", "Omnichannel");

    private static Assembly HostAssembly
        => RepositoryLayout.Assemblies.Single(a => a.Project.AssemblyName == "Nx.Host").Assembly;

    [Fact]
    public void InboundWorker_IsTheLoopOnly()
    {
        string file = Path.Combine(OmnichannelFolder, "OmnichannelInboundWorker.cs");
        Assert.True(File.Exists(file), "OmnichannelInboundWorker.cs must exist.");

        int lines = File.ReadLines(file).Count();
        Assert.True(lines <= 200, $"OmnichannelInboundWorker.cs has {lines} lines (max 200).");

        string text = File.ReadAllText(file);
        string[] forbidden =
        [
            "ZaloInboundTranslator",
            "ApplyInboundMessageAsync",
            "PublishChannelMessageAsync",
            "GetMediaObjectAsync",
            "MarkRecalledByProviderIdAsync",
            "RouteConversationAsync",
        ];
        foreach (string word in forbidden)
        {
            Assert.DoesNotContain(word, text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void InboundWorker_PublicConstructorSurface_IsUnchanged()
    {
        Type worker = HostAssembly.GetType($"{OmnichannelNamespace}.OmnichannelInboundWorker", throwOnError: true)!;

        ConstructorInfo[] constructors = worker.GetConstructors(BindingFlags.Public | BindingFlags.Instance);
        ConstructorInfo constructor = Assert.Single(constructors);
        ParameterInfo[] parameters = constructor.GetParameters();
        Assert.Equal(14, parameters.Length);
        Assert.True(parameters[12].IsOptional, "routing must stay optional.");
        Assert.True(parameters[13].IsOptional, "inbox must stay optional.");
        Assert.Equal("routing", parameters[12].Name);
        Assert.Equal("inbox", parameters[13].Name);
        Assert.All(parameters.Take(12), p => Assert.False(p.IsOptional, $"{p.Name} must stay required."));

        List<string> methods =
        [
            .. worker
                .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Select(m => m.Name)
                .OrderBy(n => n, StringComparer.Ordinal),
        ];
        Assert.Equal(["Dispose", "ProcessOrganizationAsync", "RunAsync", "SweepAsync"], methods);
    }

    [Fact]
    public void InboundEventProcessor_DoesNotOwnTheLoop()
    {
        string file = Path.Combine(OmnichannelFolder, "InboundEventProcessor.cs");
        Assert.True(File.Exists(file), "InboundEventProcessor.cs must exist.");

        int lines = File.ReadLines(file).Count();
        Assert.True(lines <= 300, $"InboundEventProcessor.cs has {lines} lines (max 300).");

        string text = File.ReadAllText(file);
        string[] forbidden = ["PeriodicTimer", "IPostgresNotificationListener", "ClaimInboundEventsAsync", "SemaphoreSlim"];
        foreach (string word in forbidden)
        {
            Assert.DoesNotContain(word, text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void OmnichannelInboundTypes_HaveNoNxAdminOrCorePrefix()
    {
        List<string> names =
        [
            .. HostAssembly
                .GetTypes()
                .Where(t => string.Equals(t.Namespace, OmnichannelNamespace, StringComparison.Ordinal))
                .Select(t => t.Name),
        ];
        Assert.NotEmpty(names);

        foreach (string name in names)
        {
            Assert.False(name.StartsWith("Nx", StringComparison.Ordinal), $"{name} must not start with Nx.");
            Assert.DoesNotContain("Admin", name, StringComparison.Ordinal);
            Assert.DoesNotContain("Core", name, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void InboundRetryPolicy_IsPure()
    {
        string file = Path.Combine(OmnichannelFolder, "InboundRetryPolicy.cs");
        Assert.True(File.Exists(file), "InboundRetryPolicy.cs must exist.");

        int lines = File.ReadLines(file).Count();
        Assert.True(lines <= 90, $"InboundRetryPolicy.cs has {lines} lines (max 90).");

        string text = File.ReadAllText(file);
        foreach (string word in new[] { "Npgsql", "ILogger", "DateTime.", "System.Security.Cryptography" })
        {
            Assert.DoesNotContain(word, text, StringComparison.Ordinal);
        }
    }
}

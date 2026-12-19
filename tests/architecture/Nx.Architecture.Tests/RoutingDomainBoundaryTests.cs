// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Keeps the automatic-routing eligibility rules in the pure Domain policy and the Domain free of outward dependencies.</summary>
public sealed class RoutingDomainBoundaryTests
{
    private static readonly string[] s_ruleMethods =
    [
        "TryResolveOnlineOnly",
        "OrderPool",
        "PickSticky",
        "FilterUnderUnrepliedCap",
        "ApplyPresence",
        "IsStalled",
        "AnyOnline",
    ];

    private static string EnginePath
        => Path.Combine(RepositoryLayout.Root, "server", "Nx.Application", "Omnichannel", "Routing", "RoutingEngine.cs");

    [Fact]
    public void RoutingEligibility_IsPureStaticDomainPolicy()
    {
        Assembly domain = RepositoryLayout.Assemblies.Single(pair => pair.Project.AssemblyName == "Nx.Domain").Assembly;
        Type? type = domain.GetType("Nx.Domain.Omnichannel.Routing.RoutingEligibility");

        Assert.NotNull(type);
        Assert.True(type.IsAbstract && type.IsSealed, "RoutingEligibility must be a static class.");
        foreach (MethodInfo method in type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
        {
            Type ret = method.ReturnType;
            bool async = ret == typeof(Task) || ret == typeof(ValueTask)
                || (ret.IsGenericType && (ret.GetGenericTypeDefinition() == typeof(Task<>) || ret.GetGenericTypeDefinition() == typeof(ValueTask<>)));
            Assert.False(async, $"{method.Name} must not be asynchronous.");
            Assert.DoesNotContain(method.GetParameters(), static p => p.ParameterType == typeof(CancellationToken));
        }
    }

    [Fact]
    public void DomainAssembly_ReferencesNoOtherNxLayer()
    {
        Assembly domain = RepositoryLayout.Assemblies.Single(pair => pair.Project.AssemblyName == "Nx.Domain").Assembly;
        string[] nx = [.. domain.GetReferencedAssemblies()
            .Select(static a => a.Name ?? string.Empty)
            .Where(static n => n.StartsWith("Nx.", StringComparison.Ordinal))];

        Assert.All(nx, static n => Assert.StartsWith("Nx.Contracts.", n, StringComparison.Ordinal));
    }

    [Fact]
    public void RoutingEngine_DoesNotReimplementEligibilityRules()
    {
        string text = File.ReadAllText(EnginePath);
        string[] forbidden =
        [
            "WorkingHoursCalculator",
            "OffHoursPolicy",
            "AgentAvailability.Locked",
            "OnlinePolicy.PreferOnline",
            ".Sort(",
            "SortOrder",
            "Unreplied <",
        ];

        foreach (string token in forbidden)
        {
            Assert.DoesNotContain(token, text, StringComparison.Ordinal);
        }

        Assert.Contains("RoutingEligibility.", text, StringComparison.Ordinal);
    }

    [Fact]
    public void RoutingEligibilityRules_LiveOnlyInDomain()
    {
        string root = Path.Combine(RepositoryLayout.Root, "server", "Nx.Application");
        foreach (string file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                || file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            {
                continue;
            }

            string text = File.ReadAllText(file);
            foreach (string name in s_ruleMethods)
            {
                Assert.False(
                    Regex.IsMatch(text, @"(?m)^\s*(?:(?:public|private|internal|protected|static|async)\s+)+[\w<>\[\],?.]+\s+" + name + @"\s*[(<]"),
                    $"{RepositoryLayout.Relative(file)} declares rule method {name}; it belongs in RoutingEligibility.");
            }
        }
    }
}

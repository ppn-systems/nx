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

/// <summary>Keeps the routing-settings admin rules in the pure Domain policy and out of the application service.</summary>
public sealed partial class RoutingSettingsRulesBoundaryTests
{
    private static string ServicePath
        => Path.Combine(RepositoryLayout.Root, "server", "Nx.Application", "Omnichannel", "Routing", "RoutingSettingsService.cs");

    [GeneratedRegex(@"(?m)^\s*(?:(?:public|private|internal|protected|static)\s+)+[\w<>\[\],?.]+\s+(?:Validate|IsValid)\s*\([^)]*\b(?:RoutingSettings|SetRoutingSettingsCommand)\b")]
    private static partial Regex RuleMethodDeclaration();

    [GeneratedRegex(@"\bconst\s+int\s+(?:MaxAgents|MaxWorkingDays|MaxWeight|MaxEscalationMinutes|MaxEscalationAgents)\b")]
    private static partial Regex LimitConstantDeclaration();

    [Fact]
    public void RoutingSettingsRules_IsPureStaticDomainPolicy()
    {
        Assembly domain = RepositoryLayout.Assemblies.Single(pair => pair.Project.AssemblyName == "Nx.Domain").Assembly;
        Type? type = domain.GetType("Nx.Domain.Omnichannel.Routing.RoutingSettingsRules");

        Assert.NotNull(type);
        Assert.True(type.IsAbstract && type.IsSealed, "RoutingSettingsRules must be a static class.");
        MethodInfo[] methods = type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly);
        Assert.Contains(methods, static m => m.Name == "IsValid");
        foreach (MethodInfo method in methods)
        {
            Type ret = method.ReturnType;
            bool async = ret == typeof(Task) || ret == typeof(ValueTask)
                || (ret.IsGenericType && (ret.GetGenericTypeDefinition() == typeof(Task<>) || ret.GetGenericTypeDefinition() == typeof(ValueTask<>)));
            Assert.False(async, $"{method.Name} must not be asynchronous.");
            Assert.DoesNotContain(method.GetParameters(), static p => p.ParameterType == typeof(CancellationToken));
        }
    }

    [Fact]
    public void RoutingSettingsService_DoesNotReimplementSettingsRules()
    {
        string text = File.ReadAllText(ServicePath);
        string[] forbidden =
        [
            "Enum.IsDefined",
            "MaxWeight",
            "MaxAgents",
            "MaxWorkingDays",
            "MaxEscalation",
            "10_000",
            "UtcOffsetMinutes",
            "StartMinute",
            "static OpStatus Validate",
        ];

        Assert.Contains("RoutingSettingsRules.IsValid", text, StringComparison.Ordinal);
        foreach (string token in forbidden)
        {
            Assert.DoesNotContain(token, text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void RoutingSettingsRules_AreDeclaredOnlyInDomain()
    {
        string root = Path.Combine(RepositoryLayout.Root, "server", "Nx.Application");
        string sep = Path.DirectorySeparatorChar.ToString();
        foreach (string file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{sep}obj{sep}", StringComparison.Ordinal) || file.Contains($"{sep}bin{sep}", StringComparison.Ordinal))
            {
                continue;
            }

            string text = File.ReadAllText(file);
            Assert.False(
                RuleMethodDeclaration().IsMatch(text),
                $"{RepositoryLayout.Relative(file)} declares a routing-settings rule method; it belongs in RoutingSettingsRules.");

            if (file.Contains($"{sep}Routing{sep}", StringComparison.Ordinal))
            {
                Assert.False(
                    LimitConstantDeclaration().IsMatch(text),
                    $"{RepositoryLayout.Relative(file)} declares a routing-settings limit; it belongs in RoutingSettingsRules.");
            }
        }
    }
}

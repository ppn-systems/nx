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

/// <summary>Keeps the contact merge-chain rule in the pure Domain policy, the one SQL statement and the in-memory double.</summary>
public sealed partial class ContactMergeChainStructureTests
{
    [GeneratedRegex(@"depth\s*<\s*\d")]
    private static partial Regex NumericDepthCap();

    [GeneratedRegex(@"WITH RECURSIVE")]
    private static partial Regex RecursiveStatement();

    [GeneratedRegex(@"while\s*\(\s*_merged")]
    private static partial Regex UnboundedWalk();

    private static Type PolicyType
        => RepositoryLayout.Assemblies.Single(pair => pair.Project.AssemblyName == "Nx.Domain").Assembly
            .GetType("Nx.Domain.Omnichannel.Inbox.ContactMergeChainPolicy", throwOnError: true)!;

    private static string SqlSourcePath
        => Path.Combine(RepositoryLayout.Root, "server", "Nx.Infrastructure", "Persistence", "Omnichannel", "InboxQuerySql.cs");

    [Fact]
    public void ContactMergeChainPolicy_IsPureStaticDomainPolicy()
    {
        Type type = PolicyType;

        Assert.True(type.IsAbstract && type.IsSealed, "ContactMergeChainPolicy must be a static class.");
        foreach (MethodInfo method in type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
        {
            Type ret = method.ReturnType;
            bool async = ret == typeof(Task) || ret == typeof(ValueTask)
                || (ret.IsGenericType && (ret.GetGenericTypeDefinition() == typeof(Task<>) || ret.GetGenericTypeDefinition() == typeof(ValueTask<>)));
            Assert.False(async, $"{method.Name} must not be asynchronous.");
            Assert.DoesNotContain(method.GetParameters(), static p => p.ParameterType == typeof(CancellationToken));
        }

        MethodInfo? resolve = type.GetMethod("ResolveRoot", BindingFlags.Public | BindingFlags.Static);
        Assert.NotNull(resolve);
        Assert.Equal(typeof(Guid?), resolve.ReturnType);
    }

    [Fact]
    public void SqlCap_IsDerivedFromThePolicyConstant()
    {
        Assembly infrastructure = RepositoryLayout.Assemblies.Single(a => a.Project.AssemblyName == "Nx.Infrastructure").Assembly;
        Type sql = infrastructure.GetType("Nx.Infrastructure.Persistence.Omnichannel.InboxQuerySql", throwOnError: true)!;
        object cap = PolicyType.GetField("MaxHops")!.GetRawConstantValue()!;
        string expected = "chain.depth < " + cap;

        foreach (string name in new[] { "ResolveContact", "GetContactProfile", "ResolveContacts" })
        {
            string text = (string)sql.GetField(name, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!.GetValue(null)!;
            Assert.Contains(expected, text, StringComparison.Ordinal);
        }

        string source = File.ReadAllText(SqlSourcePath);
        Assert.False(NumericDepthCap().IsMatch(source), "InboxQuerySql.cs must not hard-code a numeric depth cap.");
        Assert.Equal(2, RecursiveStatement().Count(source));
    }

    [Fact]
    public void MergeChainWalk_IsNotReimplementedOutsideDomainSqlAndTheTestDouble()
    {
        foreach (string project in new[] { "Nx.Application", "Nx.Handlers" })
        {
            string root = Path.Combine(RepositoryLayout.Root, "server", project);
            foreach (string file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                string relative = Path.GetRelativePath(root, file);
                if (relative.StartsWith("obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                    || relative.StartsWith("bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                {
                    continue;
                }

                string text = File.ReadAllText(file);
                foreach (string forbidden in new[] { "merged_into", "MergedInto", "ResolveRoot(" })
                {
                    Assert.False(text.Contains(forbidden, StringComparison.OrdinalIgnoreCase), $"{file} must not contain '{forbidden}'.");
                }
            }
        }
    }

    [Fact]
    public void InMemoryInboxQueryStore_UsesThePolicyAndHasNoUnboundedWalk()
    {
        string text = File.ReadAllText(Path.Combine(RepositoryLayout.Root, "tests", "server", "Nx.Server.TestDoubles", "InMemoryInboxQueryStore.cs"));

        Assert.Contains("ContactMergeChainPolicy.ResolveRoot(", text, StringComparison.Ordinal);
        Assert.False(UnboundedWalk().IsMatch(text), "The in-memory double must not walk merge pointers in an unbounded loop.");
    }
}

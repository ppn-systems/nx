// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Keeps message edit and recall rules in the pure Domain <c>MessageMutationPolicy</c>.</summary>
public sealed class MessageMutationBoundaryTests
{
    private const string PostgresStore = "server/Nx.Infrastructure/Persistence/Chat/PostgresMessageMutationStore.cs";
    private const string Double = "tests/server/Nx.Server.TestDoubles/InMemoryChatStore.MessageActions.cs";
    private const string PolicyFile = "server/Nx.Domain/Chat/MessageMutationPolicy.cs";

    private static string Read(string relative)
        => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative.Replace('/', Path.DirectorySeparatorChar)));

    private static void AssertDecidesThroughPolicy(string text, string[] forbidden)
    {
        Assert.Contains("MessageMutationPolicy.DecideEdit(", text, StringComparison.Ordinal);
        Assert.Contains("MessageMutationPolicy.DecideRecall(", text, StringComparison.Ordinal);
        foreach (string token in forbidden)
        {
            Assert.DoesNotContain(token, text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void MessageMutationPolicy_IsStaticPureDomainType()
    {
        Assembly domain = RepositoryLayout.Assemblies.Single(pair => pair.Project.AssemblyName == "Nx.Domain").Assembly;
        Type? type = domain.GetType("Nx.Domain.Chat.MessageMutationPolicy");

        Assert.NotNull(type);
        Assert.True(type.IsAbstract && type.IsSealed);
        foreach (MethodInfo method in type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
        {
            Type ret = method.ReturnType;
            bool async = ret == typeof(Task) || ret == typeof(ValueTask)
                || (ret.IsGenericType && (ret.GetGenericTypeDefinition() == typeof(Task<>) || ret.GetGenericTypeDefinition() == typeof(ValueTask<>)));
            Assert.False(async, method.Name + " must not be asynchronous.");
            Assert.DoesNotContain(method.GetParameters(), static p => p.ParameterType == typeof(CancellationToken));
        }

        string text = Read(PolicyFile);
        foreach (string token in new[] { "Npgsql", "System.IO", "Task", "CancellationToken", "ILogger", "TimeProvider", "UtcNow" })
        {
            Assert.DoesNotContain(token, text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void RoomMessageActionService_ConsultsPolicy()
    {
        string text = Read("server/Nx.Application/Chat/RoomMessageActionService.cs");
        Assert.Contains("MessageMutationPolicy.CanAttemptRecall(", text, StringComparison.Ordinal);
        Assert.DoesNotContain("!canRecallOwn && !canRemoveOthers", text, StringComparison.Ordinal);
        Assert.DoesNotContain("DecideEdit", text, StringComparison.Ordinal);
        Assert.DoesNotContain("DecideRecall", text, StringComparison.Ordinal);
    }

    [Fact]
    public void PostgresMutationStore_DecidesThroughPolicy()
        => AssertDecidesThroughPolicy(
            Read(PostgresStore),
            ["withinWindow", "locked.RecalledAt is not null", "MessageMutationStatus.WindowExpired", "MessageMutationStatus.NotAuthor", "MessageMutationStatus.NotEditable"]);

    [Fact]
    public void InMemoryChatStore_DecidesThroughPolicy()
        => AssertDecidesThroughPolicy(
            Read(Double),
            ["withinWindow", "current.RecalledAt is not null", "MessageMutationStatus.WindowExpired", "MessageMutationStatus.NotAuthor", "MessageMutationStatus.NotEditable"]);

    [Fact]
    public void MutationRules_LiveOnlyInDomain()
    {
        string root = RepositoryLayout.Root;
        foreach (string dir in new[] { "server/Nx.Application", "server/Nx.Infrastructure" })
        {
            foreach (string file in Directory.EnumerateFiles(Path.Combine(root, dir), "*.cs", SearchOption.AllDirectories))
            {
                string text = File.ReadAllText(file);
                Assert.DoesNotContain(" DecideEdit(", text.Replace("MessageMutationPolicy.DecideEdit(", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
                Assert.DoesNotContain(" DecideRecall(", text.Replace("MessageMutationPolicy.DecideRecall(", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
            }
        }

        string policy = Path.GetFullPath(Path.Combine(root, PolicyFile.Replace('/', Path.DirectorySeparatorChar)));
        foreach (string dir in new[] { "server", "tests/server/Nx.Server.TestDoubles" })
        {
            foreach (string file in Directory.EnumerateFiles(Path.Combine(root, dir), "*.cs", SearchOption.AllDirectories))
            {
                if (string.Equals(Path.GetFullPath(file), policy, StringComparison.Ordinal))
                {
                    continue;
                }

                Assert.DoesNotContain("<= authorWindow", File.ReadAllText(file), StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void MessageMutationStatus_LivesInDomain()
    {
        Assembly domain = RepositoryLayout.Assemblies.Single(pair => pair.Project.AssemblyName == "Nx.Domain").Assembly;
        Assert.NotNull(domain.GetType("Nx.Domain.Chat.MessageMutationStatus"));
    }
}

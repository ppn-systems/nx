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
    private const string PolicyFile = "server/Nx.Domain/Chat/MessageMutationPolicy.cs";

    private static string Read(string relative)
        => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative.Replace('/', Path.DirectorySeparatorChar)));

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
}

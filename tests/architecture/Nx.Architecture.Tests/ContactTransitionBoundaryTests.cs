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

/// <summary>Keeps friend-request and room-invitation transition rules in pure Domain policies.</summary>
public sealed class ContactTransitionBoundaryTests
{
    [Theory]
    [InlineData("Nx.Domain.Chat.FriendRequestTransitions")]
    [InlineData("Nx.Domain.Chat.RoomInvitationTransitions")]
    public void TransitionPolicies_AreStaticDomainTypes(string typeName)
    {
        Assembly domain = RepositoryLayout.Assemblies.Single(pair => pair.Project.AssemblyName == "Nx.Domain").Assembly;
        Type? type = domain.GetType(typeName);

        Assert.NotNull(type);
        Assert.True(type.IsAbstract && type.IsSealed, typeName + " must be a static class.");
        foreach (MethodInfo method in type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
        {
            Type ret = method.ReturnType;
            bool async = ret == typeof(Task) || ret == typeof(ValueTask)
                || (ret.IsGenericType && (ret.GetGenericTypeDefinition() == typeof(Task<>) || ret.GetGenericTypeDefinition() == typeof(ValueTask<>)));
            Assert.False(async, method.Name + " must not be asynchronous.");
            Assert.DoesNotContain(method.GetParameters(), static p => p.ParameterType == typeof(CancellationToken));
        }
    }

    [Fact]
    public void TransitionRules_LiveOnlyInDomain()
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
            foreach (string name in new[] { "Decide", "ResolveActor", "ResolveCounterRequest" })
            {
                Assert.False(
                    Regex.IsMatch(text, @"(?m)^\s*(?:(?:public|private|internal|protected|static|async)\s+)+[\w<>\[\],?.]+\s+" + name + @"\s*[(<]"),
                    $"{RepositoryLayout.Relative(file)} declares rule method {name}; it belongs in the Domain transitions.");
            }
        }
    }
}

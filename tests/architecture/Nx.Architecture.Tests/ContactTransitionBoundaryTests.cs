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
    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine([RepositoryLayout.Root, .. parts]));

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
    public void TransitionPolicies_ReferenceNoIoTypes()
    {
        string[] forbidden = ["System.IO", "Npgsql", "Task", "CancellationToken", "ILogger", "TimeProvider", "DateTime"];
        foreach (string file in new[] { "FriendRequestTransitions.cs", "RoomInvitationTransitions.cs" })
        {
            string text = Read("server", "Nx.Domain", "Chat", file);
            foreach (string token in forbidden)
            {
                Assert.DoesNotContain(token, text, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void ApplicationServices_ConsultTransitionPolicies()
    {
        Assert.Contains("FriendRequestTransitions.", Read("server", "Nx.Application", "Chat", "ContactRelationshipService.cs"), StringComparison.Ordinal);
        Assert.Contains("RoomInvitationTransitions.", Read("server", "Nx.Application", "Chat", "RoomInvitationService.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void PostgresStores_ConsultTransitionPolicies()
    {
        string friends = Read("server", "Nx.Infrastructure", "Persistence", "Chat", "PostgresFriendshipStore.cs");
        string invites = Read("server", "Nx.Infrastructure", "Persistence", "Chat", "PostgresRoomInvitationStore.cs");

        Assert.Contains("FriendRequestTransitions.ResolveCounterRequest", friends, StringComparison.Ordinal);
        Assert.Contains("RoomInvitationTransitions.", invites, StringComparison.Ordinal);
        Assert.DoesNotContain("RoomInvitationStatus.Accepted", invites, StringComparison.Ordinal);
        Assert.DoesNotContain("RoomInvitationStatus.Rejected", invites, StringComparison.Ordinal);
    }

    [Fact]
    public void InMemoryChatStore_DecidesThroughPolicies()
    {
        string text = Read("tests", "server", "Nx.Server.TestDoubles", "InMemoryChatStore.Contacts.cs");

        Assert.Contains("FriendRequestTransitions.Decide(", text, StringComparison.Ordinal);
        Assert.Contains("RoomInvitationTransitions.Decide(", text, StringComparison.Ordinal);
        Assert.Contains("FriendRequestTransitions.ResolveCounterRequest(", text, StringComparison.Ordinal);
        Assert.DoesNotContain("existing.Status != FriendRequestStatus.Pending", text, StringComparison.Ordinal);
        Assert.DoesNotContain("existing.Status != RoomInvitationStatus.Pending", text, StringComparison.Ordinal);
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

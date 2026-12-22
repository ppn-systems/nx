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

/// <summary>Keeps outbound, quick-reply attachment and tag-apply rules in pure Domain policies.</summary>
public sealed class OmnichannelRulesBoundaryTests
{
    private static string[] MessengerConnectorSources()
        => [.. Directory.EnumerateFiles(Path.Combine(RepositoryLayout.Root, "satellites", "Nx.Connector.Messenger"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))];

    [Fact]
    public void OutboundRecallPolicy_IsPureStaticDomainPolicy_AndChannelNeutral()
    {
        Assembly domain = RepositoryLayout.Assemblies.Single(pair => pair.Project.AssemblyName == "Nx.Domain").Assembly;
        Type? type = domain.GetType("Nx.Domain.Omnichannel.OutboundRecallPolicy");
        Assert.NotNull(type);
        Assert.True(type.IsAbstract && type.IsSealed, "OutboundRecallPolicy must be a static class.");
        Assert.NotNull(type.GetMethod("Decide", BindingFlags.Public | BindingFlags.Static));

        // The window now lives in the capability table; the old provider-named constant must not return.
        string removedWindow = string.Concat("Zalo", "RecallWindow");
        Assert.Null(type.GetField(removedWindow, BindingFlags.Public | BindingFlags.Static));
        MethodInfo decide = type.GetMethod("Decide", BindingFlags.Public | BindingFlags.Static)!;
        Assert.Contains(decide.GetParameters(), static p => p.ParameterType.Name == "ChannelCapabilities");
        Type subject = domain.GetType("Nx.Domain.Omnichannel.RecallSubject")!;
        Assert.DoesNotContain(subject.GetProperties(), static p => p.PropertyType.Name == "ChannelKind");
    }

    [Fact]
    public void OutboundContentPolicy_IsPureStaticDomainPolicy()
    {
        Assembly domain = RepositoryLayout.Assemblies.Single(pair => pair.Project.AssemblyName == "Nx.Domain").Assembly;
        Type? type = domain.GetType("Nx.Domain.Omnichannel.OutboundContentPolicy");
        Assert.NotNull(type);
        Assert.True(type.IsAbstract && type.IsSealed, "OutboundContentPolicy must be a static class.");
        Assert.NotNull(type.GetMethod("Evaluate", BindingFlags.Public | BindingFlags.Static));
    }

    [Fact]
    public void MessengerConnector_HasNoRecallPath()
    {
        foreach (string file in MessengerConnectorSources())
        {
            string text = File.ReadAllText(file);
            Assert.DoesNotContain("Undo", text, StringComparison.Ordinal);
            Assert.DoesNotContain("Recall", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void OutboundMessageRules_TagRules_QuickReplyRules_ArePureStaticDomainPolicies()
    {
        Assembly domain = RepositoryLayout.Assemblies.Single(pair => pair.Project.AssemblyName == "Nx.Domain").Assembly;
        (string Type, string[] Methods)[] expected =
        [
            ("Nx.Domain.Omnichannel.OutboundMessageRules", ["IsValidSend", "IsValidNote", "IsQuotable", "HasProviderIds", "IsSendableStoredAttachment", "RequiresMediaReadCheck"]),
            ("Nx.Domain.Omnichannel.QuickReplies.QuickReplyRules", ["IsAttachableStoredObject"]),
            ("Nx.Domain.Omnichannel.Tags.TagRules", ["CheckApply"]),
        ];

        foreach ((string typeName, string[] names) in expected)
        {
            Type? type = domain.GetType(typeName);
            Assert.NotNull(type);
            Assert.True(type.IsAbstract && type.IsSealed, $"{typeName} must be a static class.");
            MethodInfo[] methods = type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly);
            foreach (string name in names)
            {
                Assert.Contains(methods, m => m.Name == name);
            }

            foreach (MethodInfo method in methods)
            {
                Type ret = method.ReturnType;
                bool async = ret == typeof(Task) || ret == typeof(ValueTask)
                    || (ret.IsGenericType && (ret.GetGenericTypeDefinition() == typeof(Task<>) || ret.GetGenericTypeDefinition() == typeof(ValueTask<>)));
                Assert.False(async, $"{method.Name} must not be asynchronous.");
                Assert.DoesNotContain(method.GetParameters(), p => p.ParameterType == typeof(CancellationToken));
            }
        }
    }
}

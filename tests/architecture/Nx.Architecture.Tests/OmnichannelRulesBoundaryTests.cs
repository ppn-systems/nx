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

/// <summary>Keeps outbound, quick-reply attachment and tag-apply rules in pure Domain policies, out of application services.</summary>
public sealed partial class OmnichannelRulesBoundaryTests
{
    [GeneratedRegex(@"static\s+bool\s+(?:IsQuotable|HasProviderIds)\b")]
    private static partial Regex MessageRuleDeclaration();

    private static string App(params string[] parts)
        => File.ReadAllText(Path.Combine([RepositoryLayout.Root, "server", "Nx.Application", "Omnichannel", .. parts]));

    private static string ActionServiceText()
        => File.ReadAllText(Path.Combine(RepositoryLayout.Root, "server", "Nx.Application", "Omnichannel", "Messaging", "MessageActionService.cs"));

    private static string[] MessengerConnectorSources()
        => [.. Directory.EnumerateFiles(Path.Combine(RepositoryLayout.Root, "satellites", "Nx.Connector.Messenger"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))];

    [Fact]
    public void OutboundRecallPolicy_IsPureStaticDomainPolicy_AndRulesLiveOnlyThere()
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

        string service = ActionServiceText();
        Assert.DoesNotContain("FromHours(", service, StringComparison.Ordinal);
        Assert.DoesNotContain(removedWindow, service, StringComparison.Ordinal);
        Assert.DoesNotContain("MessageDirection.Outbound", service, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"CreatedAt\s*(>|<=|<|>=)", service);
        Assert.Contains("OutboundRecallPolicy.Decide(", service, StringComparison.Ordinal);
    }

    [Fact]
    public void OutboundContentPolicy_IsPureStaticDomainPolicy_AndOutboundMessageServiceDelegatesToIt()
    {
        Assembly domain = RepositoryLayout.Assemblies.Single(pair => pair.Project.AssemblyName == "Nx.Domain").Assembly;
        Type? type = domain.GetType("Nx.Domain.Omnichannel.OutboundContentPolicy");
        Assert.NotNull(type);
        Assert.True(type.IsAbstract && type.IsSealed, "OutboundContentPolicy must be a static class.");
        Assert.NotNull(type.GetMethod("Evaluate", BindingFlags.Public | BindingFlags.Static));

        string service = App("Messaging", "OutboundMessageService.cs");
        Assert.Contains("OutboundContentPolicy.Evaluate(", service, StringComparison.Ordinal);
        Assert.DoesNotContain("MessengerMaxTextChars", service, StringComparison.Ordinal);
        Assert.DoesNotContain("AllowsCaption", service, StringComparison.Ordinal);
        Assert.DoesNotContain("ChannelKind.FacebookPage", service, StringComparison.Ordinal);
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
    public void RecallCommand_IsHandledOnlyByTheZaloConnector()
    {
        foreach (string file in MessengerConnectorSources())
        {
            Assert.DoesNotContain("ConnectorCommandKind.Recall", File.ReadAllText(file), StringComparison.Ordinal);
        }

        string service = ActionServiceText();
        Assert.Contains("ConnectorCommandKind.Recall", service, StringComparison.Ordinal);
        Assert.Contains("ChannelKind = account.Kind", service, StringComparison.Ordinal);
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

    [Fact]
    public void OutboundMessageService_DoesNotReinlineOutboundRules()
    {
        string text = App("Messaging", "OutboundMessageService.cs");
        foreach (string required in new[] { "OutboundMessageRules.IsValidSend", "OutboundMessageRules.IsValidNote", "OutboundMessageRules.IsQuotable", "OutboundMessageRules.IsSendableStoredAttachment" })
        {
            Assert.Contains(required, text, StringComparison.Ordinal);
        }

        foreach (string forbidden in new[] { "const int MaxBodyLength", "\"application/pdf\"", "\"image/\"", "MessageActionService.IsQuotable" })
        {
            Assert.DoesNotContain(forbidden, text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void MessageActionService_DoesNotDeclareMessageRules()
    {
        string text = App("Messaging", "MessageActionService.cs");
        Assert.False(MessageRuleDeclaration().IsMatch(text), "MessageActionService must not declare IsQuotable/HasProviderIds.");
        Assert.Contains("OutboundMessageRules.HasProviderIds", text, StringComparison.Ordinal);
    }

    [Fact]
    public void QuickReplyService_DoesNotReinlineAttachmentRule()
    {
        string text = App("QuickReplies", "QuickReplyService.cs");
        Assert.Contains("QuickReplyRules.IsAttachableStoredObject", text, StringComparison.Ordinal);
        foreach (string forbidden in new[] { "StorageObjectPurpose.ChatAttachment", "StorageObjectStatus.Committed", "\"image/\"" })
        {
            Assert.DoesNotContain(forbidden, text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void TagService_UsesCatalogRuleWithoutPerTagScan()
    {
        string text = App("Tags", "TagService.cs");
        Assert.Contains("TagRules.CheckApply", text, StringComparison.Ordinal);
        Assert.DoesNotContain("FirstOrDefault(t => t.Id", text, StringComparison.Ordinal);
        Assert.DoesNotContain("catalog.FirstOrDefault", text, StringComparison.Ordinal);
    }
}

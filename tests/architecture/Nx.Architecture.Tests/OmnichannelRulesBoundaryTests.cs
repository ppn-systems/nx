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

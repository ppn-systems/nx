// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// Enforces the split omnichannel application layer: a thin <c>OmnichannelService</c> facade over five injected
/// collaborators, segregated collaborator interfaces, small files, and no <c>Omni</c> prefix on server type names.
/// </summary>
public sealed partial class OmnichannelApplicationStructureTests
{
    private const string ApplicationOmnichannelFolder = "Nx.Application/Omnichannel";

    private static readonly string[] s_collaboratorInterfaces =
    [
        "IChannelAccountService",
        "IChannelAccountManagerService",
        "IConversationSyncService",
        "IConversationWorkflowService",
        "IOutboundMessageService",
        "IMessageActionService",
        "IFacebookPageAccountService",
    ];

    private static readonly string[] s_serviceFiles =
    [
        "Accounts/ChannelAccountService.cs",
        "Accounts/ChannelAccountManagerService.cs",
        "Conversations/ConversationSyncService.cs",
        "Conversations/ConversationWorkflowService.cs",
        "Messaging/OutboundMessageService.cs",
        "Messaging/MessageActionService.cs",
        "Accounts/FacebookPageAccountService.cs",
        "CallerAccessGuard.cs",
        "ConversationEventPublisher.cs",
        "Routing/RoutingSettingsService.cs",
        "Routing/AgentAvailabilityService.cs",
        "Routing/ConversationTakeService.cs",
        "Routing/RoutingEngine.cs",
        "Routing/RoutingAccessGuard.cs",
        "Routing/RoutingEventPublisher.cs",
    ];

    private static readonly string[] s_routingCollaboratorInterfaces =
    [
        "IRoutingSettingsService",
        "IAgentAvailabilityService",
        "IConversationTakeService",
        "IRoutingEngine",
    ];

    [Fact]
    public void OmnichannelService_IsAThinFacade()
    {
        string folder = Path.Combine(RepositoryLayout.Root, "server", "Nx.Application", "Omnichannel");
        string facade = Path.Combine(folder, "OmnichannelService.cs");
        Assert.True(File.Exists(facade), "OmnichannelService.cs must exist.");
        Assert.False(File.Exists(Path.Combine(folder, "OmnichannelService.MessageActions.cs")), "OmnichannelService.MessageActions.cs must not exist.");

        string text = File.ReadAllText(facade);
        int lines = File.ReadLines(facade).Count();
        Assert.True(lines <= 150, $"OmnichannelService.cs has {lines} lines (max 150).");
        Assert.False(NewServiceExpression().IsMatch(text), "OmnichannelService must not construct services; they are injected.");
        foreach (string word in new[] { "TimeProvider", "ILogger", "Persistence" })
        {
            Assert.DoesNotContain(word, text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void OmnichannelCollaboratorInterfaces_StaySegregated()
    {
        Assembly abstractions = RepositoryLayout.Assemblies.Single(pair => pair.Project.AssemblyName == "Nx.Abstractions").Assembly;
        List<string> violations = [];
        int total = 0;

        foreach (string name in s_collaboratorInterfaces)
        {
            Type? type = abstractions.GetTypes().SingleOrDefault(t => t.IsInterface && t.Name == name && t.Namespace == "Nx.Abstractions.Omnichannel");
            if (type is null)
            {
                violations.Add($"{name} does not exist in Nx.Abstractions.Omnichannel.");
                continue;
            }

            int methods = type.GetMethods().Length;
            total += methods;
            if (methods > 5)
            {
                violations.Add($"{name} declares {methods} methods (max 5).");
            }

            if (type.GetInterfaces().Length != 0)
            {
                violations.Add($"{name} extends other interfaces.");
            }
        }

        Type composite = abstractions.GetTypes().Single(t => t.IsInterface && t.Name == "IOmnichannelService");
        Assert.Equal(composite.GetMethods().Length, total);
        Assert.True(
            violations.Count == 0,
            $"Omnichannel collaborator interfaces must stay small and non-composite:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    [Fact]
    public void RoutingService_IsAThinFacade()
    {
        string facade = Path.Combine(RepositoryLayout.Root, "server", "Nx.Application", "Omnichannel", "Routing", "RoutingService.cs");
        Assert.True(File.Exists(facade), "Routing/RoutingService.cs must exist.");

        string text = File.ReadAllText(facade);
        int lines = File.ReadLines(facade).Count();
        Assert.True(lines <= 150, $"RoutingService.cs has {lines} lines (max 150).");
        Assert.False(NewServiceOrEngineExpression().IsMatch(text), "RoutingService must not construct collaborators; they are injected.");
        foreach (string word in new[] { "TimeProvider", "ILogger", "Persistence" })
        {
            Assert.DoesNotContain(word, text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void RoutingCollaboratorInterfaces_StaySegregated()
    {
        Assembly abstractions = RepositoryLayout.Assemblies.Single(pair => pair.Project.AssemblyName == "Nx.Abstractions").Assembly;
        int[] expected = [3, 2, 1, 3];
        int total = 0;

        for (int i = 0; i < s_routingCollaboratorInterfaces.Length; i++)
        {
            string name = s_routingCollaboratorInterfaces[i];
            Type? type = abstractions.GetTypes().SingleOrDefault(t => t.IsInterface && t.Name == name && t.Namespace == "Nx.Abstractions.Omnichannel");
            Assert.True(type is not null, $"{name} does not exist in Nx.Abstractions.Omnichannel.");
            Assert.Equal(expected[i], type.GetMethods().Length);
            Assert.Empty(type.GetInterfaces());
            total += type.GetMethods().Length;
        }

        Type composite = abstractions.GetTypes().Single(t => t.IsInterface && t.Name == "IRoutingService");
        Assert.Equal(composite.GetMethods().Length, total);
    }

    [Fact]
    public void OmnichannelApplicationFiles_StaySmall()
    {
        string root = Path.Combine(RepositoryLayout.Root, "server", "Nx.Application", "Omnichannel");
        HashSet<string> collaborators = [.. s_serviceFiles];
        List<string> violations = [];
        int scanned = 0;

        foreach (string file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (relative.StartsWith("bin/", StringComparison.Ordinal) || relative.StartsWith("obj/", StringComparison.Ordinal))
            {
                continue;
            }

            scanned++;
            int lines = File.ReadLines(file).Count();
            int limit = collaborators.Contains(relative) ? 450 : 800;
            if (lines > limit)
            {
                violations.Add($"{ApplicationOmnichannelFolder}/{relative} has {lines} lines (max {limit}).");
            }
        }

        Assert.True(scanned >= 15, $"Expected to scan at least 15 files, scanned {scanned}.");
        Assert.True(
            violations.Count == 0,
            $"Omnichannel application files must stay small:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    [Fact]
    public void ServerTypes_DoNotCarryTheOmniPrefix()
    {
        string[] assemblyNames = ["Nx.Abstractions", "Nx.Domain", "Nx.Application", "Nx.Infrastructure", "Nx.Handlers", "Nx.Host"];
        List<string> violations = [];
        int checkedCount = 0;

        foreach (string assemblyName in assemblyNames)
        {
            Assembly assembly = RepositoryLayout.Assemblies.Single(pair => pair.Project.AssemblyName == assemblyName).Assembly;
            foreach (Type type in assembly.GetTypes())
            {
                checkedCount++;
                if (OmniPrefix().IsMatch(type.Name))
                {
                    violations.Add(type.FullName ?? type.Name);
                }
            }
        }

        Assert.True(checkedCount > 200, $"Expected to check more than 200 types, checked {checkedCount}.");
        Assert.True(
            violations.Count == 0,
            $"Server types must not carry the Omni prefix:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    [GeneratedRegex(@"\bnew\s+\w*Service\s*\(")]
    private static partial Regex NewServiceExpression();

    [GeneratedRegex(@"\bnew\s+\w*(Service|Engine)\s*\(")]
    private static partial Regex NewServiceOrEngineExpression();

    [GeneratedRegex(@"^I?Omni[A-Z]")]
    private static partial Regex OmniPrefix();
}

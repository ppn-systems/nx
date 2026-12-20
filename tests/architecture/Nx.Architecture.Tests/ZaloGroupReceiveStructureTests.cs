// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Structural guards for Zalo group receive (prompt 313): additive migration, one outbound decision point, no push rows, no per-message group lookup.</summary>
public sealed partial class ZaloGroupReceiveStructureTests
{
    private static string Read(string relative) => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative));

    [Fact]
    public void Migration0024_IsForwardOnlyAndIdempotent()
    {
        string folder = Path.Combine(RepositoryLayout.Root, "server", "Nx.Infrastructure", "Migrations", "Scripts");
        string path = Path.Combine(folder, "0024_conversation_kind_and_group_sender.sql");
        Assert.True(File.Exists(path));
        string sql = File.ReadAllText(path);

        string[] topLevelAlters = [.. sql.Split('\n').Select(static l => l.TrimEnd('\r')).Where(static l => l.StartsWith("ALTER TABLE", StringComparison.Ordinal))];
        Assert.NotEmpty(topLevelAlters);
        Assert.All(topLevelAlters, l => Assert.Contains("ADD COLUMN IF NOT EXISTS", l, StringComparison.Ordinal));
        foreach (string forbidden in new[] { "DROP", "UPDATE", "DELETE" })
        {
            Assert.DoesNotContain(forbidden, sql, StringComparison.OrdinalIgnoreCase);
        }

        foreach (string required in new[] { "kind", "group_member_count", "sender_provider_user_id", "sender_display_name", "ck_omni_conversation_kind" })
        {
            Assert.Contains(required, sql, StringComparison.Ordinal);
        }

        string highest = Directory.EnumerateFiles(folder, "*.sql").Select(static f => Path.GetFileName(f)).OrderBy(static n => n, StringComparer.Ordinal).Last();
        Assert.StartsWith("0024_", highest, StringComparison.Ordinal);
    }

    [Fact]
    public void OutboundSendersAskTheConversationOutboundPolicy()
    {
        Assert.Contains("ConversationOutboundPolicy.AcceptsAgentOutbound(", Read("server/Nx.Application/Omnichannel/Messaging/OutboundMessageService.cs"), StringComparison.Ordinal);
        Assert.Contains("ConversationOutboundPolicy.AcceptsAgentOutbound(", Read("server/Nx.Application/Omnichannel/Messaging/MessageActionService.cs"), StringComparison.Ordinal);

        string sender = Read("satellites/Nx.Connector.Zalo/Outbound/ZaloMessageSender.cs");
        Assert.True(Regex.Count(sender, Regex.Escape("ConversationOutboundPolicy.AcceptsAgentOutbound(")) >= 2, "Send and reaction paths must both ask the policy.");
        Assert.Contains("group_not_supported", sender, StringComparison.Ordinal);
    }

    [Fact]
    public void OnlyOneDecisionPoint_ForGroupOutbound()
    {
        string[] allowed = ["server/Nx.Domain/Omnichannel/ConversationOutboundPolicy.cs", "server/Nx.Application/Omnichannel/Inbound/InboundMessageFanOut.cs"];
        string[] files = ChannelKindUsageScanner.EnumerateSourceFiles("server/Nx.Application", "server/Nx.Handlers", "satellites/Nx.Connector.Zalo");
        Assert.NotEmpty(files);

        string[] offenders = [.. files
            .Select(ChannelKindUsageScanner.Relative)
            .Where(r => !allowed.Contains(r, StringComparer.Ordinal))
            .Where(r => Branches(File.ReadAllText(Path.Combine(RepositoryLayout.Root, r))))];

        Assert.True(offenders.Length == 0, "Files branching on the conversation kind outside the policy: " + string.Join(", ", offenders));
        Assert.True(Branches(Read(allowed[1])), "InboundMessageFanOut.cs no longer branches on the kind; the guard is vacuous.");
        Assert.True(Branches("if (x.Kind == ChannelConversationKind.Group)"));
        Assert.False(Branches("Kind = c.Kind,"));
    }

    [Fact]
    public void OmnichannelCode_WritesNoPushRows()
    {
        string[] files = ChannelKindUsageScanner.EnumerateSourceFiles("server/Nx.Application/Omnichannel", "server/Nx.Host/Omnichannel", "server/Nx.Infrastructure/Persistence/Omnichannel");
        Assert.NotEmpty(files);
        Assert.Contains(files, static f => f.EndsWith("InboundMessageFanOut.cs", StringComparison.Ordinal));

        foreach (string file in files)
        {
            string text = File.ReadAllText(file);
            foreach (string forbidden in new[] { "notification_outbox", "IPushDeliveryStore", "NotificationReason" })
            {
                Assert.False(text.Contains(forbidden, StringComparison.Ordinal), $"{ChannelKindUsageScanner.Relative(file)} names {forbidden}; add the own-uid mention rule in a push prompt first.");
            }
        }
    }

    [Fact]
    public void RoutingSql_ExcludesGroupConversations()
    {
        string text = Read("server/Nx.Infrastructure/Persistence/Omnichannel/RoutingSql.cs");
        string[] constants = text.Split("internal const string ", StringSplitOptions.None);

        foreach (string name in new[] { "ListQueuedConversations", "AssignConversation", "ListEscalationCandidates" })
        {
            string body = constants.Single(c => c.StartsWith(name + " ", StringComparison.Ordinal));
            Assert.Contains("ChannelConversationKindDirect", body, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void GroupMetaIsNeverFetchedPerMessage()
    {
        Assert.DoesNotContain("GetAllGroupsAsync", Read("satellites/Nx.Connector.Zalo/Inbound/ZaloInboundMapper.cs"), StringComparison.Ordinal);
        Assert.Contains("GetAllGroupsAsync", Read("satellites/Nx.Connector.Zalo/Inbound/ZaloGroupDirectory.cs"), StringComparison.Ordinal);
        Assert.Contains("GetAllGroupsAsync", Read("satellites/Nx.Connector.Zalo/Runtime/ZaloClientFactory.cs"), StringComparison.Ordinal);
        Assert.Contains("SemaphoreSlim", Read("satellites/Nx.Connector.Zalo/Inbound/ZaloGroupDirectory.cs"), StringComparison.Ordinal);

        string[] others = [.. ChannelKindUsageScanner.EnumerateSourceFiles("satellites/Nx.Connector.Zalo")
            .Select(ChannelKindUsageScanner.Relative)
            .Where(static r => r.Contains("GetAllGroupsAsync", StringComparison.Ordinal) || File.ReadAllText(Path.Combine(RepositoryLayout.Root, r)).Contains("GetAllGroupsAsync", StringComparison.Ordinal))
            .OrderBy(static r => r, StringComparer.Ordinal)];
        Assert.Equal(
            ["satellites/Nx.Connector.Zalo/Inbound/ZaloGroupDirectory.cs", "satellites/Nx.Connector.Zalo/Runtime/ZaloClientFactory.cs"],
            others);
    }

    [Fact]
    public void NoGroupAdministrationApi()
    {
        string[] files = ChannelKindUsageScanner.EnumerateSourceFiles("satellites/Nx.Connector.Zalo");
        Assert.NotEmpty(files);
        string[] banned = ["CreateGroup", "AddUserToGroup", "RemoveUserFromGroup", "ChangeGroupName", "DisperseGroup", "UpdateGroupSettings", "ChangeGroupOwner"];

        foreach (string file in files)
        {
            string text = File.ReadAllText(file);
            foreach (string name in banned)
            {
                Assert.False(text.Contains(name, StringComparison.Ordinal), $"{ChannelKindUsageScanner.Relative(file)} references group administration API {name}.");
            }
        }
    }

    private static bool Branches(string text) => ConversationKindBranch().IsMatch(text);

    [GeneratedRegex(@"ChannelConversationKind\.Group\b|\.Kind\s*[!=]=\s*ChannelConversationKind\b|\bKind\s*[!=]=\s*ChannelConversationKind\b|ChannelConversationKind\.\w+\s*[!=]=")]
    private static partial Regex ConversationKindBranch();
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Nx.Contracts.Omnichannel;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// Pins the design of outbound @mentions: only the capability table names which platform can mention, the shape and known-sender
/// validation runs before the conversation claim, the table is organization-isolated, the erasure SQL is organization, account and
/// group scoped and never touches bodies, and no platform mention type leaks outside the connector.
/// </summary>
public sealed partial class OutboundMentionStructureTests
{
    private const string SqlTypeName = "Nx.Infrastructure.Persistence.DataSubjects.DataSubjectSql";

    [GeneratedRegex(@"ZaloMention|MentionAllUid|mentionInfo", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 2000)]
    private static partial Regex PlatformMentionToken();

    [Fact]
    public void OnlyTheZaloRowAdvertisesMentions()
    {
        ChannelCapabilities[] withMentions = [.. ChannelCapabilitiesTable.All.Where(static row => row.Mentions)];

        Assert.Equal(ChannelKind.ZaloPersonal, Assert.Single(withMentions).Kind);
    }

    [Fact]
    public void MentionValidationRunsBeforeTheClaim()
    {
        string service = Read("server/Nx.Application/Omnichannel/Messaging/OutboundMessageService.cs");

        int rules = service.IndexOf("OutboundMentionRules.IsWellFormed", StringComparison.Ordinal);
        int claim = service.IndexOf("ConversationClaim", StringComparison.Ordinal);
        int known = service.IndexOf("this.AreAllKnownSendersAsync(", StringComparison.Ordinal);

        Assert.True(rules >= 0 && claim >= 0 && known >= 0, "Expected symbols are missing.");
        Assert.True(rules < claim, "OutboundMentionRules.IsWellFormed must appear before ConversationClaim.");
        Assert.True(known < claim, "The known-sender check must be called before ConversationClaim.");
    }

    [Fact]
    public void MentionTableIsOrganizationIsolated()
    {
        string scripts = Path.Combine(RepositoryLayout.Root, "server", "Nx.Infrastructure", "Migrations", "Scripts");
        string[] creators = [.. Directory.GetFiles(scripts, "*.sql").Where(static f => File.ReadAllText(f).Contains("CREATE TABLE IF NOT EXISTS omni_message_mention", StringComparison.Ordinal) || File.ReadAllText(f).Contains("CREATE TABLE omni_message_mention", StringComparison.Ordinal))];

        string path = Assert.Single(creators);
        Assert.Equal("0029_outbound_message_mention.sql", Path.GetFileName(path));
        string sql = File.ReadAllText(path);
        Assert.Contains("ALTER TABLE omni_message_mention FORCE ROW LEVEL SECURITY", sql, StringComparison.Ordinal);
        Assert.Contains("nx_omni_message_mention_organization_isolation", sql, StringComparison.Ordinal);
        Assert.Contains("organization_id = NULLIF(current_setting('nx.organization_id', true), '')::uuid", sql, StringComparison.Ordinal);
        Assert.Contains("organization_id  uuid     NOT NULL", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void MentionErasureSqlIsOrganizationAccountAndGroupScoped_AndNeverTouchesBodies()
    {
        Type sql = RepositoryLayout.Assemblies.Single(static pair => pair.Project.AssemblyName == "Nx.Infrastructure").Assembly.GetType(SqlTypeName, throwOnError: true)!;
        Dictionary<string, string> statements = sql
            .GetFields(BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static)
            .Where(static f => f.IsLiteral && f.FieldType == typeof(string) && f.Name.StartsWith("GroupMention", StringComparison.Ordinal))
            .ToDictionary(static f => f.Name, static f => (string)f.GetRawConstantValue()!, StringComparer.Ordinal);

        Assert.True(statements.ContainsKey("GroupMentionAnonymiseBatch") && statements.ContainsKey("GroupMentionList"), "Both GroupMention* statements must exist.");
        foreach ((string _, string text) in statements)
        {
            Assert.Contains("mn.organization_id = $1", text, StringComparison.Ordinal);
            Assert.Contains("c.organization_id = $1", text, StringComparison.Ordinal);
            Assert.Contains("c.channel_account_id = $2", text, StringComparison.Ordinal);
            Assert.Contains("c.kind = 1", text, StringComparison.Ordinal);
            Assert.Contains("mn.provider_user_id = $3", text, StringComparison.Ordinal);
        }

        foreach (string forbidden in new[] { "body", "DELETE", "attachment_" })
        {
            Assert.DoesNotContain(forbidden, statements["GroupMentionAnonymiseBatch"], StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void NoPlatformMentionTypeIsNamedInServerContractsClientOrUi()
    {
        List<string> offenders = [];
        foreach (string top in new[] { "contracts", "server", "client", "ui", "app", "wasm" })
        {
            string directory = Path.Combine(RepositoryLayout.Root, top);
            if (!Directory.Exists(directory))
            {
                continue;
            }

            foreach (string file in Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories))
            {
                if (file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                    || file.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                {
                    continue;
                }

                if (PlatformMentionToken().IsMatch(File.ReadAllText(file)))
                {
                    offenders.Add(Path.GetRelativePath(RepositoryLayout.Root, file));
                }
            }
        }

        Assert.True(offenders.Count == 0, "Platform mention types named outside the connector: " + string.Join(", ", offenders));
    }

    private static string Read(string relative)
        => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative.Replace('/', Path.DirectorySeparatorChar)));
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Structural guards for the marker state on the inbox reads (prompt 327): one organization-scoped join, no per-row subquery, fixed ordinals, privacy-only wire.</summary>
public sealed class ConversationMarkerReadStructureTests
{
    private const string InboxSql = "server/Nx.Infrastructure/Persistence/Omnichannel/InboxQuerySql.cs";
    private const string OmniSql = "server/Nx.Infrastructure/Persistence/Omnichannel/OmnichannelSql.cs";
    private const string Mapper = "server/Nx.Infrastructure/Persistence/Omnichannel/OmnichannelDataReaderMapper.cs";
    private const string Wire = "contracts/Nx.Contracts.Omnichannel/Inbox/ConversationWire.cs";
    private const string Columns = "COALESCE(mk.pinned, false), mk.muted_until, COALESCE(mk.manual_unread, false)";

    private static readonly TimeSpan s_regexTimeout = TimeSpan.FromSeconds(2);

    private static string Read(string relative) => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative));

    [Theory]
    [InlineData(InboxSql)]
    [InlineData(OmniSql)]
    public void SelectList_HasOneOrganizationScopedMarkerJoin(string file)
        => Assert.True(HasOneScopedJoin(Read(file)));

    [Fact]
    public void JoinDetector_RejectsUnscopedAndDuplicateJoins()
    {
        Assert.False(HasOneScopedJoin("LEFT JOIN omni_conversation_marker AS mk ON mk.conversation_id = c.id"));
        Assert.False(HasOneScopedJoin("no join at all"));
        string good = "LEFT JOIN omni_conversation_marker AS mk\n ON mk.organization_id = c.organization_id AND mk.conversation_id = c.id\n";
        Assert.True(HasOneScopedJoin(good));
        Assert.False(HasOneScopedJoin(good + good));
    }

    [Theory]
    [InlineData(InboxSql)]
    [InlineData(OmniSql)]
    public void NoSubqueryReadsTheMarkerTable(string file)
        => Assert.False(HasMarkerSubquery(Read(file)));

    [Fact]
    public void SubqueryDetector_FlagsACorrelatedSubquery()
    {
        Assert.True(HasMarkerSubquery("(SELECT mk.pinned FROM omni_conversation_marker AS mk WHERE mk.conversation_id = c.id)"));
        Assert.False(HasMarkerSubquery("(SELECT COUNT(*) FROM omni_message) LEFT JOIN omni_conversation_marker AS mk ON 1=1"));
    }

    [Theory]
    [InlineData(InboxSql)]
    [InlineData(OmniSql)]
    public void SelectListEndsWithTheThreeMarkerColumnsThenTheChannelKind(string file)
        => Assert.Matches(new Regex(@"c\.group_member_count,\s*" + Regex.Escape(Columns) + @",\s*a\.channel_kind\s*FROM omni_conversation AS c", RegexOptions.None, s_regexTimeout), Read(file));

    [Fact]
    public void ReaderMapsOrdinals25To27()
    {
        string source = Read(Mapper);
        Assert.Contains("Pinned = reader.GetBoolean(25)", source, StringComparison.Ordinal);
        Assert.Contains("ReadNullableDateTimeOffsetAsync(26, ct)", source, StringComparison.Ordinal);
        Assert.Contains("ManualUnread = reader.GetBoolean(27)", source, StringComparison.Ordinal);
    }

    [Fact]
    public void WireMarkerProperties_CarryNoProviderOrPersonalMembers()
    {
        string[] names = [.. Regex.Matches(Read(Wire), @"public \w+(?:\[\])? (?<n>\w+) \{", RegexOptions.None, s_regexTimeout).Select(static m => m.Groups["n"].Value)];
        Assert.Contains("Pinned", names);
        Assert.Contains("MutedUntilUnixMs", names);
        Assert.Contains("ManualUnread", names);
        Assert.DoesNotContain(names, static n => n.Contains("Phone", StringComparison.Ordinal) || n.Contains("Uid", StringComparison.Ordinal) || n.Contains("Provider", StringComparison.Ordinal));
    }

    private static bool HasOneScopedJoin(string source)
    {
        MatchCollection joins = Regex.Matches(source, @"LEFT JOIN omni_conversation_marker AS mk\s+ON (?<on>[^\r\n]+)", RegexOptions.None, s_regexTimeout);
        return joins.Count == 1
            && joins[0].Groups["on"].Value.Contains("mk.organization_id = c.organization_id AND mk.conversation_id = c.id", StringComparison.Ordinal);
    }

    private static bool HasMarkerSubquery(string source)
        => Regex.IsMatch(source, @"\(SELECT[^()]*omni_conversation_marker", RegexOptions.Singleline, s_regexTimeout);
}

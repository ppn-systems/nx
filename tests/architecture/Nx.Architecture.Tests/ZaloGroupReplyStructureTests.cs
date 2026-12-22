// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Structural guards for the Zalo group reply (prompt 319): one thread-type mapper, capability-driven policy, race-free backfill start, group-aware quote sender.</summary>
public sealed partial class ZaloGroupReplyStructureTests
{
    private const string Factory = "satellites/Nx.Connector.Zalo/Runtime/ZaloClientFactory.cs";
    private const string Sender = "satellites/Nx.Connector.Zalo/Outbound/ZaloMessageSender.cs";
    private const string Policy = "server/Nx.Domain/Omnichannel/ConversationOutboundPolicy.cs";
    private const string Coordinator = "satellites/Nx.Connector.Zalo/Runtime/ZaloBackfillCoordinator.cs";
    private const string Sql = "server/Nx.Infrastructure/Persistence/Omnichannel/OmnichannelSql.cs";

    private const string ThreadHandler = "satellites/Nx.Connector.Zalo/Commands/ZaloThreadCommandHandler.cs";
    private const string Request = "server/Nx.Infrastructure/Omnichannel/ThreadActionRequest.cs";
    private const string Actions = "server/Nx.Application/Omnichannel/Messaging/MessageActionService.cs";

    private static readonly string[] s_threadAware = ["SendTextAsync", "SendImageAsync", "SendQuoteAsync", "AddReactionAsync", "UndoMessageAsync", "SendSeenAsync"];

    private static string Read(string relative) => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative));

    [Fact]
    public void SessionApi_PassesTheThreadTypeThroughOnEveryCall()
    {
        string text = Read(Factory);
        string api = ClassBody(text, "internal sealed class ZaloSessionApi");
        string contract = Between(text, "internal interface IZaloSessionApi", "internal sealed class ZaloClientFactory");

        foreach (string name in s_threadAware)
        {
            Assert.False(UsesDirect(MemberBody(api, name)), name + " must not address a fixed direct thread.");
            Assert.True(DeclaresThreadType(contract, name), name + " must declare a ZaloThreadType parameter in IZaloSessionApi.");
        }

        Assert.DoesNotContain("ZaloThreadTypes.Direct", text, StringComparison.Ordinal);
    }

    [Fact]
    public void CommandProcessor_MapsThePayloadKindThroughTheSingleMapper()
    {
        string threadHandler = Read(ThreadHandler);

        Assert.True(Regex.Count(threadHandler, Regex.Escape("ZaloThreadTypes.ForKind(")) >= 2, "Recall and seen must both map the payload kind.");
        Assert.True(Regex.Count(threadHandler, Regex.Escape("ConversationOutboundPolicy.AcceptsAgentOutbound(")) >= 2, "Recall and seen must both ask the policy.");
        Assert.Contains("AgentOutboundAction.Recall", threadHandler, StringComparison.Ordinal);
        Assert.Contains("AgentOutboundAction.Seen", threadHandler, StringComparison.Ordinal);
        Assert.Contains("group_not_supported", threadHandler, StringComparison.Ordinal);
        Assert.DoesNotContain("ZaloThreadTypes.Direct", threadHandler, StringComparison.Ordinal);
        Assert.Contains("ChannelConversationKind Kind = ChannelConversationKind.Direct", Read(Request), StringComparison.Ordinal);
        Assert.True(WritesKind(MemberBody(Read(Actions), "BuildThreadPayload(string")), "BuildThreadPayload must always write the conversation kind.");
    }

    [Fact]
    public void MessageSender_MapsTheKindThroughTheSingleMapper_AndNeverNamesDirect()
    {
        string sender = Read(Sender);

        Assert.True(Regex.Count(sender, Regex.Escape("ZaloThreadTypes.ForKind(")) >= 2, "Send and reaction paths must both map the kind.");
        Assert.DoesNotContain("ZaloThreadTypes.Direct", sender, StringComparison.Ordinal);
    }

    [Fact]
    public void Policy_IsCapabilityDriven_AndNamesNoPlatform()
    {
        string policy = Read(Policy);

        Assert.Contains("ChannelCapabilities", policy, StringComparison.Ordinal);
        Assert.Contains("Groups", policy, StringComparison.Ordinal);
        Assert.False(NamesPlatform(policy), "The policy must read the capability row, never a ChannelKind.");
    }

    [Fact]
    public void BackfillRequest_TakesTheTokenBeforeTheClaim_AndNeverReadsTheSourceInsideTheLambda()
    {
        string request = MemberBody(Read(Coordinator), "public bool Request(");

        Assert.Contains("Task.Run(() => this.RunPassAsync(done, token)", request, StringComparison.Ordinal);
        Assert.False(ReadsSourceInLambda(request));
        Assert.True(request.IndexOf("_cts.Token", StringComparison.Ordinal) < request.IndexOf("Interlocked.CompareExchange(ref _current, done.Task, null)", StringComparison.Ordinal));
    }

    [Fact]
    public void QuoteDispatchSql_PrefersTheStoredMemberAuthor()
    {
        string sql = Read(Sql);
        string quote = Between(sql, "internal const string GetQuoteDispatch", "internal const string GetActionDispatch");

        Assert.Contains("COALESCE(q.sender_provider_user_id, c.provider_thread_id)", quote, StringComparison.Ordinal);
    }

    [Fact]
    public void Detectors_FlagKnownBadInput()
    {
        Assert.True(WritesKind("writer.WriteNumber(\"kind\", (byte)kind);"));
        Assert.False(WritesKind("writer.WriteString(\"threadId\", threadId);"));
        Assert.True(UsesDirect("=> Call(session, threadId, ZaloThreadTypes.Direct, text, ct);"));
        Assert.False(UsesDirect("=> Call(session, threadId, threadType, text, ct);"));
        Assert.False(DeclaresThreadType("Task<R> SendTextAsync(ZaloSession session, string threadId, string text, CancellationToken ct);", "SendTextAsync"));
        Assert.True(DeclaresThreadType("Task<R> SendTextAsync(ZaloSession session, string threadId, ZaloThreadType threadType, string text, CancellationToken ct);", "SendTextAsync"));
        Assert.True(NamesPlatform("if (kind == ChannelKind.ZaloPersonal) { }"));
        Assert.True(NamesPlatform("ChannelKind.FacebookPage"));
        Assert.False(NamesPlatform("capabilities.Groups"));
        Assert.True(ReadsSourceInLambda("_ = Task.Run(() => this.RunPassAsync(done, _cts.Token), CancellationToken.None);"));
        Assert.False(ReadsSourceInLambda("_ = Task.Run(() => this.RunPassAsync(done, token), CancellationToken.None);"));
    }

    private static bool WritesKind(string body) => body.Contains("\"kind\"", StringComparison.Ordinal);

    private static bool UsesDirect(string body) => body.Contains("ZaloThreadTypes.Direct", StringComparison.Ordinal);

    private static bool NamesPlatform(string text) => PlatformRegex().IsMatch(text);

    private static bool ReadsSourceInLambda(string text) => LambdaSourceRegex().IsMatch(text);

    private static bool DeclaresThreadType(string contract, string name)
        => Regex.IsMatch(contract, @"\b" + Regex.Escape(name) + @"\([^)]*\bZaloThreadType\s+threadType\b", RegexOptions.None, TimeSpan.FromSeconds(2));

    private static string Between(string text, string start, string end)
    {
        int from = text.IndexOf(start, StringComparison.Ordinal);
        Assert.True(from >= 0, "Missing: " + start);
        int to = text.IndexOf(end, from, StringComparison.Ordinal);
        Assert.True(to > from, "Missing: " + end);
        return text[from..to];
    }

    private static string ClassBody(string text, string header)
    {
        int from = text.IndexOf(header, StringComparison.Ordinal);
        Assert.True(from >= 0, "Missing: " + header);
        return text[from..];
    }

    // A member runs from its name to the next public member (or the end of the text).
    private static string MemberBody(string text, string name)
    {
        int from = text.IndexOf(name, StringComparison.Ordinal);
        Assert.True(from >= 0, "Missing member: " + name);
        int to = text.IndexOf("\n    public ", from, StringComparison.Ordinal);
        return to < 0 ? text[from..] : text[from..to];
    }

    [GeneratedRegex(@"ChannelKind\.(ZaloPersonal|FacebookPage)", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex PlatformRegex();

    [GeneratedRegex(@"Task\.Run\([^;]*_cts\.Token", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex LambdaSourceRegex();
}

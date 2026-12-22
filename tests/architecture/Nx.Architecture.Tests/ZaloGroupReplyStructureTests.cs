// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Structural guards for the Zalo group reply (prompt 319): the thread type passes through the session API and the quote sender is group-aware.</summary>
public sealed class ZaloGroupReplyStructureTests
{
    private const string Factory = "satellites/Nx.Connector.Zalo/Runtime/ZaloClientFactory.cs";
    private const string Sql = "server/Nx.Infrastructure/Persistence/Omnichannel/OmnichannelSql.cs";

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
    public void QuoteDispatchSql_PrefersTheStoredMemberAuthor()
    {
        string sql = Read(Sql);
        string quote = Between(sql, "internal const string GetQuoteDispatch", "internal const string GetActionDispatch");

        Assert.Contains("COALESCE(q.sender_provider_user_id, c.provider_thread_id)", quote, StringComparison.Ordinal);
    }

    [Fact]
    public void Detectors_FlagKnownBadInput()
    {
        Assert.True(UsesDirect("=> Call(session, threadId, ZaloThreadTypes.Direct, text, ct);"));
        Assert.False(UsesDirect("=> Call(session, threadId, threadType, text, ct);"));
        Assert.False(DeclaresThreadType("Task<R> SendTextAsync(ZaloSession session, string threadId, string text, CancellationToken ct);", "SendTextAsync"));
        Assert.True(DeclaresThreadType("Task<R> SendTextAsync(ZaloSession session, string threadId, ZaloThreadType threadType, string text, CancellationToken ct);", "SendTextAsync"));
    }

    private static bool UsesDirect(string body) => body.Contains("ZaloThreadTypes.Direct", StringComparison.Ordinal);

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
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Pins the removal of the unread room head sequence and the deferred-open shape of the chat read path.</summary>
public sealed class ChatReadPathStructureTests
{
    private static Assembly Abstractions
        => RepositoryLayout.Assemblies.Single(a => a.Project.AssemblyName == "Nx.Abstractions").Assembly;

    private static Assembly Infrastructure
        => RepositoryLayout.Assemblies.Single(a => a.Project.AssemblyName == "Nx.Infrastructure").Assembly;

    private static string ChatPersistence
        => Path.Combine(RepositoryLayout.Root, "server", "Nx.Infrastructure", "Persistence", "Chat");

    [Fact]
    public void SyncRoomResult_HasNoHeadSeq()
    {
        Type type = Abstractions.GetType("Nx.Abstractions.Chat.SyncRoomResult", throwOnError: true)!;

        Assert.Null(type.GetProperty("HeadSeq", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic));
    }

    [Fact]
    public void SyncRoomDeltaAsync_ReturnsTwoItemTuple()
    {
        Type store = Abstractions.GetType("Nx.Abstractions.Persistence.Chat.IRoomTimelineStore", throwOnError: true)!;
        MethodInfo method = store.GetMethod("SyncRoomDeltaAsync")!;

        Type tuple = method.ReturnType.GetGenericArguments().Single();

        Assert.Equal(typeof(ValueTuple<,>), tuple.GetGenericTypeDefinition());
        Assert.Equal(typeof(bool), tuple.GetGenericArguments()[0]);
        Assert.Equal("IReadOnlyList`1", tuple.GetGenericArguments()[1].Name);
        Assert.Equal("MessageRecord", tuple.GetGenericArguments()[1].GetGenericArguments().Single().Name);
    }

    [Fact]
    public void ChatSql_HasNoGetRoomHeadSeq()
    {
        Type sql = Infrastructure.GetType("Nx.Infrastructure.Persistence.Chat.ChatSql", throwOnError: true)!;

        Assert.Null(sql.GetField("GetRoomHeadSeq", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic));
    }

    [Fact]
    public void ChatSessionQueries_HasNoGetRoomMemberCore()
    {
        Type queries = Infrastructure.GetType("Nx.Infrastructure.Persistence.Chat.ChatSessionQueries", throwOnError: true)!;

        Assert.Null(queries.GetMethod("GetRoomMemberCoreAsync", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic));
    }

    [Fact]
    public void PostgresRoomStore_MemberReads_UseDeferredOpen()
    {
        string source = File.ReadAllText(Path.Combine(ChatPersistence, "PostgresRoomStore.cs"));

        foreach (string method in new[] { "GetRoomMemberAsync", "ListRoomMembersAsync" })
        {
            string body = Body(source, method);
            Assert.Contains("OpenDeferredAsync", body, StringComparison.Ordinal);
            Assert.DoesNotContain(".OpenAsync(", body, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void PostgresRoomTimelineStore_SyncRoomDelta_StartsWithTheDeltaQuery()
    {
        string body = Body(File.ReadAllText(Path.Combine(ChatPersistence, "PostgresRoomTimelineStore.cs")), "SyncRoomDeltaAsync");

        Assert.Contains("CreateFirstCommand(ChatSql.SyncRoomDelta)", body, StringComparison.Ordinal);
        Assert.DoesNotContain("CreateFirstCommand(ChatSql.GetRoomHeadSeq", body, StringComparison.Ordinal);
    }

    private static string Body(string source, string method)
    {
        int start = source.IndexOf("public async Task", StringComparison.Ordinal);
        while (start >= 0)
        {
            int next = source.IndexOf("public async Task", start + 1, StringComparison.Ordinal);
            string slice = next < 0 ? source[start..] : source[start..next];
            if (slice.Contains(method + "(", StringComparison.Ordinal))
            {
                return slice;
            }

            start = next;
        }

        throw new InvalidOperationException($"Method {method} not found.");
    }
}

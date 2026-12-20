// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Pins that a room message page hydrates mentions and reaction chips through one batched round trip.</summary>
public sealed class MessagePageHydrationStructureTests
{
    private static Assembly Infrastructure
        => RepositoryLayout.Assemblies.Single(a => a.Project.AssemblyName == "Nx.Infrastructure").Assembly;

    private static string ChatPersistence
        => Path.Combine(RepositoryLayout.Root, "server", "Nx.Infrastructure", "Persistence", "Chat");

    [Fact]
    public void RoomPageReads_HydrateThroughTheBatchedHydrator()
    {
        string source = File.ReadAllText(Path.Combine(ChatPersistence, "PostgresRoomTimelineStore.cs"));

        foreach (string method in new[] { "SyncRoomDeltaAsync", "GetRoomHistoryBeforeAsync" })
        {
            string body = Body(source, method);
            Assert.Contains("MessagePageHydrator.AttachRoomPageAsync", body, StringComparison.Ordinal);
            Assert.DoesNotContain("AttachMentionsAsync(", body, StringComparison.Ordinal);
            Assert.DoesNotContain("ReactionAggregateReader.Attach", body, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ReactionAggregateReader_HasNoPerPageAttachAsync()
    {
        Type reader = Infrastructure.GetType("Nx.Infrastructure.Persistence.Chat.ReactionAggregateReader", throwOnError: true)!;
        const BindingFlags All = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        Assert.Null(reader.GetMethod("AttachAsync", All));
    }

    [Fact]
    public void MessagePageHydrator_UsesOneBatch_NotPerKindCommands()
    {
        string source = File.ReadAllText(Path.Combine(ChatPersistence, "MessagePageHydrator.cs"));

        Assert.True(
            source.Contains("new NpgsqlBatch(", StringComparison.Ordinal) || source.Contains("NpgsqlBatch batch = new(", StringComparison.Ordinal),
            "The hydrator must send its statements in one NpgsqlBatch.");
        Assert.Contains("ChatSql.ListMessageMentionsForSeqs", source, StringComparison.Ordinal);
        Assert.Contains("ChatSql.ListReactionAggregates", source, StringComparison.Ordinal);
        Assert.DoesNotContain("new NpgsqlCommand(", source, StringComparison.Ordinal);
        Assert.DoesNotContain("NpgsqlCommand cmd", source, StringComparison.Ordinal);
    }

    [Fact]
    public void MessagePageHydrator_StatementsAreOrganizationScoped()
    {
        Type sql = Infrastructure.GetType("Nx.Infrastructure.Persistence.Chat.ChatSql", throwOnError: true)!;

        foreach (string name in new[] { "ListMessageMentionsForSeqs", "ListReactionAggregates" })
        {
            FieldInfo field = sql.GetField(name, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;
            string text = (string)field.GetRawConstantValue()!;
            Assert.Contains("organization_id = $1", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void SearchStore_BothScopes_HydrateThroughTheBatchedHydrator()
    {
        string source = File.ReadAllText(Path.Combine(ChatPersistence, "PostgresMessageSearchStore.cs"));

        int count = 0;
        int index = 0;
        while ((index = source.IndexOf("MessagePageHydrator.AttachCrossRoomPageAsync", index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index++;
        }

        Assert.True(count >= 2, "Both search scopes must hydrate through MessagePageHydrator.AttachCrossRoomPageAsync.");
        Assert.DoesNotContain("AttachMentionsAsync(", source, StringComparison.Ordinal);
        Assert.DoesNotContain("AttachMentionsPerRoomAsync", source, StringComparison.Ordinal);
        Assert.DoesNotContain("ReactionAggregateReader.Attach", source, StringComparison.Ordinal);
        Assert.DoesNotContain("ListMessageMentionsForRoomSeqs", source, StringComparison.Ordinal);
    }

    [Fact]
    public void OverseeHistory_HydratesThroughTheBatchedHydrator()
    {
        string source = File.ReadAllText(Path.Combine(ChatPersistence, "PostgresRoomOverseeStore.cs"));

        Assert.Contains("MessagePageHydrator.AttachCrossRoomPageAsync", source, StringComparison.Ordinal);
        Assert.DoesNotContain("AttachMentionsAsync(", source, StringComparison.Ordinal);
        Assert.DoesNotContain("ReactionAggregateReader.Attach", source, StringComparison.Ordinal);
    }

    [Fact]
    public void ReactionAggregateReader_HasNoPerKindCrossRoomLoaders()
    {
        Type reader = Infrastructure.GetType("Nx.Infrastructure.Persistence.Chat.ReactionAggregateReader", throwOnError: true)!;
        const BindingFlags All = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        Assert.Null(reader.GetMethod("AttachPageAsync", All));
        Assert.Null(reader.GetMethod("LoadForMessagesAsync", All));
    }

    [Fact]
    public void CrossRoomHydration_UsesOneBatchOfOrganizationScopedStatements()
    {
        string source = File.ReadAllText(Path.Combine(ChatPersistence, "MessagePageHydrator.cs"));
        Assert.Contains("ChatSql.ListMessageMentionsForRoomSeqs", source, StringComparison.Ordinal);
        Assert.Contains("ChatSql.ListReactionAggregatesForMessages", source, StringComparison.Ordinal);

        Type sql = Infrastructure.GetType("Nx.Infrastructure.Persistence.Chat.ChatSql", throwOnError: true)!;
        foreach (string name in new[] { "ListMessageMentionsForRoomSeqs", "ListReactionAggregatesForMessages" })
        {
            FieldInfo field = sql.GetField(name, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;
            string text = (string)field.GetRawConstantValue()!;
            Assert.Contains("organization_id = $1", text, StringComparison.Ordinal);
        }
    }

    private static string Body(string source, string method)
    {
        int start = source.IndexOf("public async Task", StringComparison.Ordinal);
        while (start >= 0)
        {
            int next = source.IndexOf("public async Task", start + 1, StringComparison.Ordinal);
            string slice = next < 0 ? source[start..] : source[start..next];
            int privateMember = slice.IndexOf("\n    private ", StringComparison.Ordinal);
            if (privateMember >= 0)
            {
                slice = slice[..privateMember];
            }

            if (slice.Contains(method + "(", StringComparison.Ordinal))
            {
                return slice;
            }

            start = next;
        }

        throw new InvalidOperationException($"Method {method} not found.");
    }
}

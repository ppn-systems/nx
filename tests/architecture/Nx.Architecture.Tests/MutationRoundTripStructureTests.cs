// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Pins that reaction, edit and recall open a deferred session and send their independent statements in batches.</summary>
public sealed class MutationRoundTripStructureTests
{
    private static Assembly Infrastructure
        => RepositoryLayout.Assemblies.Single(a => a.Project.AssemblyName == "Nx.Infrastructure").Assembly;

    private static string ChatPersistence
        => Path.Combine(RepositoryLayout.Root, "server", "Nx.Infrastructure", "Persistence", "Chat");

    [Fact]
    public void ReactionStore_UsesDeferredSessionAndTwoBatches()
    {
        string source = File.ReadAllText(Path.Combine(ChatPersistence, "PostgresMessageReactionStore.cs"));

        foreach (string required in new[] { "OpenDeferredAsync", "AllocateNextRoomSeqFirstAsync", "LockMessageForReaction", "GetOwnReactionEmoji", "BumpMessageModSeq", "AddNeutralAggregateCommand" })
        {
            Assert.Contains(required, source, StringComparison.Ordinal);
        }

        Assert.True(CountBatches(source) >= 2, "The reaction store must send two batches.");
        foreach (string forbidden in new[] { ".OpenAsync(", "new(ChatSql.", "NpgsqlCommand ", "AttachNeutralAsync" })
        {
            Assert.DoesNotContain(forbidden, source, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void MutationStore_EditAndRecall_UseDeferredSessionAndBatches()
    {
        string source = File.ReadAllText(Path.Combine(ChatPersistence, "PostgresMessageMutationStore.cs"));

        Assert.Equal(2, Count(source, "OpenDeferredAsync"));
        Assert.Equal(2, Count(source, "AllocateNextRoomSeqFirstAsync"));
        Assert.True(CountBatches(source) >= 2, "Edit and recall must each send a batch.");
        foreach (string forbidden in new[] { ".OpenAsync(", "AllocateSeqAsync(", "AttachNeutralAsync" })
        {
            Assert.DoesNotContain(forbidden, source, StringComparison.Ordinal);
        }

        int deleteMentions = source.IndexOf("DeleteRecalledMessageMentions", StringComparison.Ordinal);
        int lockTargets = source.IndexOf("LockMentionTargets", StringComparison.Ordinal);
        int deleteOutbox = source.IndexOf("DeletePendingNotificationsForMessage", StringComparison.Ordinal);
        Assert.True(deleteMentions >= 0 && lockTargets > deleteMentions && deleteOutbox > lockTargets, "Recall lock order: mentions delete, mention-target lock, outbox delete.");
    }

    [Fact]
    public void PinStore_UsesDeferredSessionAndOneBatch()
    {
        string source = File.ReadAllText(Path.Combine(ChatPersistence, "PostgresMessagePinStore.cs"));

        foreach (string required in new[] { "OpenDeferredAsync", "AllocateNextRoomSeqFirstAsync", "ChatSql.SetMessagePinned", "AddNeutralAggregateCommand", "ApplyNeutral", "CommitAsync" })
        {
            Assert.Contains(required, source, StringComparison.Ordinal);
        }

        Assert.Equal(1, Count(source, "OpenDeferredAsync"));
        Assert.Equal(1, CountBatches(source));
        Assert.Equal(1, Count(source, "CommitAsync("));
        foreach (string forbidden in new[] { ".OpenAsync(", "new(ChatSql.", "NpgsqlCommand ", "AttachNeutralAsync" })
        {
            Assert.DoesNotContain(forbidden, source, StringComparison.Ordinal);
        }

        int allocate = source.IndexOf("AllocateNextRoomSeqFirstAsync", StringComparison.Ordinal);
        int pin = source.IndexOf("ChatSql.SetMessagePinned", StringComparison.Ordinal);
        Assert.True(allocate >= 0 && allocate < pin, "Allocation (room lock) must precede the pin UPDATE (message lock).");
    }

    [Fact]
    public void ReactionAggregateReader_HasNoPerStatementLoad()
    {
        string source = File.ReadAllText(Path.Combine(ChatPersistence, "ReactionAggregateReader.cs"));

        foreach (string required in new[] { "AddNeutralAggregateCommand", "ReadAggregatesAsync", "ApplyNeutral", "ApplyAggregates" })
        {
            Assert.Contains(required, source, StringComparison.Ordinal);
        }

        foreach (string forbidden in new[] { "AttachNeutralAsync", "LoadAsync" })
        {
            Assert.DoesNotContain(forbidden, source, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void MutationStatements_AreOrganizationScoped()
    {
        Type sql = Infrastructure.GetType("Nx.Infrastructure.Persistence.Chat.ChatSql", throwOnError: true)!;

        foreach (string name in new[]
        {
            "AllocateNextRoomSeq", "LockMessageForReaction", "GetOwnReactionEmoji", "UpsertReaction", "DeleteOwnReaction", "BumpMessageModSeq",
            "LockMessageForMutation", "ApplyMessageEdit", "ApplyMessageRecall", "RetireRecalledAttachmentObject", "DeleteReactionsForRecalledMessage",
            "DeleteRecalledMessageMentions", "ListReactionAggregates", "SetMessagePinned",
        })
        {
            FieldInfo field = sql.GetField(name, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;
            Assert.NotNull(field);
            string text = (string)field.GetRawConstantValue()!;
            if (name == "UpsertReaction")
            {
                // An INSERT binds the tenant column positionally: organization_id is the first column and $1 its first value.
                Assert.Contains("(organization_id, ", text, StringComparison.Ordinal);
                Assert.Contains("VALUES ($1, ", text, StringComparison.Ordinal);
                continue;
            }

            Assert.Contains("organization_id = $1", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ChatSessionQueries_DeclaresTheTwoBatchHelpers()
    {
        Type queries = Infrastructure.GetType("Nx.Infrastructure.Persistence.Chat.ChatSessionQueries", throwOnError: true)!;

        foreach (string name in new[] { "AllocateNextRoomSeqFirstAsync", "AdvanceToRowSetAsync" })
        {
            MethodInfo method = queries.GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;
            Assert.NotNull(method);
            Assert.True(method.IsAssembly, $"{name} must be internal.");
            Assert.True(method.IsStatic);
        }
    }

    private static int CountBatches(string source)
        => Count(source, "new NpgsqlBatch(") + Count(source, "NpgsqlBatch lockBatch = new(") + Count(source, "NpgsqlBatch writeBatch = new(") + Count(source, "NpgsqlBatch batch = new(");

    private static int Count(string source, string value)
    {
        int count = 0;
        int index = 0;
        while ((index = source.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += value.Length;
        }

        return count;
    }
}

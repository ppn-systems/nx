// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Pins the lock order of recall and pin, and the organization scope of the mutation statements.</summary>
public sealed class MutationRoundTripStructureTests
{
    private static Assembly Infrastructure
        => RepositoryLayout.Assemblies.Single(a => a.Project.AssemblyName == "Nx.Infrastructure").Assembly;

    private static string ChatPersistence
        => Path.Combine(RepositoryLayout.Root, "server", "Nx.Infrastructure", "Persistence", "Chat");

    [Fact]
    public void MutationStore_Recall_KeepsItsLockOrder()
    {
        string source = File.ReadAllText(Path.Combine(ChatPersistence, "PostgresMessageMutationStore.cs"));

        int deleteMentions = source.IndexOf("DeleteRecalledMessageMentions", StringComparison.Ordinal);
        int lockTargets = source.IndexOf("LockMentionTargets", StringComparison.Ordinal);
        int deleteOutbox = source.IndexOf("DeletePendingNotificationsForMessage", StringComparison.Ordinal);
        Assert.True(deleteMentions >= 0 && lockTargets > deleteMentions && deleteOutbox > lockTargets, "Recall lock order: mentions delete, mention-target lock, outbox delete.");
    }

    [Fact]
    public void PinStore_LocksTheRoomBeforeTheMessage()
    {
        string source = File.ReadAllText(Path.Combine(ChatPersistence, "PostgresMessagePinStore.cs"));

        int allocate = source.IndexOf("AllocateNextRoomSeqFirstAsync", StringComparison.Ordinal);
        int pin = source.IndexOf("ChatSql.SetMessagePinned", StringComparison.Ordinal);
        Assert.True(allocate >= 0 && allocate < pin, "Allocation (room lock) must precede the pin UPDATE (message lock).");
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
}

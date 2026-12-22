// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Chat.Messages;
using Nx.Infrastructure.Persistence.Chat;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>Locks the SQL to the Domain mutation policy: the policy decides under the row lock, the SQL carries no guards.</summary>
public sealed class MessageMutationSqlParityTests
{
    private const string Where = "WHERE organization_id = $1 AND room_id = $2 AND id = $3";

    [Fact]
    public void LockMessageForMutation_SelectsExactlyThePolicyInputsInReaderOrder()
    {
        Assert.Contains(
            "SELECT seq, sender_id, kind, body, recalled_at, expires_at, created_at, attachment_object_id",
            MessageMutationSql.LockMessageForMutation,
            StringComparison.Ordinal);
        Assert.Contains("FOR UPDATE", MessageMutationSql.LockMessageForMutation, StringComparison.Ordinal);
    }

    [Fact]
    public void ApplyMessageEdit_HasNoActorOrStateGuard() => AssertNoGuard(MessageMutationSql.ApplyMessageEdit);

    [Fact]
    public void ApplyMessageRecall_HasNoActorOrStateGuard() => AssertNoGuard(MessageMutationSql.ApplyMessageRecall);

    [Fact]
    public void ApplyMessageRecall_ErasesBodyAndStampsRecall()
    {
        Assert.Contains("body = NULL", MessageMutationSql.ApplyMessageRecall, StringComparison.Ordinal);
        Assert.Contains("recalled_at = $4", MessageMutationSql.ApplyMessageRecall, StringComparison.Ordinal);
        Assert.Contains("recalled_by = $5", MessageMutationSql.ApplyMessageRecall, StringComparison.Ordinal);
    }

    [Fact]
    public void ApplyMessageEdit_StampsEdit()
    {
        Assert.Contains("body = $4", MessageMutationSql.ApplyMessageEdit, StringComparison.Ordinal);
        Assert.Contains("edited_at = $5", MessageMutationSql.ApplyMessageEdit, StringComparison.Ordinal);
    }

    [Fact]
    public void MessageKindValuesMatchStoredShorts()
    {
        Assert.Equal((short)0, (short)MessageKind.User);
        Assert.Equal((short)1, (short)MessageKind.System);
    }

    private static void AssertNoGuard(string sql)
    {
        int at = sql.IndexOf("WHERE", StringComparison.Ordinal);
        Assert.True(at >= 0);
        string tail = sql[at..];
        Assert.StartsWith(Where, tail, StringComparison.Ordinal);
        string clause = tail[..tail.IndexOf('\n', StringComparison.Ordinal)].Trim();
        Assert.Equal(Where, clause);
        foreach (string token in new[] { "sender_id", "recalled_at IS", "kind", "expires_at" })
        {
            Assert.DoesNotContain(token, clause, StringComparison.Ordinal);
        }
    }
}

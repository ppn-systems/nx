// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;

namespace Nx.Infrastructure.Persistence.Omnichannel;

/// <summary>
/// Queues the push rows of a customer conversation inside the transaction that stored the message or the assignees, so
/// that neither a crash nor a replay loses or repeats one. The caller holds the conversation's row lock.
/// </summary>
internal static class CustomerPushSessionQueries
{
    /// <summary>Queues one row for each assignee to be told that the customer wrote.</summary>
    internal static async Task QueueMessageAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        Guid conversationId,
        DateTimeOffset now,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(CustomerPushSql.ListMessageRecipients, session.Connection, session.Transaction);
        Add(cmd, organizationId.Value);
        Add(cmd, conversationId);
        Add(cmd, now);
        Add(cmd, now - CustomerPushPolicy.CollapseWindow);

        await InsertAsync(session, organizationId, conversationId, cmd, NotificationReason.CustomerMessage, now, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Queues one row for each member that is in <paramref name="after"/> and not in <paramref name="before"/>, except
    /// the one who did it.
    /// </summary>
    internal static async Task QueueAssignmentAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        Guid conversationId,
        IReadOnlyList<Guid> before,
        IReadOnlyList<Guid> after,
        Guid? actingMemberId,
        DateTimeOffset now,
        CancellationToken ct)
    {
        HashSet<Guid> known = [.. before];
        if (actingMemberId is { } actor)
        {
            _ = known.Add(actor);
        }

        List<Guid> added = [];
        foreach (Guid member in after)
        {
            if (known.Add(member))
            {
                added.Add(member);
            }
        }

        if (added.Count == 0)
        {
            return;
        }

        using NpgsqlCommand cmd = new(CustomerPushSql.ListAssignmentRecipients, session.Connection, session.Transaction);
        Add(cmd, organizationId.Value);
        Add(cmd, conversationId);
        Add(cmd, added.ToArray());

        await InsertAsync(session, organizationId, conversationId, cmd, NotificationReason.ConversationAssigned, now, ct).ConfigureAwait(false);
    }

    private static async Task InsertAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        Guid conversationId,
        NpgsqlCommand recipients,
        NotificationReason reason,
        DateTimeOffset now,
        CancellationToken ct)
    {
        List<Guid> members = [];
        NpgsqlDataReader reader = await recipients.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                members.Add(reader.GetGuid(0));
            }
        }

        if (members.Count == 0)
        {
            return;
        }

        Guid[] ids = new Guid[members.Count];
        for (int i = 0; i < ids.Length; i++)
        {
            ids[i] = Guid.CreateVersion7();
        }

        using NpgsqlCommand insert = new(CustomerPushSql.InsertPush, session.Connection, session.Transaction);
        Add(insert, organizationId.Value);
        Add(insert, conversationId);
        Add(insert, now);
        Add(insert, ids);
        Add(insert, members.ToArray());
        Add(insert, (short)reason);
        _ = await insert.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static void Add(NpgsqlCommand cmd, object value) => _ = cmd.Parameters.AddWithValue(value);
}

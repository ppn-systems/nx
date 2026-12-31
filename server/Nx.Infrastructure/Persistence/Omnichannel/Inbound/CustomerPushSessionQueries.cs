// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Inbound;
using Nx.Infrastructure.Persistence.Identity.Roles;

namespace Nx.Infrastructure.Persistence.Omnichannel.Inbound;

/// <summary>
/// Queues the push rows of a customer conversation inside the transaction that stored the message or the assignees, so
/// that neither a crash nor a replay loses or repeats one. A member who may not read customer conversations at that
/// moment gets none. The caller holds the conversation's row lock; roles are read without locking them.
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
        List<Candidate> candidates = [];
        NpgsqlDataReader reader = await recipients.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                candidates.Add(new Candidate(
                    reader.GetGuid(0),
                    (OrganizationRole)reader.GetInt16(1),
                    (OrganizationCapabilities)reader.GetInt32(2)));
            }
        }

        if (candidates.Count == 0)
        {
            return;
        }

        List<Guid> members = [];
        foreach ((Guid member, EffectivePermissionSet permissions) in await ComposeAsync(session, organizationId, candidates, now, ct).ConfigureAwait(false))
        {
            if (permissions.HasPermission(Permissions.OmnichannelConversationRead))
            {
                members.Add(member);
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

    /// <summary>
    /// The effective permissions of one member, or <see langword="null"/> when assigned roles cannot be evaluated. Run
    /// inside the caller's transaction.
    /// </summary>
    internal static async Task<EffectivePermissionSet?> ReadPermissionsAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        Guid memberId,
        OrganizationRole role,
        OrganizationCapabilities capabilities,
        DateTimeOffset now,
        CancellationToken ct)
    {
        List<(Guid, EffectivePermissionSet)> composed = await ComposeAsync(session, organizationId, [new Candidate(memberId, role, capabilities)], now, ct).ConfigureAwait(false);
        return composed.Count == 0 ? null : composed[0].Item2;
    }

    // One round trip for all candidates.
    private static async Task<List<(Guid MemberId, EffectivePermissionSet Permissions)>> ComposeAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        List<Candidate> candidates,
        DateTimeOffset now,
        CancellationToken ct)
    {
        Guid[] ids = new Guid[candidates.Count];
        for (int i = 0; i < ids.Length; i++)
        {
            ids[i] = candidates[i].MemberId;
        }

        Dictionary<Guid, List<MemberAssignedRole>> byMember;
        List<OrganizationRoleDefinition> catalog;
        NpgsqlBatch batch = new(session.Connection, session.Transaction);
        await using (batch.ConfigureAwait(false))
        {
            MemberRoleReads.AddTo(batch, organizationId.Value, ids);
            NpgsqlDataReader reader = await batch.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                (byMember, catalog) = await MemberRoleReads.ReadAsync(reader, ct).ConfigureAwait(false);
            }
        }

        Dictionary<string, CompiledRole>? compiled = byMember.Count > 0 ? TryCompile(catalog) : [];

        List<(Guid, EffectivePermissionSet)> composed = [];
        foreach (Candidate candidate in candidates)
        {
            List<MemberAssignedRole> assignments = byMember.TryGetValue(candidate.MemberId, out List<MemberAssignedRole>? assigned) ? assigned : [];
            if (assignments.Count > 0 && compiled is null)
            {
                continue;
            }

            EffectivePermissionSet permissions = MemberPermissionComposer.Compose(
                organizationId, candidate.Role, candidate.Capabilities, assignments, compiled ?? [], now);
            composed.Add((candidate.MemberId, permissions));
        }

        return composed;
    }

    // Null for a stored catalog that cannot be compiled: an inheritance cycle, or a NULL among the parents. Nothing is
    // thrown on, because the caller's transaction holds the customer's message or the assignment, and a push filter
    // must not undo those. The assigned roles then count for nobody, so their holders get no row.
    private static Dictionary<string, CompiledRole>? TryCompile(List<OrganizationRoleDefinition> catalog)
    {
        try
        {
            return RoleHierarchyCompiler.CompileCatalog(catalog);
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException)
        {
            return null;
        }
    }

    private static void Add(NpgsqlCommand cmd, object value) => _ = cmd.Parameters.AddWithValue(value);

    private readonly record struct Candidate(Guid MemberId, OrganizationRole Role, OrganizationCapabilities Capabilities);
}

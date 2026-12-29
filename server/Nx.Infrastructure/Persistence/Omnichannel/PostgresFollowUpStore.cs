// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel.FollowUps;
using Nx.Domain.Omnichannel.Routing;

namespace Nx.Infrastructure.Persistence.Omnichannel;

/// <summary>PostgreSQL <see cref="IFollowUpStore"/> under forced row-level security.</summary>
public sealed class PostgresFollowUpStore : IFollowUpStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresFollowUpStore"/>.</summary>
    public PostgresFollowUpStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<FollowUpList> ListAsync(OrganizationId organizationId, Guid contactId, int finishedLimit, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand open = Command(session, FollowUpSql.GetOpen, organizationId, contactId);
            FollowUpRecord? current = await FollowUpSessionQueries.ReadOneAsync(open, ct).ConfigureAwait(false);

            using NpgsqlCommand finished = Command(session, FollowUpSql.ListFinished, organizationId, contactId, finishedLimit);
            List<FollowUpRecord> rows = [];
            NpgsqlDataReader reader = await finished.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    rows.Add(await FollowUpSessionQueries.ReadAsync(reader, ct).ConfigureAwait(false));
                }
            }

            return new FollowUpList(current, rows);
        }
    }

    /// <inheritdoc />
    public async Task<FollowUpRecord?> GetAsync(OrganizationId organizationId, Guid followUpId, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = Command(session, FollowUpSql.GetById, organizationId, followUpId);
            return await FollowUpSessionQueries.ReadOneAsync(cmd, ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<FollowUpWrite> SetAsync(
        OrganizationId organizationId,
        Guid conversationId,
        FollowUpInput input,
        MemberId createdBy,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            if (await LockConversationAsync(session, organizationId, conversationId, ct).ConfigureAwait(false) is not { } conversation)
            {
                return Refused(OpStatus.NotFound);
            }

            if (!conversation.Direct)
            {
                return Refused(OpStatus.Invalid);
            }

            if (!await LockContactAsync(session, organizationId, conversation.ContactId, ct).ConfigureAwait(false))
            {
                return Refused(OpStatus.NotFound);
            }

            using (NpgsqlCommand cancel = Command(session, FollowUpSql.CancelOpenOfContact, organizationId, conversation.ContactId, now))
            {
                _ = await cancel.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            FollowUpRecord made = await InsertAsync(session, organizationId, conversation.ContactId, conversationId, input, createdBy, now, ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return new FollowUpWrite(OpStatus.Ok, made.ContactId, made);
        }
    }

    /// <inheritdoc />
    public Task<FollowUpWrite> FinishAsync(
        OrganizationId organizationId,
        Guid followUpId,
        int version,
        MemberId by,
        FollowUpInput? following,
        DateTimeOffset now,
        CancellationToken ct = default)
        => this.CloseAsync(organizationId, followUpId, FollowUpSql.Finish, [followUpId, version, now, by.Value], following, by, now, ct);

    /// <inheritdoc />
    public Task<FollowUpWrite> CancelAsync(
        OrganizationId organizationId,
        Guid followUpId,
        int version,
        DateTimeOffset now,
        CancellationToken ct = default)
        => this.CloseAsync(organizationId, followUpId, FollowUpSql.Cancel, [followUpId, version, now], null, MemberId.Empty, now, ct);

    /// <inheritdoc />
    public async Task<IReadOnlyList<DueFollowUp>> ListDueAsync(
        OrganizationId organizationId,
        DateTimeOffset now,
        DueFollowUp? after,
        int limit,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = Command(session, FollowUpSql.ListDue, organizationId, now);
            _ = cmd.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = (object?)after?.DueAt ?? DBNull.Value });
            _ = cmd.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = (object?)after?.Id ?? DBNull.Value });
            _ = cmd.Parameters.AddWithValue(limit);
            List<DueFollowUp> due = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    due.Add(new DueFollowUp(reader.GetGuid(0), await reader.GetFieldValueAsync<DateTimeOffset>(1, ct).ConfigureAwait(false)));
                }
            }

            return due;
        }
    }

    /// <inheritdoc />
    public async Task<FollowUpRecord?> FireAsync(OrganizationId organizationId, Guid followUpId, DateTimeOffset now, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            FollowUpRecord? followUp;
            using (NpgsqlCommand read = Command(session, FollowUpSql.GetById, organizationId, followUpId))
            {
                followUp = await FollowUpSessionQueries.ReadOneAsync(read, ct).ConfigureAwait(false);
            }

            if (followUp is null || await LockConversationAsync(session, organizationId, followUp.ConversationId, ct).ConfigureAwait(false) is null)
            {
                return null;
            }

            using (NpgsqlCommand claim = Command(session, FollowUpSql.LockDue, organizationId, followUpId, now))
            {
                followUp = await FollowUpSessionQueries.ReadOneAsync(claim, ct).ConfigureAwait(false);
            }

            if (followUp is null)
            {
                return null;
            }

            (bool tell, bool hasDevice) = await ReadRecipientAsync(session, organizationId, followUp, now, ct).ConfigureAwait(false);
            if (tell && hasDevice)
            {
                using NpgsqlCommand push = Command(
                    session,
                    CustomerPushSql.InsertPush,
                    organizationId,
                    followUp.ConversationId,
                    now,
                    new[] { Guid.CreateVersion7() },
                    new[] { followUp.MemberId },
                    (short)NotificationReason.FollowUpDue);
                _ = await push.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            using (NpgsqlCommand fired = Command(session, FollowUpSql.MarkFired, organizationId, followUpId, now))
            {
                _ = await fired.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return tell ? followUp : null;
        }
    }

    // Finish and cancel. The conversation lock holds back a merge, so the contact read after it stays the right one.
    private async Task<FollowUpWrite> CloseAsync(
        OrganizationId organizationId,
        Guid followUpId,
        string statement,
        object[] parameters,
        FollowUpInput? following,
        MemberId by,
        DateTimeOffset now,
        CancellationToken ct)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            FollowUpRecord? followUp;
            using (NpgsqlCommand read = Command(session, FollowUpSql.GetById, organizationId, followUpId))
            {
                followUp = await FollowUpSessionQueries.ReadOneAsync(read, ct).ConfigureAwait(false);
            }

            if (followUp is null)
            {
                return Refused(OpStatus.NotFound);
            }

            // The next one may point at another conversation of the contact. It is held before the contact, and the two in
            // id order as a merge takes them: a message being stored on it holds it and then wants the contact.
            Guid other = following is { } next && next.ConversationId != followUp.ConversationId ? next.ConversationId : Guid.Empty;
            bool otherFirst = other != Guid.Empty && other.CompareTo(followUp.ConversationId) < 0;
            if (otherFirst)
            {
                await HoldConversationAsync(session, organizationId, other, ct).ConfigureAwait(false);
            }

            if (await LockConversationAsync(session, organizationId, followUp.ConversationId, ct).ConfigureAwait(false) is not { } conversation)
            {
                return Refused(OpStatus.NotFound);
            }

            if (other != Guid.Empty && !otherFirst)
            {
                await HoldConversationAsync(session, organizationId, other, ct).ConfigureAwait(false);
            }

            if (!await LockContactAsync(session, organizationId, conversation.ContactId, ct).ConfigureAwait(false))
            {
                return Refused(OpStatus.NotFound);
            }

            int written;
            using (NpgsqlCommand close = Command(session, statement, organizationId, parameters))
            {
                written = await close.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            if (written == 0)
            {
                using NpgsqlCommand open = Command(session, FollowUpSql.GetOpen, organizationId, conversation.ContactId);
                return new FollowUpWrite(OpStatus.Stale, conversation.ContactId, await FollowUpSessionQueries.ReadOneAsync(open, ct).ConfigureAwait(false));
            }

            FollowUpRecord? made = following is { } input
                ? await InsertAsync(session, organizationId, conversation.ContactId, input.ConversationId == Guid.Empty ? followUp.ConversationId : input.ConversationId, input, by, now, ct).ConfigureAwait(false)
                : null;
            await session.CommitAsync(ct).ConfigureAwait(false);
            return new FollowUpWrite(OpStatus.Ok, conversation.ContactId, made);
        }
    }

    private static async Task<(Guid ContactId, bool Direct)?> LockConversationAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        Guid conversationId,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = Command(session, FollowUpSql.LockConversation, organizationId, conversationId);
        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            return await reader.ReadAsync(ct).ConfigureAwait(false) ? (reader.GetGuid(0), reader.GetBoolean(1)) : null;
        }
    }

    private static async Task HoldConversationAsync(OrganizationDbSession session, OrganizationId organizationId, Guid conversationId, CancellationToken ct)
    {
        using NpgsqlCommand cmd = Command(session, FollowUpSql.HoldConversation, organizationId, conversationId);
        _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static async Task<bool> LockContactAsync(OrganizationDbSession session, OrganizationId organizationId, Guid contactId, CancellationToken ct)
    {
        using NpgsqlCommand cmd = Command(session, FollowUpSql.LockContact, organizationId, contactId);
        return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is false;
    }

    private static async Task<FollowUpRecord> InsertAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        Guid contactId,
        Guid conversationId,
        FollowUpInput input,
        MemberId createdBy,
        DateTimeOffset now,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = Command(
            session,
            FollowUpSql.Insert,
            organizationId,
            Guid.CreateVersion7(),
            contactId,
            conversationId,
            (short)input.Kind,
            input.Note,
            input.DueAt,
            input.MemberId,
            createdBy.Value,
            now);
        return (await FollowUpSessionQueries.ReadOneAsync(cmd, ct).ConfigureAwait(false))!;
    }

    // Whether the member may be told: active, may read customer conversations, and may see this one.
    private static async Task<(bool Tell, bool HasDevice)> ReadRecipientAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        FollowUpRecord followUp,
        DateTimeOffset now,
        CancellationToken ct)
    {
        OrganizationRole role;
        OrganizationCapabilities capabilities;
        Guid[] assignees;
        VisibilityMode visibility;
        bool hasDevice;
        using (NpgsqlCommand cmd = Command(session, FollowUpSql.GetRecipient, organizationId, followUp.ConversationId, followUp.MemberId))
        {
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    return (false, false);
                }

                role = (OrganizationRole)reader.GetInt16(0);
                capabilities = (OrganizationCapabilities)reader.GetInt32(1);
                assignees = await reader.GetFieldValueAsync<Guid[]>(2, ct).ConfigureAwait(false);
                visibility = (VisibilityMode)(byte)reader.GetInt16(3);
                hasDevice = reader.GetBoolean(4);
            }
        }

        EffectivePermissionSet? permissions = await CustomerPushSessionQueries
            .ReadPermissionsAsync(session, organizationId, followUp.MemberId, role, capabilities, now, ct)
            .ConfigureAwait(false);
        bool tell = permissions is not null
            && permissions.HasPermission(Permissions.OmnichannelConversationRead)
            && VisibilityPolicy.CanSee(visibility, permissions.HasPermission(Permissions.OmnichannelConversationAssign), assignees, followUp.MemberId);
        return (tell, hasDevice);
    }

    private static FollowUpWrite Refused(OpStatus status) => new(status, Guid.Empty, null);

    private static NpgsqlCommand Command(OrganizationDbSession session, string sql, OrganizationId organizationId, params object[] parameters)
    {
        NpgsqlCommand cmd = new(sql, session.Connection, session.Transaction);
        _ = cmd.Parameters.AddWithValue(organizationId.Value);
        foreach (object parameter in parameters)
        {
            _ = cmd.Parameters.AddWithValue(parameter);
        }

        return cmd;
    }
}

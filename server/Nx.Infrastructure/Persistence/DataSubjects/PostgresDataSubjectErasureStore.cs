// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.DataSubjects;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Infrastructure.Persistence.Identity.Audit;
using Nx.Infrastructure.Persistence.Identity.Members;
using Nx.Infrastructure.Persistence.Identity.Organizations;
using Nx.Infrastructure.Persistence.Identity.Roles;
using Nx.Infrastructure.Persistence.Identity.StaffRecords;
using Nx.Infrastructure.Persistence.Omnichannel.Deals;
using Nx.Infrastructure.Persistence.Omnichannel.Routing;
using Nx.Infrastructure.Persistence.Storage;

namespace Nx.Infrastructure.Persistence.DataSubjects;

/// <summary>PostgreSQL <see cref="IDataSubjectErasureStore"/> running the member and contact erasure phases (one transaction each, idempotent) under forced RLS.</summary>
public sealed class PostgresDataSubjectErasureStore : IDataSubjectErasureStore
{
    private const int MaxScrubAttempts = 4;

    private static readonly string[] s_ownStateStatements =
    [
        DataSubjectSql.DeleteMemberRoutingAgents,
        DataSubjectSql.DeleteMemberRoutingCycleSlots,
        DataSubjectSql.DeleteMemberAgentStatus,
        DataSubjectSql.DeleteMemberHiddenMessages,
        DataSubjectSql.DeleteMemberConversationReads,
        DataSubjectSql.ResetMemberRoomSettings,
    ];

    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresDataSubjectErasureStore"/>.</summary>
    public PostgresDataSubjectErasureStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<DataSubjectMemberScrub> ScrubMemberAsync(
        OrganizationId organizationId,
        MemberId memberId,
        DateTimeOffset nowUtc,
        byte revokeReason,
        Func<Guid, Guid, AuditLogEntry> staffFileDeleted,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(staffFileDeleted);
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            // The scrub deletes role assignments: the permission lock before any row lock, as in every other writer of them.
            _ = await ExecAsync(db, OrganizationRoleSql.LockPermissionWrites, ct, organizationId.Value).ConfigureAwait(false);

            // Then the inbox locks of the accounts the member is an agent of, also before any row lock: a pick that runs
            // now ends first, and none refills a cycle with the member afterwards.
            foreach (Guid accountId in await ReadIdsAsync(db, DataSubjectSql.ListMemberRoutingAccounts, organizationId, memberId.Value, ct).ConfigureAwait(false))
            {
                await RoutingSessionQueries.LockAccountAsync(db, organizationId, accountId, ct).ConfigureAwait(false);
            }

            // The owner rows next, then the member row and its sessions: the order of disable. Another owner may have been
            // disabled, demoted or erased since the request was created, so the decision is taken again here.
            if (await OwnerGuard.LockOwnersAndCheckLastPermanentAsync(db, organizationId, memberId, nowUtc, ct).ConfigureAwait(false))
            {
                return new DataSubjectMemberScrub(true, []);
            }

            _ = await ExecAsync(db, MemberSql.LockMemberStatus, ct, organizationId.Value, memberId.Value).ConfigureAwait(false);

            List<DeviceSessionId> revoked = [];
            using (NpgsqlCommand ids = new(DataSubjectSql.LockActiveSessionIds, db.Connection, db.Transaction))
            {
                _ = ids.Parameters.AddWithValue(organizationId.Value);
                _ = ids.Parameters.AddWithValue(memberId.Value);
                NpgsqlDataReader r = await ids.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (r.ConfigureAwait(false))
                {
                    while (await r.ReadAsync(ct).ConfigureAwait(false))
                    {
                        revoked.Add(new DeviceSessionId(r.GetGuid(0)));
                    }
                }
            }

            _ = await ExecAsync(db, DataSubjectSql.QueueMemberExportObjects, ct, organizationId.Value, memberId.Value, nowUtc).ConfigureAwait(false);
            _ = await ExecAsync(db, DataSubjectSql.CancelMemberExports, ct, organizationId.Value, memberId.Value).ConfigureAwait(false);
            _ = await ExecAsync(db, DataSubjectSql.ScrubMember, ct, organizationId.Value, memberId.Value, nowUtc).ConfigureAwait(false);
            // Before the unlink, which takes away the way to the record: with a leaving date the CVs go.
            await DeleteStaffCvsAsync(db, organizationId, memberId, nowUtc, staffFileDeleted, ct).ConfigureAwait(false);
            _ = await ExecAsync(db, DataSubjectSql.UnlinkStaffRecord, ct, organizationId.Value, memberId.Value, nowUtc).ConfigureAwait(false);
            // After the scrub, which holds the member row: a first request that runs now waits and then makes no new value.
            _ = await ExecAsync(db, DataSubjectSql.DeleteMemberLocalDataKeyShare, ct, organizationId.Value, memberId.Value).ConfigureAwait(false);
            _ = await ExecAsync(db, DataSubjectSql.DeleteMemberRoles, ct, organizationId.Value, memberId.Value).ConfigureAwait(false);
            _ = await ExecAsync(db, DataSubjectSql.RevokeMemberSessions, ct, organizationId.Value, memberId.Value, nowUtc, (short)revokeReason).ConfigureAwait(false);
            _ = await ExecAsync(db, DataSubjectSql.DeleteMemberSessionTokenLookups, ct, organizationId.Value, memberId.Value).ConfigureAwait(false);
            _ = await ExecAsync(db, DataSubjectSql.DeleteMemberPushDevices, ct, organizationId.Value, memberId.Value).ConfigureAwait(false);
            foreach (string statement in s_ownStateStatements)
            {
                _ = await ExecAsync(db, statement, ct, organizationId.Value, memberId.Value).ConfigureAwait(false);
            }

            await db.CommitAsync(ct).ConfigureAwait(false);
            return new DataSubjectMemberScrub(false, revoked);
        }
    }

    private static async Task DeleteStaffCvsAsync(
        OrganizationDbSession db,
        OrganizationId organizationId,
        MemberId memberId,
        DateTimeOffset nowUtc,
        Func<Guid, Guid, AuditLogEntry> staffFileDeleted,
        CancellationToken ct)
    {
        List<Guid> records = [];
        using (NpgsqlCommand cmd = new(DataSubjectSql.LockLeftStaffRecords, db.Connection, db.Transaction))
        {
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(memberId.Value);
            NpgsqlDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (r.ConfigureAwait(false))
            {
                while (await r.ReadAsync(ct).ConfigureAwait(false))
                {
                    records.Add(r.GetGuid(0));
                }
            }
        }

        foreach (Guid recordId in records)
        {
            foreach ((Guid fileId, _) in await PostgresStaffFileStore
                .RemoveOfRecordAsync(db, organizationId, recordId, StaffFileSql.DeleteCvsOfRecord, nowUtc, ct)
                .ConfigureAwait(false))
            {
                await AuditLogWriter.InsertAuditLogAsync(db, organizationId, staffFileDeleted(recordId, fileId), ct).ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc />
    public async Task<int> DeleteMemberRelationsBatchAsync(OrganizationId organizationId, MemberId memberId, int limit, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            string[] statements =
            [
                DataSubjectSql.DeleteMemberFriendships,
                DataSubjectSql.DeleteMemberFriendRequests,
                DataSubjectSql.DeleteMemberRoomInvitations,
                DataSubjectSql.DeleteMemberConversationLabels,
                DataSubjectSql.DeleteMemberNotificationOutbox,
                DataSubjectSql.DeleteMemberAnnouncementReceipts,
                DataSubjectSql.DeleteMemberReactions,
                DataSubjectSql.DeleteMemberPollVotes,
            ];

            int total = 0;
            for (int i = 0; i < statements.Length && total < limit; i++)
            {
                total += await ExecAsync(db, statements[i], ct, organizationId.Value, memberId.Value, limit - total).ConfigureAwait(false);
            }

            await db.CommitAsync(ct).ConfigureAwait(false);
            return total;
        }
    }

    /// <inheritdoc />
    public async Task<int> DeleteMemberQuickRepliesBatchAsync(OrganizationId organizationId, MemberId memberId, DateTimeOffset nowUtc, int limit, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            int deleted = 0;
            HashSet<Guid> attachments = [];
            using (NpgsqlCommand cmd = new(DataSubjectSql.DeleteMemberQuickReplies, db.Connection, db.Transaction))
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(memberId.Value);
                _ = cmd.Parameters.AddWithValue(limit);
                NpgsqlDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (r.ConfigureAwait(false))
                {
                    while (await r.ReadAsync(ct).ConfigureAwait(false))
                    {
                        deleted++;
                        attachments.UnionWith(await r.GetFieldValueAsync<Guid[]>(0, ct).ConfigureAwait(false));
                    }
                }
            }

            if (attachments.Count > 0)
            {
                // Waits for a message that is storing one of the files. Reply rows first, then storage rows in id order, as the
                // quick-reply store does.
                _ = await ExecAsync(db, StorageSql.LockObjectsForRemoval, ct, organizationId.Value, attachments.ToArray()).ConfigureAwait(false);

                // A later statement of the same transaction, so its NOT EXISTS checks see that message and not the deleted replies.
                _ = await ExecAsync(db, StorageSql.QueueUnreferencedQuickReplyAttachments, ct, organizationId.Value, attachments.ToArray(), nowUtc).ConfigureAwait(false);
            }

            await db.CommitAsync(ct).ConfigureAwait(false);
            return deleted;
        }
    }

    /// <inheritdoc />
    public async Task<int> RemoveMemberOrganizationUnitAssignmentsBatchAsync(OrganizationId organizationId, MemberId memberId, int limit, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            int removed = await ExecAsync(db, OrganizationUnitSql.DeleteMemberOrganizationUnitAssignmentsBatch, ct, organizationId.Value, memberId.Value, limit).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
            return removed;
        }
    }

    /// <inheritdoc />
    public async Task<int> QueueMemberProfileObjectsAsync(OrganizationId organizationId, MemberId memberId, DateTimeOffset nowUtc, CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            int queued = await ExecAsync(db, DataSubjectSql.QueueMemberProfileObjects, ct, organizationId.Value, memberId.Value, nowUtc).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
            return queued;
        }
    }

    // ---- Contact erasure ----

    /// <inheritdoc />
    public async Task ReleaseMemberDealPipelinesAsync(OrganizationId organizationId, MemberId memberId, DateTimeOffset nowUtc, CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            // A change of the pipelines is decided one at a time.
            await DealSessionQueries.LockStagesAsync(db, organizationId, ct).ConfigureAwait(false);
            _ = await ExecAsync(db, DealPipelineSql.ReleaseOwned, ct, organizationId.Value, memberId.Value, nowUtc).ConfigureAwait(false);
            _ = await ExecAsync(db, DealPipelineSql.DeleteMemberships, ct, organizationId.Value, memberId.Value).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task ScrubContactAsync(OrganizationId organizationId, Guid contactId, DateTimeOffset nowUtc, CancellationToken ct = default)
    {
        for (int attempt = 0; attempt < MaxScrubAttempts; attempt++)
        {
            if (await this.TryScrubContactAsync(organizationId, contactId, nowUtc, ct).ConfigureAwait(false))
            {
                return;
            }
        }

        // The request stays in the queue and runs again.
        throw new InvalidOperationException("The contact's conversations kept changing while it was erased.");
    }

    // Returns false, with nothing stored, when a conversation joined the contact before its rows were locked: it would be
    // locked out of order.
    private async Task<bool> TryScrubContactAsync(OrganizationId organizationId, Guid contactId, DateTimeOffset nowUtc, CancellationToken ct)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            List<Guid> avatars = [];

            // Before any row lock, as in a merge: the step lock, conversations, contacts, deals, follow-ups.
            await DealSessionQueries.ShareStagesAsync(db, organizationId, ct).ConfigureAwait(false);
            HashSet<Guid> locked = [.. await ReadIdsAsync(db, DataSubjectSql.LockContactConversations, organizationId, contactId, ct).ConfigureAwait(false)];
            _ = await ExecAsync(db, DataSubjectSql.LockContactRows, ct, organizationId.Value, contactId).ConfigureAwait(false);
            if (!locked.IsSupersetOf(await ReadIdsAsync(db, DataSubjectSql.ListContactConversationIds, organizationId, contactId, ct).ConfigureAwait(false)))
            {
                return false;
            }

            using (NpgsqlCommand cmd = new(DataSubjectSql.ListContactAvatarObjects, db.Connection, db.Transaction))
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(contactId);
                NpgsqlDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (r.ConfigureAwait(false))
                {
                    while (await r.ReadAsync(ct).ConfigureAwait(false))
                    {
                        avatars.Add(r.GetGuid(0));
                    }
                }
            }

            // Provider ids are read before they are replaced so the matching inbound-event payloads can still be found.
            List<string> providerIds = [];
            using (NpgsqlCommand cmd = new(DataSubjectSql.ListContactProviderIds, db.Connection, db.Transaction))
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(contactId);
                NpgsqlDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (r.ConfigureAwait(false))
                {
                    while (await r.ReadAsync(ct).ConfigureAwait(false))
                    {
                        providerIds.Add(r.GetString(0));
                    }
                }
            }

            if (providerIds.Count > 0)
            {
                _ = await ExecAsync(db, DataSubjectSql.RedactContactInboundEvents, ct, organizationId.Value, providerIds.ToArray()).ConfigureAwait(false);
                _ = await ExecAsync(db, DataSubjectSql.ScrubContactFriendRequests, ct, organizationId.Value, providerIds.ToArray()).ConfigureAwait(false);
            }

            _ = await ExecAsync(db, DataSubjectSql.QueueContactExportObjects, ct, organizationId.Value, contactId, nowUtc).ConfigureAwait(false);
            _ = await ExecAsync(db, DataSubjectSql.CancelContactExports, ct, organizationId.Value, contactId).ConfigureAwait(false);
            _ = await ExecAsync(db, DataSubjectSql.ScrubContactConversationThreads, ct, organizationId.Value, contactId).ConfigureAwait(false);
            _ = await ExecAsync(db, DataSubjectSql.ScrubContact, ct, organizationId.Value, contactId, nowUtc).ConfigureAwait(false);
            _ = await ExecAsync(db, DataSubjectSql.ScrubContactIdentities, ct, organizationId.Value, contactId).ConfigureAwait(false);
            _ = await ExecAsync(db, DataSubjectSql.ScrubContactDeals, ct, organizationId.Value, contactId).ConfigureAwait(false);
            _ = await ExecAsync(db, DataSubjectSql.ScrubContactFollowUps, ct, organizationId.Value, contactId, nowUtc).ConfigureAwait(false);
            _ = await ExecAsync(db, DataSubjectSql.CloseContactFriendInvites, ct, organizationId.Value, contactId, nowUtc).ConfigureAwait(false);
            _ = await ExecAsync(db, DataSubjectSql.ClearContactFriendInviteControlIds, ct, organizationId.Value, contactId).ConfigureAwait(false);
            _ = await ExecAsync(db, DataSubjectSql.ClearContactStrangerMarks, ct, organizationId.Value, contactId).ConfigureAwait(false);
            if (avatars.Count > 0)
            {
                _ = await ExecAsync(db, DataSubjectSql.QueueUnreferencedOmniMedia, ct, organizationId.Value, avatars.ToArray(), nowUtc).ConfigureAwait(false);
            }

            await db.CommitAsync(ct).ConfigureAwait(false);
            return true;
        }
    }

    /// <inheritdoc />
    public async Task<int> BlankInboundMessagesBatchAsync(OrganizationId organizationId, Guid contactId, DateTimeOffset nowUtc, int limit, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            int blanked = 0;
            List<Guid> media = [];
            using (NpgsqlCommand cmd = new(DataSubjectSql.BlankInboundMessages, db.Connection, db.Transaction))
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(contactId);
                _ = cmd.Parameters.AddWithValue(limit);
                NpgsqlDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (r.ConfigureAwait(false))
                {
                    while (await r.ReadAsync(ct).ConfigureAwait(false))
                    {
                        blanked++;
                        if (!await r.IsDBNullAsync(0, ct).ConfigureAwait(false))
                        {
                            media.Add(r.GetGuid(0));
                        }
                    }
                }
            }

            if (media.Count > 0)
            {
                _ = await ExecAsync(db, DataSubjectSql.QueueUnreferencedOmniMedia, ct, organizationId.Value, media.ToArray(), nowUtc).ConfigureAwait(false);
            }

            await db.CommitAsync(ct).ConfigureAwait(false);
            return blanked;
        }
    }

    /// <inheritdoc />
    public async Task<int> AnonymiseGroupSenderBatchAsync(OrganizationId organizationId, Guid channelAccountId, string providerUserId, string pseudonym, int limit, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        ArgumentException.ThrowIfNullOrEmpty(providerUserId);
        ArgumentException.ThrowIfNullOrEmpty(pseudonym);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            int changed = await ExecAsync(db, DataSubjectSql.GroupSenderAnonymiseBatch, ct, organizationId.Value, channelAccountId, providerUserId, pseudonym, limit).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
            return changed;
        }
    }

    /// <inheritdoc />
    public async Task<int> AnonymiseGroupMentionBatchAsync(OrganizationId organizationId, Guid channelAccountId, string providerUserId, string pseudonym, int limit, CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        ArgumentException.ThrowIfNullOrEmpty(providerUserId);
        ArgumentException.ThrowIfNullOrEmpty(pseudonym);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            int changed = await ExecAsync(db, DataSubjectSql.GroupMentionAnonymiseBatch, ct, organizationId.Value, channelAccountId, providerUserId, pseudonym, limit).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
            return changed;
        }
    }

    private static async Task<List<Guid>> ReadIdsAsync(
        OrganizationDbSession db,
        string sql,
        OrganizationId organizationId,
        Guid contactId,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(sql, db.Connection, db.Transaction);
        _ = cmd.Parameters.AddWithValue(organizationId.Value);
        _ = cmd.Parameters.AddWithValue(contactId);
        List<Guid> ids = [];
        NpgsqlDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (r.ConfigureAwait(false))
        {
            while (await r.ReadAsync(ct).ConfigureAwait(false))
            {
                ids.Add(r.GetGuid(0));
            }
        }

        return ids;
    }

    private static async Task<int> ExecAsync(OrganizationDbSession db, string sql, CancellationToken ct, params object[] parameters)
    {
        using NpgsqlCommand cmd = new(sql, db.Connection, db.Transaction);
        for (int i = 0; i < parameters.Length; i++)
        {
            _ = cmd.Parameters.AddWithValue(parameters[i]);
        }

        return await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }
}

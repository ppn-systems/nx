// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.DataSubjects;
using Nx.Domain.Identifiers;

namespace Nx.Infrastructure.Persistence.DataSubjects;

/// <summary>PostgreSQL <see cref="IDataSubjectExportReader"/> reading the exported member data under forced RLS (every statement carries <c>organization_id</c>).</summary>
public sealed class PostgresDataSubjectExportReader : IDataSubjectExportReader
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresDataSubjectExportReader"/>.</summary>
    public PostgresDataSubjectExportReader(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<DataSubjectExportProfile?> GetExportProfileAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(DataSubjectSql.GetExportProfile, db.Connection, db.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(memberId.Value);
            NpgsqlDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (r.ConfigureAwait(false))
            {
                if (!await r.ReadAsync(ct).ConfigureAwait(false))
                {
                    return null;
                }

                return MapProfile(r);
            }
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportMembership>> ListExportMembershipsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        => DataSubjectRows.ReadRowsAsync(
            _dataSource,
            organizationId,
            DataSubjectSql.ListExportMemberships,
            cmd =>
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(memberId.Value);
            },
            static r => new DataSubjectExportMembership(r.GetGuid(0), r.GetInt16(1), r.GetInt16(2), r.GetFieldValue<DateTimeOffset>(3), r.GetInt64(4), r.GetInt64(5)),
            ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportMessage>> ListExportMessagesAsync(
        OrganizationId organizationId,
        MemberId memberId,
        DateTimeOffset afterCreatedAt,
        Guid afterMessageId,
        int limit,
        CancellationToken ct = default)
        => DataSubjectRows.ReadRowsAsync(
            _dataSource,
            organizationId,
            DataSubjectSql.ListExportMessages,
            cmd =>
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(memberId.Value);
                _ = cmd.Parameters.AddWithValue(afterCreatedAt);
                _ = cmd.Parameters.AddWithValue(afterMessageId);
                _ = cmd.Parameters.AddWithValue(limit);
            },
            static r => new DataSubjectExportMessage(
                r.GetGuid(0),
                r.GetGuid(1),
                r.GetInt64(2),
                r.GetFieldValue<DateTimeOffset>(3),
                r.IsDBNull(4) ? null : r.GetFieldValue<DateTimeOffset>(4),
                r.IsDBNull(5) ? null : r.GetFieldValue<DateTimeOffset>(5),
                r.GetInt16(6),
                r.IsDBNull(7) ? null : r.GetGuid(7),
                r.IsDBNull(8) ? null : r.GetString(8),
                r.IsDBNull(9) ? null : r.GetGuid(9),
                r.IsDBNull(10) ? null : r.GetFieldValue<DateTimeOffset>(10)),
            ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportPollVote>> ListExportPollVotesAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        => DataSubjectRows.ReadRowsAsync(
            _dataSource,
            organizationId,
            DataSubjectSql.ListExportPollVotes,
            cmd =>
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(memberId.Value);
            },
            static r => new DataSubjectExportPollVote(
                r.GetGuid(0),
                r.GetGuid(1),
                r.GetFieldValue<string[]>(2),
                r.GetFieldValue<DateTimeOffset>(3)),
            ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportPoll>> ListExportPollsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        => DataSubjectRows.ReadRowsAsync(
            _dataSource,
            organizationId,
            DataSubjectSql.ListExportPolls,
            cmd =>
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(memberId.Value);
            },
            static r => new DataSubjectExportPoll(r.GetGuid(0), r.GetGuid(1), r.GetFieldValue<string[]>(2)),
            ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportBoardItem>> ListExportBoardItemsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        => DataSubjectRows.ReadRowsAsync(
            _dataSource,
            organizationId,
            DataSubjectSql.ListExportBoardItems,
            cmd =>
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(memberId.Value);
            },
            static r => new DataSubjectExportBoardItem(
                r.GetGuid(0),
                r.GetGuid(1),
                r.GetInt16(2),
                r.GetString(3),
                r.GetString(4),
                r.IsDBNull(5) ? null : r.GetFieldValue<DateTimeOffset>(5),
                r.GetBoolean(6),
                r.GetFieldValue<DateTimeOffset>(7),
                r.GetFieldValue<DateTimeOffset>(8)),
            ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportFriendRequest>> ListExportFriendRequestsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        => DataSubjectRows.ReadRowsAsync(
            _dataSource,
            organizationId,
            DataSubjectSql.ListExportFriendRequests,
            cmd =>
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(memberId.Value);
            },
            static r => new DataSubjectExportFriendRequest(
                r.GetGuid(0),
                r.GetGuid(1),
                r.GetBoolean(2),
                r.IsDBNull(3) ? null : r.GetString(3),
                r.IsDBNull(4) ? null : r.GetString(4),
                r.GetInt16(5),
                r.GetFieldValue<DateTimeOffset>(6),
                r.GetFieldValue<DateTimeOffset>(7)),
            ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportPollAction>> ListExportPollActionsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        => DataSubjectRows.ReadRowsAsync(
            _dataSource,
            organizationId,
            DataSubjectSql.ListExportPollActions,
            cmd =>
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(memberId.Value);
            },
            static r => new DataSubjectExportPollAction(r.GetInt16(0), r.GetInt16(1), r.GetFieldValue<DateTimeOffset>(2)),
            ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportConversationLabel>> ListExportConversationLabelsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        => DataSubjectRows.ReadRowsAsync(
            _dataSource,
            organizationId,
            DataSubjectSql.ListExportConversationLabels,
            cmd =>
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(memberId.Value);
            },
            static r => new DataSubjectExportConversationLabel(r.GetGuid(0), r.GetString(1), r.GetInt16(2), r.GetInt32(3), r.GetFieldValue<DateTimeOffset>(4)),
            ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportReaction>> ListExportReactionsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        => DataSubjectRows.ReadRowsAsync(
            _dataSource,
            organizationId,
            DataSubjectSql.ListExportReactions,
            cmd =>
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(memberId.Value);
            },
            static r => new DataSubjectExportReaction(r.GetGuid(0), r.GetGuid(1), r.GetString(2), r.GetFieldValue<DateTimeOffset>(3)),
            ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportQuickReply>> ListExportQuickRepliesAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        => DataSubjectRows.ReadRowsAsync(
            _dataSource,
            organizationId,
            DataSubjectSql.ListExportQuickReplies,
            cmd =>
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(memberId.Value);
            },
            static r => new DataSubjectExportQuickReply(
                r.GetGuid(0),
                r.GetString(1),
                r.GetString(2),
                r.GetString(3),
                r.GetFieldValue<Guid[]>(4),
                r.GetBoolean(5),
                r.GetInt32(6),
                r.GetFieldValue<DateTimeOffset>(7),
                r.GetFieldValue<DateTimeOffset>(8)),
            ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportDealPipeline>> ListExportDealPipelinesAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        => DataSubjectRows.ReadRowsAsync(
            _dataSource,
            organizationId,
            DataSubjectSql.ListExportDealPipelines,
            cmd =>
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(memberId.Value);
            },
            static r => new DataSubjectExportDealPipeline(
                r.GetGuid(0),
                r.GetString(1),
                r.GetBoolean(2),
                r.GetFieldValue<DateTimeOffset>(3),
                r.GetFieldValue<DateTimeOffset>(4)),
            ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportAnnouncement>> ListExportAnnouncementsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        => DataSubjectRows.ReadRowsAsync(
            _dataSource,
            organizationId,
            DataSubjectSql.ListExportAnnouncements,
            cmd =>
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(memberId.Value);
            },
            static r => new DataSubjectExportAnnouncement(
                r.GetGuid(0),
                r.GetString(1),
                r.GetString(2),
                r.GetInt16(3),
                r.GetFieldValue<DateTimeOffset>(4),
                r.GetFieldValue<DateTimeOffset>(5),
                r.IsDBNull(6) ? null : r.GetFieldValue<DateTimeOffset>(6),
                r.GetFieldValue<DateTimeOffset>(7)),
            ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportAnnouncementReceipt>> ListExportAnnouncementReceiptsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        => DataSubjectRows.ReadRowsAsync(
            _dataSource,
            organizationId,
            DataSubjectSql.ListExportAnnouncementReceipts,
            cmd =>
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(memberId.Value);
            },
            static r => new DataSubjectExportAnnouncementReceipt(r.GetGuid(0), r.GetFieldValue<DateTimeOffset>(1)),
            ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportGroupMention>> ListGroupMentionsAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        string providerUserId,
        Guid afterMessageId,
        short afterOrdinal,
        int limit,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(providerUserId);

        return DataSubjectRows.ReadRowsAsync(
            _dataSource,
            organizationId,
            DataSubjectSql.GroupMentionList,
            cmd =>
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(channelAccountId);
                _ = cmd.Parameters.AddWithValue(providerUserId);
                _ = cmd.Parameters.AddWithValue(afterMessageId);
                _ = cmd.Parameters.AddWithValue(afterOrdinal);
                _ = cmd.Parameters.AddWithValue(limit);
            },
            static r => new DataSubjectExportGroupMention(
                r.GetGuid(0),
                r.GetGuid(1),
                r.GetInt64(2),
                r.GetInt16(3),
                r.GetInt32(4),
                r.GetInt32(5)),
            ct);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportGroupMessage>> ListGroupSenderMessagesAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        string providerUserId,
        DateTimeOffset afterCreatedAt,
        Guid afterMessageId,
        int limit,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(providerUserId);

        return DataSubjectRows.ReadRowsAsync(
            _dataSource,
            organizationId,
            DataSubjectSql.GroupSenderListMessages,
            cmd =>
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(channelAccountId);
                _ = cmd.Parameters.AddWithValue(providerUserId);
                _ = cmd.Parameters.AddWithValue(afterCreatedAt);
                _ = cmd.Parameters.AddWithValue(afterMessageId);
                _ = cmd.Parameters.AddWithValue(limit);
            },
            static r => new DataSubjectExportGroupMessage(
                r.GetGuid(0),
                r.GetGuid(1),
                r.GetInt64(2),
                r.GetFieldValue<DateTimeOffset>(3),
                r.IsDBNull(4) ? null : r.GetFieldValue<DateTimeOffset>(4),
                r.GetString(5),
                r.IsDBNull(6) ? null : r.GetString(6),
                r.IsDBNull(7) ? null : r.GetGuid(7),
                r.GetString(8),
                r.GetString(9),
                r.GetInt64(10),
                r.IsDBNull(11) ? [] : r.GetFieldValue<string[]>(11),
                r.IsDBNull(12) ? null : r.GetFieldValue<DateTimeOffset>(12)),
            ct);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportAttachment>> ListExportAttachmentsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        => DataSubjectRows.ReadRowsAsync(
            _dataSource,
            organizationId,
            DataSubjectSql.ListExportAttachments,
            cmd =>
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(memberId.Value);
            },
            static r => new DataSubjectExportAttachment(
                r.GetGuid(0),
                r.GetInt16(1),
                r.GetString(2),
                r.GetString(3),
                r.GetInt64(4),
                r.GetFieldValue<DateTimeOffset>(5),
                r.IsDBNull(6) ? null : r.GetFieldValue<DateTimeOffset>(6)),
            ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportAuditEvent>> ListExportAuditEventsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        => DataSubjectRows.ReadRowsAsync(
            _dataSource,
            organizationId,
            DataSubjectSql.ListExportAuditEvents,
            cmd =>
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(memberId.Value);
            },
            static r => new DataSubjectExportAuditEvent(
                r.GetGuid(0),
                r.GetInt16(1),
                r.GetFieldValue<DateTimeOffset>(2),
                r.GetInt16(3),
                r.IsDBNull(4) ? null : r.GetGuid(4),
                r.IsDBNull(5) ? null : r.GetGuid(5),
                r.IsDBNull(6) ? null : r.GetGuid(6),
                r.IsDBNull(7) ? null : r.GetString(7)),
            ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportAck>> ListExportAcknowledgementsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        => DataSubjectRows.ReadRowsAsync(
            _dataSource,
            organizationId,
            DataSubjectSql.ListExportAcknowledgements,
            cmd =>
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(memberId.Value);
            },
            static r => new DataSubjectExportAck(r.GetInt32(0), r.GetFieldValue<DateTimeOffset>(1)),
            ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportAnsweredWait>> ListExportAnsweredWaitsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        => DataSubjectRows.ReadRowsAsync(
            _dataSource,
            organizationId,
            DataSubjectSql.ListExportAnsweredWaits,
            cmd =>
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(memberId.Value);
            },
            static r => new DataSubjectExportAnsweredWait(r.GetGuid(0), r.GetFieldValue<DateTimeOffset>(1), r.GetFieldValue<DateTimeOffset>(2)),
            ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportReplyCount>> ListExportReplyCountsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        => DataSubjectRows.ReadRowsAsync(
            _dataSource,
            organizationId,
            DataSubjectSql.ListExportReplyCounts,
            cmd =>
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(memberId.Value);
            },
            static r => new DataSubjectExportReplyCount(r.GetFieldValue<DateTimeOffset>(0), r.GetGuid(1), r.GetInt32(2)),
            ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportSession>> ListExportSessionsAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        => DataSubjectRows.ReadRowsAsync(
            _dataSource,
            organizationId,
            DataSubjectSql.ListExportSessions,
            cmd =>
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(memberId.Value);
            },
            static r => new DataSubjectExportSession(
                r.GetGuid(0),
                r.GetString(1),
                r.GetFieldValue<DateTimeOffset>(2),
                r.GetFieldValue<DateTimeOffset>(3),
                r.IsDBNull(4) ? null : r.GetFieldValue<DateTimeOffset>(4),
                r.IsDBNull(5) ? null : r.GetInt16(5)),
            ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportContact>> ListExportContactsAsync(OrganizationId organizationId, Guid contactId, CancellationToken ct = default)
        => DataSubjectRows.ReadRowsAsync(
            _dataSource,
            organizationId,
            DataSubjectSql.ListExportContacts,
            cmd =>
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(contactId);
            },
            static r => new DataSubjectExportContact(
                r.GetGuid(0),
                r.IsDBNull(1) ? null : r.GetGuid(1),
                r.GetString(2),
                r.IsDBNull(3) ? null : r.GetString(3),
                r.GetString(4),
                r.IsDBNull(5) ? null : r.GetString(5),
                r.GetInt16(6),
                r.GetBoolean(7),
                r.GetFieldValue<DateTimeOffset>(8),
                r.GetFieldValue<DateTimeOffset>(9),
                r.GetInt16(10),
                r.GetInt16(11),
                r.GetInt16(12),
                r.GetString(13),
                r.GetInt16(14)),
            ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportContactIdentity>> ListExportContactIdentitiesAsync(OrganizationId organizationId, Guid[] contactIds, CancellationToken ct = default)
        => DataSubjectRows.ReadRowsAsync(
            _dataSource,
            organizationId,
            DataSubjectSql.ListExportContactIdentities,
            cmd =>
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(contactIds);
            },
            static r => new DataSubjectExportContactIdentity(r.GetGuid(0), r.GetInt16(1), r.GetString(2), r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4), r.GetFieldValue<DateTimeOffset>(5)),
            ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportContactConversation>> ListExportContactConversationsAsync(OrganizationId organizationId, Guid[] contactIds, CancellationToken ct = default)
        => DataSubjectRows.ReadRowsAsync(
            _dataSource,
            organizationId,
            DataSubjectSql.ListExportContactConversations,
            cmd =>
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(contactIds);
            },
            static r => new DataSubjectExportContactConversation(r.GetGuid(0), r.GetGuid(1), r.GetInt16(2), r.GetFieldValue<DateTimeOffset>(3), r.IsDBNull(4) ? null : r.GetFieldValue<DateTimeOffset>(4)),
            ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportContactMessage>> ListExportContactMessagesAsync(OrganizationId organizationId, Guid[] conversationIds, bool internalNotes, Guid afterConversationId, long afterSeq, int limit, CancellationToken ct = default)
        => DataSubjectRows.ReadRowsAsync(
            _dataSource,
            organizationId,
            DataSubjectSql.ListExportContactMessages,
            cmd =>
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(conversationIds);
                _ = cmd.Parameters.AddWithValue(afterConversationId);
                _ = cmd.Parameters.AddWithValue(afterSeq);
                _ = cmd.Parameters.AddWithValue(limit);
                _ = cmd.Parameters.AddWithValue(internalNotes);
            },
            static r => new DataSubjectExportContactMessage(
                r.GetGuid(0),
                r.GetInt64(1),
                r.GetGuid(2),
                r.GetInt16(3),
                r.GetFieldValue<DateTimeOffset>(4),
                r.IsDBNull(5) ? null : r.GetFieldValue<DateTimeOffset>(5),
                r.GetString(6),
                r.GetInt16(7)),
            ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportContactAttachment>> ListExportContactAttachmentsAsync(OrganizationId organizationId, Guid[] conversationIds, Guid afterConversationId, long afterSeq, int limit, CancellationToken ct = default)
        => DataSubjectRows.ReadRowsAsync(
            _dataSource,
            organizationId,
            DataSubjectSql.ListExportContactAttachments,
            cmd =>
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(conversationIds);
                _ = cmd.Parameters.AddWithValue(afterConversationId);
                _ = cmd.Parameters.AddWithValue(afterSeq);
                _ = cmd.Parameters.AddWithValue(limit);
            },
            static r => new DataSubjectExportContactAttachment(r.GetGuid(0), r.GetInt64(1), r.GetGuid(2), r.IsDBNull(3) ? null : r.GetGuid(3), r.GetString(4), r.GetString(5), r.GetInt64(6), r.IsDBNull(7) ? null : r.GetFieldValue<DateTimeOffset>(7)),
            ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportContactTag>> ListExportContactTagsAsync(OrganizationId organizationId, Guid[] conversationIds, CancellationToken ct = default)
        => DataSubjectRows.ReadRowsAsync(
            _dataSource,
            organizationId,
            DataSubjectSql.ListExportContactTags,
            cmd =>
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(conversationIds);
            },
            static r => new DataSubjectExportContactTag(r.GetGuid(0), r.GetString(1), r.GetFieldValue<DateTimeOffset>(2)),
            ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportContactDeal>> ListExportContactDealsAsync(OrganizationId organizationId, Guid[] contactIds, Guid afterDealId, int limit, CancellationToken ct = default)
        => DataSubjectRows.ReadRowsAsync(
            _dataSource,
            organizationId,
            DataSubjectSql.ListExportContactDeals,
            cmd =>
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(contactIds);
                _ = cmd.Parameters.AddWithValue(afterDealId);
                _ = cmd.Parameters.AddWithValue(limit);
            },
            static r => new DataSubjectExportContactDeal(
                r.GetGuid(0),
                r.GetGuid(1),
                r.GetString(2),
                r.GetInt16(3),
                r.GetString(4),
                r.IsDBNull(5) ? null : r.GetInt64(5),
                r.GetInt16(6),
                r.GetInt16(7),
                r.GetFieldValue<DateTimeOffset>(8),
                r.GetFieldValue<DateTimeOffset>(9),
                r.IsDBNull(10) ? null : r.GetFieldValue<DateTimeOffset>(10)),
            ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportContactFollowUp>> ListExportContactFollowUpsAsync(OrganizationId organizationId, Guid[] contactIds, Guid afterFollowUpId, int limit, CancellationToken ct = default)
        => DataSubjectRows.ReadRowsAsync(
            _dataSource,
            organizationId,
            DataSubjectSql.ListExportContactFollowUps,
            cmd =>
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(contactIds);
                _ = cmd.Parameters.AddWithValue(afterFollowUpId);
                _ = cmd.Parameters.AddWithValue(limit);
            },
            static r => new DataSubjectExportContactFollowUp(
                r.GetGuid(0),
                r.GetGuid(1),
                r.GetGuid(2),
                r.GetInt16(3),
                r.GetString(4),
                r.GetFieldValue<DateTimeOffset>(5),
                r.GetFieldValue<DateTimeOffset>(6),
                r.IsDBNull(7) ? null : r.GetFieldValue<DateTimeOffset>(7),
                r.IsDBNull(8) ? null : r.GetFieldValue<DateTimeOffset>(8),
                r.IsDBNull(9) ? null : r.GetFieldValue<DateTimeOffset>(9)),
            ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataSubjectExportContactFriendRequest>> ListExportContactFriendRequestsAsync(OrganizationId organizationId, Guid[] conversationIds, Guid afterConversationId, long afterSeq, int limit, CancellationToken ct = default)
        => DataSubjectRows.ReadRowsAsync(
            _dataSource,
            organizationId,
            DataSubjectSql.ListExportContactFriendRequests,
            cmd =>
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(conversationIds);
                _ = cmd.Parameters.AddWithValue(afterConversationId);
                _ = cmd.Parameters.AddWithValue(afterSeq);
                _ = cmd.Parameters.AddWithValue(limit);
            },
            static r => new DataSubjectExportContactFriendRequest(
                r.GetGuid(0),
                r.GetInt64(1),
                r.GetInt16(2),
                r.GetFieldValue<DateTimeOffset>(3),
                r.IsDBNull(4) ? null : r.GetFieldValue<DateTimeOffset>(4)),
            ct);

    private static DataSubjectExportProfile MapProfile(NpgsqlDataReader r)
        => new(
            r.GetGuid(0),
            r.GetString(1),
            r.IsDBNull(2) ? null : r.GetString(2),
            r.GetString(3),
            r.GetString(4),
            r.GetInt16(5),
            r.GetInt16(6),
            r.GetInt16(7),
            r.GetInt16(8),
            r.GetInt16(9),
            r.GetFieldValue<string[]>(10),
            r.GetFieldValue<DateTimeOffset>(11),
            r.IsDBNull(12) ? null : r.GetFieldValue<DateTimeOffset>(12),
            r.IsDBNull(13) ? null : r.GetGuid(13),
            r.IsDBNull(14) ? null : r.GetGuid(14),
            r.IsDBNull(15) ? null : r.GetFieldValue<DateTimeOffset>(15));
}

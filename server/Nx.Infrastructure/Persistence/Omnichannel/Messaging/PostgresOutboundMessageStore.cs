// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Infrastructure.Persistence.Storage;

namespace Nx.Infrastructure.Persistence.Omnichannel.Messaging;

/// <summary>
/// PostgreSQL implementation of <see cref="IOutboundMessageStore"/> for appending outbound messages and internal notes, using hand-written AOT-safe Npgsql commands
/// and transaction-scoped <c>FORCE ROW LEVEL SECURITY</c> via <see cref="OrganizationDbSession"/>.
/// </summary>
public sealed class PostgresOutboundMessageStore : IOutboundMessageStore
{
    private readonly NpgsqlDataSource _dataSource;
    private readonly TimeProvider _timeProvider;

    /// <summary>Initializes a new <see cref="PostgresOutboundMessageStore"/>.</summary>
    public PostgresOutboundMessageStore(NpgsqlDataSource dataSource, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public Task<AppendOutboundResult?> AppendOutboundMessageAsync(
        OrganizationId organizationId,
        Guid conversationId,
        Guid clientMessageId,
        MemberId senderMemberId,
        string body,
        ChannelAttachment? attachment,
        Guid? quotedMessageId,
        bool splitCaption,
        IReadOnlyList<ChannelMention> mentions,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(mentions);
        return this.AppendAuthoredAsync(
            organizationId,
            conversationId,
            clientMessageId,
            senderMemberId,
            body,
            attachment,
            MessageDirection.Outbound,
            quotedMessageId,
            splitCaption,
            mentions,
            ct);
    }

    /// <inheritdoc />
    public async Task<AppendOutboundResult?> FindByClientMessageIdAsync(
        OrganizationId organizationId,
        Guid conversationId,
        Guid clientMessageId,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand find = new(OutboundMessageSql.FindMessageByClientId, session.Connection, session.Transaction);
            Add(find, organizationId.Value);
            Add(find, conversationId);
            Add(find, clientMessageId);

            NpgsqlDataReader reader = await find.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                return await reader.ReadAsync(ct).ConfigureAwait(false)
                    ? new AppendOutboundResult(false, reader.GetInt64(0), reader.GetGuid(1), null)
                    : null;
            }
        }
    }

    /// <inheritdoc />
    public Task<AppendOutboundResult?> AppendInternalNoteAsync(
        OrganizationId organizationId,
        Guid conversationId,
        Guid clientMessageId,
        MemberId senderMemberId,
        string body,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(body);
        return this.AppendAuthoredAsync(
            organizationId,
            conversationId,
            clientMessageId,
            senderMemberId,
            body,
            null,
            MessageDirection.InternalNote,
            null,
            false,
            [],
            ct);
    }

    private async Task<AppendOutboundResult?> AppendAuthoredAsync(
        OrganizationId organizationId,
        Guid conversationId,
        Guid clientMessageId,
        MemberId senderMemberId,
        string body,
        ChannelAttachment? attachment,
        MessageDirection direction,
        Guid? quotedMessageId,
        bool splitCaption,
        IReadOnlyList<ChannelMention> mentions,
        CancellationToken ct)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            DateTimeOffset now = _timeProvider.GetUtcNow();
            bool isOutbound = direction == MessageDirection.Outbound;

            Guid channelAccountId;
            long lastSeq;
            using (NpgsqlCommand lockCmd = new(OutboundMessageSql.LockConversationById, session.Connection, session.Transaction))
            {
                Add(lockCmd, organizationId.Value);
                Add(lockCmd, conversationId);

                NpgsqlDataReader lockReader = await lockCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (lockReader.ConfigureAwait(false))
                {
                    if (!await lockReader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        return null;
                    }

                    channelAccountId = lockReader.GetGuid(0);
                    lastSeq = lockReader.GetInt64(1);
                }
            }

            // The storage row is locked after the conversation. A repeat of a stored send goes on and is answered as stored.
            if (attachment is not null
                && !await TryLockAttachmentAsync(session, organizationId, attachment.ObjectId, ct).ConfigureAwait(false))
            {
                using NpgsqlCommand stored = new(OutboundMessageSql.FindMessageByClientId, session.Connection, session.Transaction);
                Add(stored, organizationId.Value);
                Add(stored, conversationId);
                Add(stored, clientMessageId);
                if (await stored.ExecuteScalarAsync(ct).ConfigureAwait(false) is null)
                {
                    return new AppendOutboundResult(false, 0, Guid.Empty, null, AttachmentUnavailable: true);
                }
            }

            long seq = lastSeq + 1;
            Guid messageId = Guid.CreateVersion7();
            bool created;
            using (NpgsqlCommand insert = new(OutboundMessageSql.InsertAuthoredMessage, session.Connection, session.Transaction))
            {
                Add(insert, organizationId.Value);
                Add(insert, conversationId);
                Add(insert, seq);
                Add(insert, messageId);
                Add(insert, (short)direction);
                Add(insert, clientMessageId);
                Add(insert, senderMemberId.Value);
                Add(insert, body);
                Add(insert, attachment?.ObjectId);
                Add(insert, attachment?.FileName ?? string.Empty);
                Add(insert, attachment?.ContentType ?? string.Empty);
                Add(insert, attachment?.SizeBytes ?? 0L);
                Add(insert, (short)(isOutbound ? DeliveryState.Pending : DeliveryState.None));
                Add(insert, now);
                Add(insert, quotedMessageId);
                created = await insert.ExecuteScalarAsync(ct).ConfigureAwait(false) is not null;
            }

            if (!created)
            {
                using NpgsqlCommand find = new(OutboundMessageSql.FindMessageByClientId, session.Connection, session.Transaction);
                Add(find, organizationId.Value);
                Add(find, conversationId);
                Add(find, clientMessageId);

                long existingSeq;
                Guid existingId;
                NpgsqlDataReader findReader = await find.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (findReader.ConfigureAwait(false))
                {
                    _ = await findReader.ReadAsync(ct).ConfigureAwait(false);
                    existingSeq = findReader.GetInt64(0);
                    existingId = findReader.GetGuid(1);
                }

                Guid? existingJob = null;
                if (isOutbound)
                {
                    using NpgsqlCommand jobCmd = new(OutboundMessageSql.FindJobIdForMessage, session.Connection, session.Transaction);
                    Add(jobCmd, organizationId.Value);
                    Add(jobCmd, existingId);
                    object? scalar = await jobCmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
                    existingJob = scalar is Guid jobId ? jobId : null;
                }

                return new AppendOutboundResult(false, existingSeq, existingId, existingJob);
            }

            for (int ordinal = 0; ordinal < mentions.Count; ordinal++)
            {
                ChannelMention mention = mentions[ordinal];
                using NpgsqlCommand mentionCmd = new(OutboundMessageSql.InsertOutboundMention, session.Connection, session.Transaction);
                Add(mentionCmd, organizationId.Value);
                Add(mentionCmd, conversationId);
                Add(mentionCmd, seq);
                Add(mentionCmd, (short)ordinal);
                Add(mentionCmd, mention.ProviderUserId);
                Add(mentionCmd, mention.Offset);
                Add(mentionCmd, mention.Length);
                _ = await mentionCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            Guid? newJobId = null;
            if (isOutbound)
            {
                // A split caption is two jobs of one message: the attachment first, the text second (claimable only after the first is sent).
                bool split = splitCaption && attachment is not null && body.Length > 0;
                OutboundPart first = split ? OutboundPart.Attachment : OutboundPart.Whole;
                newJobId = Guid.CreateVersion7();
                await InsertJobAsync(session, organizationId, newJobId.Value, channelAccountId, conversationId, messageId, now, first, ct).ConfigureAwait(false);
                if (split)
                {
                    await InsertJobAsync(session, organizationId, Guid.CreateVersion7(), channelAccountId, conversationId, messageId, now, OutboundPart.Text, ct).ConfigureAwait(false);
                }
            }

            using (NpgsqlBatch append = new(session.Connection, session.Transaction))
            {
                NpgsqlBatchCommand hold = new(MessageAppendSql.LockConversationContact);
                Add(hold, organizationId.Value);
                Add(hold, conversationId);
                NpgsqlBatchCommand update = new(MessageAppendSql.UpdateConversationAfterMessage);
                Add(update, organizationId.Value);
                Add(update, conversationId);
                Add(update, seq);
                Add(update, now);
                Add(update, false);
                Add(update, now);
                Add(update, isOutbound);
                Add(update, messageId);
                Add(update, senderMemberId.Value);
                append.BatchCommands.Add(hold);
                append.BatchCommands.Add(update);
                _ = await append.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return new AppendOutboundResult(true, seq, messageId, newJobId);
        }
    }

    private static async Task<bool> TryLockAttachmentAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        Guid objectId,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(StorageSql.LockCommittedObjects, session.Connection, session.Transaction);
        Add(cmd, organizationId.Value);
        Add(cmd, new[] { objectId });
        return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is not null;
    }

    private static async Task InsertJobAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        Guid jobId,
        Guid channelAccountId,
        Guid conversationId,
        Guid messageId,
        DateTimeOffset now,
        OutboundPart part,
        CancellationToken ct)
    {
        using NpgsqlCommand job = new(OutboundMessageSql.InsertOutboundJob, session.Connection, session.Transaction);
        Add(job, organizationId.Value);
        Add(job, jobId);
        Add(job, channelAccountId);
        Add(job, conversationId);
        Add(job, messageId);
        Add(job, now);
        Add(job, (short)OutboundJobKind.Send);
        Add(job, (short)0);
        Add(job, (short)part);
        _ = await job.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static void Add(NpgsqlCommand cmd, object? value)
        => _ = cmd.Parameters.AddWithValue(value ?? DBNull.Value);

    private static void Add(NpgsqlBatchCommand cmd, object? value)
        => _ = cmd.Parameters.AddWithValue(value ?? DBNull.Value);
}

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
            find.AddValue(organizationId.Value);
            find.AddValue(conversationId);
            find.AddValue(clientMessageId);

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
                lockCmd.AddValue(organizationId.Value);
                lockCmd.AddValue(conversationId);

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
                stored.AddValue(organizationId.Value);
                stored.AddValue(conversationId);
                stored.AddValue(clientMessageId);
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
                insert.AddValue(organizationId.Value);
                insert.AddValue(conversationId);
                insert.AddValue(seq);
                insert.AddValue(messageId);
                insert.AddValue((short)direction);
                insert.AddValue(clientMessageId);
                insert.AddValue(senderMemberId.Value);
                insert.AddValue(body);
                insert.AddValue(attachment?.ObjectId);
                insert.AddValue(attachment?.FileName ?? string.Empty);
                insert.AddValue(attachment?.ContentType ?? string.Empty);
                insert.AddValue(attachment?.SizeBytes ?? 0L);
                insert.AddValue((short)(isOutbound ? DeliveryState.Pending : DeliveryState.None));
                insert.AddValue(now);
                insert.AddValue(quotedMessageId);
                created = await insert.ExecuteScalarAsync(ct).ConfigureAwait(false) is not null;
            }

            if (!created)
            {
                using NpgsqlCommand find = new(OutboundMessageSql.FindMessageByClientId, session.Connection, session.Transaction);
                find.AddValue(organizationId.Value);
                find.AddValue(conversationId);
                find.AddValue(clientMessageId);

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
                    jobCmd.AddValue(organizationId.Value);
                    jobCmd.AddValue(existingId);
                    object? scalar = await jobCmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
                    existingJob = scalar is Guid jobId ? jobId : null;
                }

                return new AppendOutboundResult(false, existingSeq, existingId, existingJob);
            }

            for (int ordinal = 0; ordinal < mentions.Count; ordinal++)
            {
                ChannelMention mention = mentions[ordinal];
                using NpgsqlCommand mentionCmd = new(OutboundMessageSql.InsertOutboundMention, session.Connection, session.Transaction);
                mentionCmd.AddValue(organizationId.Value);
                mentionCmd.AddValue(conversationId);
                mentionCmd.AddValue(seq);
                mentionCmd.AddValue((short)ordinal);
                mentionCmd.AddValue(mention.ProviderUserId);
                mentionCmd.AddValue(mention.Offset);
                mentionCmd.AddValue(mention.Length);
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
                hold.AddValue(organizationId.Value);
                hold.AddValue(conversationId);
                NpgsqlBatchCommand update = new(MessageAppendSql.UpdateConversationAfterMessage);
                update.AddValue(organizationId.Value);
                update.AddValue(conversationId);
                update.AddValue(seq);
                update.AddValue(now);
                update.AddValue(false);
                update.AddValue(now);
                update.AddValue(isOutbound);
                update.AddValue(messageId);
                update.AddValue(senderMemberId.Value);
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
        cmd.AddValue(organizationId.Value);
        cmd.AddValue(new[] { objectId });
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
        job.AddValue(organizationId.Value);
        job.AddValue(jobId);
        job.AddValue(channelAccountId);
        job.AddValue(conversationId);
        job.AddValue(messageId);
        job.AddValue(now);
        job.AddValue((short)OutboundJobKind.Send);
        job.AddValue((short)0);
        job.AddValue((short)part);
        _ = await job.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;

namespace Nx.Infrastructure.Persistence;

public sealed partial class PostgresOmnichannelStore
{
    /// <inheritdoc />
    public Task<AppendOutboundResult?> AppendOutboundMessageAsync(
        OrganizationId organizationId,
        Guid conversationId,
        Guid clientMessageId,
        MemberId senderMemberId,
        string body,
        OmniAttachment? attachment,
        Guid? quotedMessageId = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(body);
        return this.AppendAuthoredAsync(
            organizationId,
            conversationId,
            clientMessageId,
            senderMemberId,
            body,
            attachment,
            MessageDirection.Outbound,
            quotedMessageId,
            ct);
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
            ct);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<OutboundJobRecord>> ClaimOutboundJobsAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        int limit,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OmnichannelSql.ClaimOutboundJobs, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, channelAccountId);
            Add(cmd, limit);

            List<OutboundJobRecord> rows = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    rows.Add(await OmnichannelDataReaderMapper.ReadOutboundJobAsync(reader, ct).ConfigureAwait(false));
                }
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return rows;
        }
    }

    /// <inheritdoc />
    public async Task<OutboundDispatch?> GetOutboundDispatchAsync(
        OrganizationId organizationId,
        Guid jobId,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OmnichannelSql.GetOutboundDispatch, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, jobId);

            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    return null;
                }

                Guid? attachment = await reader.IsDBNullAsync(6, ct).ConfigureAwait(false) ? null : reader.GetGuid(6);
                return new OutboundDispatch(
                    reader.GetGuid(0),
                    reader.GetGuid(1),
                    reader.GetGuid(2),
                    reader.GetGuid(3),
                    reader.GetString(4),
                    reader.GetString(5),
                    attachment,
                    await reader.ReadNullableGuidAsync(7, ct).ConfigureAwait(false));
            }
        }
    }

    /// <inheritdoc />
    public async Task CompleteOutboundJobAsync(
        OrganizationId organizationId,
        Guid jobId,
        string providerMessageId,
        string providerCliMessageId = "",
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerMessageId);
        ArgumentNullException.ThrowIfNull(providerCliMessageId);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            Guid? messageId;
            using (NpgsqlCommand cmd = new(OmnichannelSql.CompleteOutboundJob, session.Connection, session.Transaction))
            {
                Add(cmd, organizationId.Value);
                Add(cmd, jobId);
                Add(cmd, providerMessageId);
                object? scalar = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
                messageId = scalar is Guid id ? id : null;
            }

            if (messageId is { } message)
            {
                using NpgsqlCommand sent = new(OmnichannelSql.MarkMessageSent, session.Connection, session.Transaction);
                Add(sent, organizationId.Value);
                Add(sent, message);
                Add(sent, providerMessageId);
                Add(sent, providerCliMessageId);
                _ = await sent.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task FailOutboundJobAsync(
        OrganizationId organizationId,
        Guid jobId,
        string errorMessage,
        DateTimeOffset? retryAt,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(errorMessage);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            Guid? messageId = null;
            bool permanent = false;
            bool isSend = true;
            using (NpgsqlCommand cmd = new(OmnichannelSql.FailOutboundJob, session.Connection, session.Transaction))
            {
                Add(cmd, organizationId.Value);
                Add(cmd, jobId);
                Add(cmd, errorMessage);
                Add(cmd, retryAt?.ToUniversalTime());

                NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    if (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        messageId = reader.GetGuid(0);
                        permanent = (OutboundJobState)reader.GetInt16(1) == OutboundJobState.Failed;
                        isSend = (OutboundJobKind)reader.GetInt16(2) == OutboundJobKind.Send;
                    }
                }
            }

            // A failed recall or reaction never marks the target message as failed.
            if (permanent && isSend && messageId is { } message)
            {
                using NpgsqlCommand failed = new(OmnichannelSql.MarkMessageFailed, session.Connection, session.Transaction);
                Add(failed, organizationId.Value);
                Add(failed, message);
                _ = await failed.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<bool> MarkOutboundSendStartedAsync(OrganizationId organizationId, Guid jobId, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OmnichannelSql.MarkOutboundSendStarted, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, jobId);
            object? scalar = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return scalar is not null;
        }
    }

    /// <inheritdoc />
    public async Task ReleaseUnstartedOutboundJobsAsync(OrganizationId organizationId, IReadOnlyCollection<Guid> jobIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(jobIds);
        if (jobIds.Count == 0)
        {
            return;
        }

        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OmnichannelSql.ReleaseUnstartedOutboundJobs, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, jobIds.ToArray());
            _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<OutboundReclaimResult> ReclaimStaleOutboundJobsAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        TimeSpan claimLease,
        TimeSpan sendLease,
        int maxAttempts,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxAttempts);
        ArgumentOutOfRangeException.ThrowIfLessThan(claimLease, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(sendLease, TimeSpan.Zero);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            int requeued = 0;
            using (NpgsqlCommand requeue = new(OmnichannelSql.RequeueStaleOutboundJobs, session.Connection, session.Transaction))
            {
                AddReclaimParameters(requeue, organizationId, channelAccountId, claimLease, sendLease, maxAttempts);
                NpgsqlDataReader reader = await requeue.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        requeued++;
                    }
                }
            }

            int failed = 0;
            List<Guid> failedSendMessages = [];
            using (NpgsqlCommand fail = new(OmnichannelSql.FailStaleOutboundJobs, session.Connection, session.Transaction))
            {
                AddReclaimParameters(fail, organizationId, channelAccountId, claimLease, sendLease, maxAttempts);
                NpgsqlDataReader reader = await fail.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        failed++;
                        if ((OutboundJobKind)reader.GetInt16(1) == OutboundJobKind.Send)
                        {
                            failedSendMessages.Add(reader.GetGuid(0));
                        }
                    }
                }
            }

            if (failedSendMessages.Count > 0)
            {
                using NpgsqlCommand messages = new(OmnichannelSql.MarkMessagesFailed, session.Connection, session.Transaction);
                Add(messages, organizationId.Value);
                Add(messages, failedSendMessages.ToArray());
                _ = await messages.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return new OutboundReclaimResult(requeued, failed);
        }
    }

    private static void AddReclaimParameters(
        NpgsqlCommand cmd,
        OrganizationId organizationId,
        Guid channelAccountId,
        TimeSpan claimLease,
        TimeSpan sendLease,
        int maxAttempts)
    {
        Add(cmd, organizationId.Value);
        Add(cmd, channelAccountId);
        Add(cmd, claimLease.TotalSeconds);
        Add(cmd, sendLease.TotalSeconds);
        Add(cmd, maxAttempts);
    }

    private async Task<AppendOutboundResult?> AppendAuthoredAsync(
        OrganizationId organizationId,
        Guid conversationId,
        Guid clientMessageId,
        MemberId senderMemberId,
        string body,
        OmniAttachment? attachment,
        MessageDirection direction,
        Guid? quotedMessageId,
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
            using (NpgsqlCommand lockCmd = new(OmnichannelSql.LockConversationById, session.Connection, session.Transaction))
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

            long seq = lastSeq + 1;
            Guid messageId = Guid.CreateVersion7();
            bool created;
            using (NpgsqlCommand insert = new(OmnichannelSql.InsertAuthoredMessage, session.Connection, session.Transaction))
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
                using NpgsqlCommand find = new(OmnichannelSql.FindMessageByClientId, session.Connection, session.Transaction);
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
                    using NpgsqlCommand jobCmd = new(OmnichannelSql.FindJobIdForMessage, session.Connection, session.Transaction);
                    Add(jobCmd, organizationId.Value);
                    Add(jobCmd, existingId);
                    object? scalar = await jobCmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
                    existingJob = scalar is Guid jobId ? jobId : null;
                }

                return new AppendOutboundResult(false, existingSeq, existingId, existingJob);
            }

            Guid? newJobId = null;
            if (isOutbound)
            {
                newJobId = Guid.CreateVersion7();
                using NpgsqlCommand job = new(OmnichannelSql.InsertOutboundJob, session.Connection, session.Transaction);
                Add(job, organizationId.Value);
                Add(job, newJobId.Value);
                Add(job, channelAccountId);
                Add(job, conversationId);
                Add(job, messageId);
                Add(job, now);
                Add(job, (short)OutboundJobKind.Send);
                Add(job, (short)0);
                _ = await job.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            using (NpgsqlCommand update = new(OmnichannelSql.UpdateConversationAfterMessage, session.Connection, session.Transaction))
            {
                Add(update, organizationId.Value);
                Add(update, conversationId);
                Add(update, seq);
                Add(update, now);
                Add(update, false);
                Add(update, now);
                Add(update, isOutbound);
                _ = await update.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return new AppendOutboundResult(true, seq, messageId, newJobId);
        }
    }
}

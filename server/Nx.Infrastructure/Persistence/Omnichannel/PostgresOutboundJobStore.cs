// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;

namespace Nx.Infrastructure.Persistence.Omnichannel;

/// <summary>
/// PostgreSQL implementation of <see cref="IOutboundJobStore"/> for the outbound delivery job queue, using hand-written AOT-safe Npgsql commands
/// and transaction-scoped <c>FORCE ROW LEVEL SECURITY</c> via <see cref="OrganizationDbSession"/>.
/// </summary>
public sealed class PostgresOutboundJobStore : IOutboundJobStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresOutboundJobStore"/>.</summary>
    public PostgresOutboundJobStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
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
            using NpgsqlCommand cmd = new(OutboundJobSql.ClaimOutboundJobs, session.Connection, session.Transaction);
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
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(OutboundJobSql.GetOutboundDispatch);
            Add(first, organizationId.Value);
            Add(first, jobId);

            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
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
                    await reader.ReadNullableGuidAsync(7, ct).ConfigureAwait(false),
                    (OutboundPart)reader.GetInt16(8),
                    (ChannelConversationKind)(byte)reader.GetInt16(9));
            }
        }
    }

    /// <inheritdoc />
    public async Task<QuoteDispatch?> GetQuoteDispatchAsync(OrganizationId organizationId, Guid jobId, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(OutboundJobSql.GetQuoteDispatch);
            Add(first, organizationId.Value);
            Add(first, jobId);

            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    return null;
                }

                return new QuoteDispatch(
                    reader.GetGuid(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.GetString(4),
                    reader.GetString(5),
                    reader.GetInt64(6));
            }
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ChannelMention>> GetOutboundMentionsAsync(OrganizationId organizationId, Guid jobId, CancellationToken ct)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(OutboundJobSql.GetOutboundMentions);
            Add(first, organizationId.Value);
            Add(first, jobId);

            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                List<ChannelMention> mentions = [];
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    mentions.Add(new ChannelMention(reader.GetString(0), reader.GetInt32(1), reader.GetInt32(2)));
                }

                return mentions;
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
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            Guid? messageId = null;
            OutboundPart part = OutboundPart.Whole;
            NpgsqlBatchCommand first = session.CreateFirstCommand(OutboundJobSql.CompleteOutboundJob);
            Add(first, organizationId.Value);
            Add(first, jobId);
            Add(first, providerMessageId);
            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    messageId = reader.GetGuid(0);
                    part = (OutboundPart)reader.GetInt16(1);
                }
            }

            if (messageId is { } message)
            {
                // The text part never overwrites the provider ids of the file the recall and reaction jobs target.
                if (part != OutboundPart.Text)
                {
                    using NpgsqlCommand sent = new(OutboundJobSql.MarkMessageSent, session.Connection, session.Transaction);
                    Add(sent, organizationId.Value);
                    Add(sent, message);
                    Add(sent, providerMessageId);
                    Add(sent, providerCliMessageId);
                    Add(sent, part == OutboundPart.Whole);
                    _ = await sent.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                if (part == OutboundPart.Text)
                {
                    using NpgsqlCommand delivered = new(OutboundJobSql.MarkMessageDelivered, session.Connection, session.Transaction);
                    Add(delivered, organizationId.Value);
                    Add(delivered, message);
                    _ = await delivered.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }
                else if (part == OutboundPart.Attachment)
                {
                    // Wake the connector for the text part now instead of at the next sweep (ids only).
                    using NpgsqlCommand notify = new(OutboundJobSql.NotifyPendingTextPart, session.Connection, session.Transaction);
                    Add(notify, organizationId.Value);
                    Add(notify, message);
                    _ = await notify.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }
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
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            Guid? messageId = null;
            bool permanent = false;
            bool isSend = true;
            OutboundPart part = OutboundPart.Whole;
            NpgsqlBatchCommand first = session.CreateFirstCommand(OutboundJobSql.FailOutboundJob);
            Add(first, organizationId.Value);
            Add(first, jobId);
            Add(first, errorMessage);
            Add(first, retryAt?.ToUniversalTime());

            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    messageId = reader.GetGuid(0);
                    permanent = (OutboundJobState)reader.GetInt16(1) == OutboundJobState.Failed;
                    isSend = (OutboundJobKind)reader.GetInt16(2) == OutboundJobKind.Send;
                    part = (OutboundPart)reader.GetInt16(3);
                }
            }

            // A failed recall or reaction never marks the target message as failed.
            if (permanent && isSend && messageId is { } message)
            {
                using NpgsqlCommand failed = new(OutboundJobSql.MarkMessageFailed, session.Connection, session.Transaction);
                Add(failed, organizationId.Value);
                Add(failed, message);
                Add(failed, (short)OutboundFailureReasons.Of(errorMessage));
                _ = await failed.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                if (part == OutboundPart.Attachment)
                {
                    await FailDependentTextPartsAsync(session, organizationId, [message], ct).ConfigureAwait(false);
                }
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task DeferOutboundJobAsync(
        OrganizationId organizationId,
        Guid jobId,
        string errorMessage,
        DateTimeOffset retryAt,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(errorMessage);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(OutboundJobSql.DeferOutboundJob);
            Add(first, organizationId.Value);
            Add(first, jobId);
            Add(first, errorMessage);
            Add(first, retryAt.ToUniversalTime());
            _ = await session.ExecuteFirstNonQueryAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task FailOutboundJobsAsync(
        OrganizationId organizationId,
        IReadOnlyCollection<Guid> jobIds,
        string errorMessage,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(jobIds);
        ArgumentNullException.ThrowIfNull(errorMessage);
        if (jobIds.Count == 0)
        {
            return;
        }

        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            Dictionary<Guid, short> failedSendMessages = [];
            List<Guid> failedAttachmentMessages = [];
            NpgsqlBatchCommand first = session.CreateFirstCommand(OutboundJobSql.FailOutboundJobs);
            Add(first, organizationId.Value);
            Add(first, jobIds.ToArray());
            Add(first, errorMessage);

            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    if ((OutboundJobKind)reader.GetInt16(1) == OutboundJobKind.Send)
                    {
                        AddFailedSend(reader, failedSendMessages, failedAttachmentMessages);
                    }
                }
            }

            await MarkFailedMessagesAsync(session, organizationId, failedSendMessages, failedAttachmentMessages, ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<bool> MarkOutboundSendStartedAsync(OrganizationId organizationId, Guid jobId, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(OutboundJobSql.MarkOutboundSendStarted);
            Add(first, organizationId.Value);
            Add(first, jobId);
            object? scalar = await session.ExecuteFirstScalarAsync(ct).ConfigureAwait(false);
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
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(OutboundJobSql.ReleaseUnstartedOutboundJobs);
            Add(first, organizationId.Value);
            Add(first, jobIds.ToArray());
            _ = await session.ExecuteFirstNonQueryAsync(ct).ConfigureAwait(false);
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
            using (NpgsqlCommand requeue = new(OutboundJobSql.RequeueStaleOutboundJobs, session.Connection, session.Transaction))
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

            int failed;
            using (NpgsqlCommand fail = new(OutboundJobSql.FailStaleOutboundJobs, session.Connection, session.Transaction))
            {
                AddReclaimParameters(fail, organizationId, channelAccountId, claimLease, sendLease, maxAttempts);
                failed = await FailClaimedAsync(session, organizationId, fail, ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return new OutboundReclaimResult(requeued, failed);
        }
    }

    /// <inheritdoc />
    public async Task<int> FailStaleOutboundJobsAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        TimeSpan claimLease,
        TimeSpan sendLease,
        string errorMessage,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(errorMessage);
        ArgumentOutOfRangeException.ThrowIfLessThan(claimLease, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(sendLease, TimeSpan.Zero);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            int failed;
            using (NpgsqlCommand fail = new(OutboundJobSql.FailStaleInactiveOutboundJobs, session.Connection, session.Transaction))
            {
                Add(fail, organizationId.Value);
                Add(fail, channelAccountId);
                Add(fail, claimLease.TotalSeconds);
                Add(fail, sendLease.TotalSeconds);
                Add(fail, errorMessage);
                failed = await FailClaimedAsync(session, organizationId, fail, ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return failed;
        }
    }

    // Reads one failed send job row (message_id, kind, part, last_error). The attachment part's reason wins over that of
    // another part of the same message.
    private static void AddFailedSend(NpgsqlDataReader reader, Dictionary<Guid, short> messages, List<Guid> attachmentMessages)
    {
        Guid messageId = reader.GetGuid(0);
        short reason = (short)OutboundFailureReasons.Of(reader.GetString(3));
        if ((OutboundPart)reader.GetInt16(2) == OutboundPart.Attachment)
        {
            attachmentMessages.Add(messageId);
            messages[messageId] = reason;
        }
        else
        {
            _ = messages.TryAdd(messageId, reason);
        }
    }

    // Runs a statement that fails claimed jobs and returns (message_id, kind, part, last_error), then settles their messages.
    private static async Task<int> FailClaimedAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        NpgsqlCommand fail,
        CancellationToken ct)
    {
        int failed = 0;
        Dictionary<Guid, short> failedSendMessages = [];
        List<Guid> failedAttachmentMessages = [];
        NpgsqlDataReader reader = await fail.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                failed++;
                if ((OutboundJobKind)reader.GetInt16(1) == OutboundJobKind.Send)
                {
                    AddFailedSend(reader, failedSendMessages, failedAttachmentMessages);
                }
            }
        }

        await MarkFailedMessagesAsync(session, organizationId, failedSendMessages, failedAttachmentMessages, ct).ConfigureAwait(false);
        return failed;
    }

    // Marks the messages of permanently failed send jobs as failed and fails the text parts that depended on a failed attachment part.
    private static async Task MarkFailedMessagesAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        Dictionary<Guid, short> failedSendMessages,
        List<Guid> failedAttachmentMessages,
        CancellationToken ct)
    {
        if (failedSendMessages.Count > 0)
        {
            using NpgsqlCommand messages = new(OutboundJobSql.MarkMessagesFailed, session.Connection, session.Transaction);
            Add(messages, organizationId.Value);
            Add(messages, failedSendMessages.Keys.ToArray());
            Add(messages, failedSendMessages.Values.ToArray());
            _ = await messages.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        if (failedAttachmentMessages.Count > 0)
        {
            await FailDependentTextPartsAsync(session, organizationId, failedAttachmentMessages, ct).ConfigureAwait(false);
        }
    }

    // A text part can never follow a failed attachment part, so it fails with it instead of waiting forever.
    private static async Task FailDependentTextPartsAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        List<Guid> messageIds,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(OutboundJobSql.FailDependentTextParts, session.Connection, session.Transaction);
        Add(cmd, organizationId.Value);
        Add(cmd, messageIds.ToArray());
        _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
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
    private static void Add(NpgsqlCommand cmd, object? value)
        => _ = cmd.Parameters.AddWithValue(value ?? DBNull.Value);

    private static void Add(NpgsqlBatchCommand cmd, object? value)
        => _ = cmd.Parameters.AddWithValue(value ?? DBNull.Value);
}

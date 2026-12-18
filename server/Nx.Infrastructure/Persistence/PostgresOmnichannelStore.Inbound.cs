// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Inbox;

namespace Nx.Infrastructure.Persistence;

public sealed partial class PostgresOmnichannelStore
{
    /// <inheritdoc />
    public async Task<bool> TryEnqueueInboundEventAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        string providerEventKey,
        string payloadJson,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerEventKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(payloadJson);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OmnichannelSql.TryEnqueueInboundEvent, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, Guid.CreateVersion7());
            Add(cmd, channelAccountId);
            Add(cmd, providerEventKey);
            Add(cmd, payloadJson);
            Add(cmd, _timeProvider.GetUtcNow());

            int rows = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return rows == 1;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<InboundEventRecord>> ClaimInboundEventsAsync(
        OrganizationId organizationId,
        int limit,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OmnichannelSql.ClaimInboundEvents, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, limit);

            List<InboundEventRecord> rows = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    rows.Add(await OmnichannelDataReaderMapper.ReadInboundEventAsync(reader, ct).ConfigureAwait(false));
                }
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return rows;
        }
    }

    /// <inheritdoc />
    public async Task MarkInboundEventProcessedAsync(
        OrganizationId organizationId,
        Guid eventId,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OmnichannelSql.MarkInboundEventProcessed, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, eventId);
            _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task MarkInboundEventFailedAsync(
        OrganizationId organizationId,
        Guid eventId,
        string errorMessage,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(errorMessage);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OmnichannelSql.MarkInboundEventFailed, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, eventId);
            Add(cmd, errorMessage);
            _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<ApplyInboundResult> ApplyInboundMessageAsync(
        OrganizationId organizationId,
        InboundMessageInput input,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            DateTimeOffset now = _timeProvider.GetUtcNow();
            DateTimeOffset sentAt = input.SentAt.ToUniversalTime();

            Guid contactId = await EnsureContactAsync(session, organizationId, input, now, ct).ConfigureAwait(false);
            await EnsureConversationAsync(session, organizationId, input, contactId, now, ct).ConfigureAwait(false);

            Guid conversationId;
            long lastSeq;
            using (NpgsqlCommand lockCmd = new(OmnichannelSql.LockConversationByThread, session.Connection, session.Transaction))
            {
                Add(lockCmd, organizationId.Value);
                Add(lockCmd, input.ChannelAccountId);
                Add(lockCmd, input.ProviderThreadId);

                NpgsqlDataReader lockReader = await lockCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (lockReader.ConfigureAwait(false))
                {
                    _ = await lockReader.ReadAsync(ct).ConfigureAwait(false);
                    conversationId = lockReader.GetGuid(0);
                    lastSeq = lockReader.GetInt64(1);
                }
            }

            long seq = lastSeq + 1;
            Guid messageId = Guid.CreateVersion7();
            short direction = (short)(input.IsSelf ? MessageDirection.Outbound : MessageDirection.Inbound);
            short delivery = (short)(input.IsSelf ? DeliveryState.Sent : DeliveryState.None);

            bool created;
            using (NpgsqlCommand insert = new(OmnichannelSql.InsertProviderMessage, session.Connection, session.Transaction))
            {
                Add(insert, organizationId.Value);
                Add(insert, conversationId);
                Add(insert, seq);
                Add(insert, messageId);
                Add(insert, direction);
                Add(insert, input.ProviderMessageId);
                Add(insert, input.Body);
                Add(insert, input.AttachmentObjectId);
                Add(insert, input.AttachmentFileName);
                Add(insert, input.AttachmentContentType);
                Add(insert, input.AttachmentSizeBytes);
                Add(insert, delivery);
                Add(insert, sentAt);
                Add(insert, string.IsNullOrEmpty(input.ProviderCliMessageId) ? null : input.ProviderCliMessageId);

                object? inserted = await insert.ExecuteScalarAsync(ct).ConfigureAwait(false);
                created = inserted is not null;
            }

            if (!created)
            {
                // Replay: return the original message and perform no derived effects (a missing cli id is back-filled).
                if (!string.IsNullOrEmpty(input.ProviderCliMessageId))
                {
                    using NpgsqlCommand fill = new(OmnichannelSql.FillProviderCliMessageId, session.Connection, session.Transaction);
                    Add(fill, organizationId.Value);
                    Add(fill, conversationId);
                    Add(fill, input.ProviderMessageId);
                    Add(fill, input.ProviderCliMessageId);
                    _ = await fill.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                using NpgsqlCommand find = new(OmnichannelSql.FindMessageByProviderId, session.Connection, session.Transaction);
                Add(find, organizationId.Value);
                Add(find, conversationId);
                Add(find, input.ProviderMessageId);

                long replaySeq;
                Guid replayId;
                NpgsqlDataReader findReader = await find.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (findReader.ConfigureAwait(false))
                {
                    _ = await findReader.ReadAsync(ct).ConfigureAwait(false);
                    replaySeq = findReader.GetInt64(0);
                    replayId = findReader.GetGuid(1);
                }

                await session.CommitAsync(ct).ConfigureAwait(false);
                return new ApplyInboundResult(false, conversationId, replaySeq, replayId);
            }

            using (NpgsqlCommand update = new(OmnichannelSql.UpdateConversationAfterMessage, session.Connection, session.Transaction))
            {
                Add(update, organizationId.Value);
                Add(update, conversationId);
                Add(update, seq);
                Add(update, sentAt);
                Add(update, !input.IsSelf);
                Add(update, now);
                Add(update, input.IsSelf);
                _ = await update.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            bool contactChanged = false;
            if (!input.IsSelf)
            {
                using (NpgsqlCommand profile = new(OmnichannelSql.UpdateIdentityProfile, session.Connection, session.Transaction))
                {
                    Add(profile, organizationId.Value);
                    Add(profile, input.ChannelAccountId);
                    Add(profile, input.ProviderUserId);
                    Add(profile, input.DisplayName);
                    Add(profile, input.AvatarUrl);
                    _ = await profile.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                if (!string.IsNullOrWhiteSpace(input.DisplayName))
                {
                    using NpgsqlCommand providerName = new(OmnichannelSql.UpdateContactProviderName, session.Connection, session.Transaction);
                    Add(providerName, organizationId.Value);
                    Add(providerName, contactId);
                    Add(providerName, input.DisplayName);
                    Add(providerName, now);
                    _ = await providerName.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                // Customer text only (never is_self: that would store the shop's own hotline); the number is never logged.
                if (VietnamesePhoneDetector.TryDetect(input.Body, out string detectedPhone))
                {
                    using NpgsqlCommand phone = new(OmnichannelSql.SetDetectedPhone, session.Connection, session.Transaction);
                    Add(phone, organizationId.Value);
                    Add(phone, contactId);
                    Add(phone, detectedPhone);
                    Add(phone, now);
                    contactChanged = await phone.ExecuteNonQueryAsync(ct).ConfigureAwait(false) > 0;
                }
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return new ApplyInboundResult(true, conversationId, seq, messageId, contactChanged);
        }
    }

    private static async Task<Guid> EnsureContactAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        InboundMessageInput input,
        DateTimeOffset now,
        CancellationToken ct)
    {
        Guid? existing = await FindIdentityContactAsync(session, organizationId, input, ct).ConfigureAwait(false);
        if (existing is { } known)
        {
            return known;
        }

        Guid contactId = Guid.CreateVersion7();
        using (NpgsqlCommand contact = new(OmnichannelSql.InsertContact, session.Connection, session.Transaction))
        {
            Add(contact, organizationId.Value);
            Add(contact, contactId);
            Add(contact, input.DisplayName);
            Add(contact, now);
            _ = await contact.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        int identityRows;
        using (NpgsqlCommand identity = new(OmnichannelSql.InsertIdentity, session.Connection, session.Transaction))
        {
            Add(identity, organizationId.Value);
            Add(identity, Guid.CreateVersion7());
            Add(identity, contactId);
            Add(identity, input.ChannelAccountId);
            Add(identity, input.ProviderUserId);
            Add(identity, input.DisplayName);
            Add(identity, input.AvatarUrl);
            Add(identity, now);
            identityRows = await identity.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        if (identityRows == 1)
        {
            return contactId;
        }

        // Lost a race against a concurrent first message from the same provider user: drop the orphan contact.
        using (NpgsqlCommand orphan = new(OmnichannelSql.DeleteContact, session.Connection, session.Transaction))
        {
            Add(orphan, organizationId.Value);
            Add(orphan, contactId);
            _ = await orphan.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        Guid? winner = await FindIdentityContactAsync(session, organizationId, input, ct).ConfigureAwait(false);
        return winner ?? throw new InvalidOperationException("Channel identity vanished during inbound message apply.");
    }

    private static async Task<Guid?> FindIdentityContactAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        InboundMessageInput input,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(OmnichannelSql.FindIdentityContact, session.Connection, session.Transaction);
        Add(cmd, organizationId.Value);
        Add(cmd, input.ChannelAccountId);
        Add(cmd, input.ProviderUserId);

        object? scalar = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return scalar is Guid contactId ? contactId : null;
    }

    private static async Task EnsureConversationAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        InboundMessageInput input,
        Guid contactId,
        DateTimeOffset now,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(OmnichannelSql.InsertConversation, session.Connection, session.Transaction);
        Add(cmd, organizationId.Value);
        Add(cmd, Guid.CreateVersion7());
        Add(cmd, input.ChannelAccountId);
        Add(cmd, contactId);
        Add(cmd, input.ProviderThreadId);
        Add(cmd, now);
        _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }
}

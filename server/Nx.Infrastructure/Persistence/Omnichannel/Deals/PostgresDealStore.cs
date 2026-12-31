// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel.Deals;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Deals;

namespace Nx.Infrastructure.Persistence.Omnichannel.Deals;

/// <summary>PostgreSQL implementation of <see cref="IDealStore"/> under forced row-level security.</summary>
public sealed class PostgresDealStore : IDealStore
{
    private const int MaxWriteAttempts = 4;

    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresDealStore"/>.</summary>
    public PostgresDealStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    // One change of a locked deal: the status, and the deal to answer with.
    private delegate Task<DealWriteResult> Change(OrganizationDbSession session, DealRecord deal, bool erased, CancellationToken ct);

    /// <inheritdoc />
    public async Task<DealRecord?> GetAsync(OrganizationId organizationId, Guid dealId, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = DealSessionQueries.Command(session, DealSql.Get, organizationId.Value, dealId);
            return await DealSessionQueries.ReadOneAsync(cmd, ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<DealRecord>> ListForContactAsync(OrganizationId organizationId, Guid contactId, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = DealSessionQueries.Command(session, DealSql.ListForContact, organizationId.Value, contactId, DealRules.MaxClosedListed);
            return await DealSessionQueries.ReadAsync(cmd, ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<DealWriteResult> OpenAsync(
        OrganizationId organizationId,
        Guid contactId,
        Guid conversationId,
        Guid pipelineId,
        DealActor actor,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            // Before any row: a write of the steps holds its lock while it waits for deals.
            await DealSessionQueries.EnsureStagesAsync(session, organizationId, now, ct).ConfigureAwait(false);
            await DealSessionQueries.ShareStagesAsync(session, organizationId, ct).ConfigureAwait(false);

            // Waits for a merge or an erasure of the contact and then judges the row it left.
            if (await LockContactAsync(session, organizationId, contactId, ct).ConfigureAwait(false) is not { Merged: false, Erased: false })
            {
                return new DealWriteResult(DealWriteStatus.NotFound, null);
            }

            if (await FindAccountAsync(session, organizationId, contactId, conversationId, ct).ConfigureAwait(false) is not { } accountId)
            {
                return new DealWriteResult(DealWriteStatus.NotFound, null);
            }

            if (pipelineId != Guid.Empty)
            {
                if (await DealSessionQueries.ReadPipelineAsync(session, organizationId, pipelineId, actor, ct).ConfigureAwait(false) is not { Archived: false } pipeline)
                {
                    return new DealWriteResult(DealWriteStatus.NotFound, null);
                }

                if (!pipeline.Usable)
                {
                    return new DealWriteResult(DealWriteStatus.Forbidden, null);
                }
            }

            Guid stageId = await DealSessionQueries.LockFirstStageAsync(session, organizationId, pipelineId, ct).ConfigureAwait(false);
            if (stageId == Guid.Empty)
            {
                return new DealWriteResult(DealWriteStatus.NotFound, null);
            }

            DealRecord? deal = await DealSessionQueries
                .InsertDealAsync(session, organizationId, contactId, stageId, accountId, actor.MemberId, now, ct)
                .ConfigureAwait(false);
            if (deal is null)
            {
                return new DealWriteResult(DealWriteStatus.OpenDealExists, await ReadOpenAsync(session, organizationId, contactId, ct).ConfigureAwait(false));
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return new DealWriteResult(DealWriteStatus.Ok, deal);
        }
    }

    /// <inheritdoc />
    public Task<DealWriteResult> UpdateAsync(
        OrganizationId organizationId,
        Guid dealId,
        long version,
        string need,
        long? amount,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(need);
        return this.ChangeAsync(
            organizationId,
            dealId,
            version,
            async (session, deal, erased, token) =>
            {
                // Nothing is written about an erased customer again.
                if (erased || deal.Outcome != DealOutcome.Open)
                {
                    return new DealWriteResult(DealWriteStatus.Refused, null);
                }

                if (deal.Need == need && deal.Amount == amount)
                {
                    return new DealWriteResult(DealWriteStatus.Ok, deal);
                }

                using NpgsqlCommand cmd = DealSessionQueries.Command(session, DealSql.Update, organizationId.Value, dealId, need, amount, now);
                return new DealWriteResult(DealWriteStatus.Ok, await DealSessionQueries.ReadOneAsync(cmd, token).ConfigureAwait(false));
            },
            ct);
    }

    /// <inheritdoc />
    public Task<DealWriteResult> MoveAsync(
        OrganizationId organizationId,
        Guid dealId,
        long version,
        Guid stageId,
        DealActor actor,
        DateTimeOffset now,
        CancellationToken ct = default)
        => this.ChangeAsync(
            organizationId,
            dealId,
            version,
            async (session, deal, _, token) =>
            {
                if (deal.Outcome != DealOutcome.Open)
                {
                    return new DealWriteResult(DealWriteStatus.Refused, null);
                }

                if (deal.StageId == stageId)
                {
                    return new DealWriteResult(DealWriteStatus.Ok, deal);
                }

                if (await DealSessionQueries.LockStageAsync(session, organizationId, stageId, actor, token).ConfigureAwait(false) is not { } target)
                {
                    return new DealWriteResult(DealWriteStatus.NotFound, null);
                }

                if (target.StageArchived || target.PipelineArchived)
                {
                    return new DealWriteResult(DealWriteStatus.Refused, null);
                }

                // Putting a customer into another pipeline needs one the member may use.
                if (!target.Usable
                    && (await DealSessionQueries.LockStageAsync(session, organizationId, deal.StageId, actor, token).ConfigureAwait(false))?.PipelineId != target.PipelineId)
                {
                    return new DealWriteResult(DealWriteStatus.Forbidden, null);
                }

                using NpgsqlCommand cmd = DealSessionQueries.Command(session, DealSql.Move, organizationId.Value, dealId, stageId, now);
                DealRecord? moved = await DealSessionQueries.ReadOneAsync(cmd, token).ConfigureAwait(false);
                await DealSessionQueries.InsertStepAsync(session, organizationId, dealId, stageId, actor.MemberId, now, token).ConfigureAwait(false);
                return new DealWriteResult(DealWriteStatus.Ok, moved);
            },
            ct,
            stepsAsOf: now);

    /// <inheritdoc />
    public Task<DealWriteResult> CloseAsync(
        OrganizationId organizationId,
        Guid dealId,
        long version,
        DealOutcome outcome,
        long? amount,
        DealLostReason lostReason,
        MemberId by,
        DateTimeOffset now,
        CancellationToken ct = default)
        => this.ChangeAsync(
            organizationId,
            dealId,
            version,
            async (session, deal, _, token) =>
            {
                if (deal.Outcome != DealOutcome.Open)
                {
                    return new DealWriteResult(DealWriteStatus.Refused, null);
                }

                using NpgsqlCommand cmd = DealSessionQueries.Command(
                    session, DealSql.Close, organizationId.Value, dealId, (short)outcome, amount, (short)lostReason, by.Value, now);
                return new DealWriteResult(DealWriteStatus.Ok, await DealSessionQueries.ReadOneAsync(cmd, token).ConfigureAwait(false));
            },
            ct);

    /// <inheritdoc />
    public Task<DealWriteResult> ReopenAsync(
        OrganizationId organizationId,
        Guid dealId,
        long version,
        MemberId by,
        DateTimeOffset now,
        CancellationToken ct = default)
        => this.ChangeAsync(
            organizationId,
            dealId,
            version,
            async (session, deal, erased, token) =>
            {
                if (erased || deal.Outcome == DealOutcome.Open)
                {
                    return new DealWriteResult(DealWriteStatus.Refused, null);
                }

                if (await ReadOpenAsync(session, organizationId, deal.ContactId, token).ConfigureAwait(false) is { } open)
                {
                    return new DealWriteResult(DealWriteStatus.OpenDealExists, open);
                }

                // The first step of the pipeline it was closed in, or of the default one when that pipeline is archived. Nobody's
                // use of it is asked: the customer goes back where they were.
                StagePlace? closedIn = await DealSessionQueries
                    .LockStageAsync(session, organizationId, deal.StageId, new DealActor(by.Value, ManagesAll: true, OwnsPipelines: false), token)
                    .ConfigureAwait(false);
                Guid stageId = await DealSessionQueries
                    .LockFirstStageAsync(session, organizationId, closedIn is { PipelineArchived: false } ? closedIn.PipelineId : Guid.Empty, token)
                    .ConfigureAwait(false);
                if (stageId == Guid.Empty)
                {
                    return new DealWriteResult(DealWriteStatus.Refused, null);
                }

                using NpgsqlCommand cmd = DealSessionQueries.Command(session, DealSql.Reopen, organizationId.Value, dealId, stageId, now);
                DealRecord? reopened = await DealSessionQueries.ReadOneAsync(cmd, token).ConfigureAwait(false);
                if (stageId != deal.StageId)
                {
                    await DealSessionQueries.InsertStepAsync(session, organizationId, dealId, stageId, by.Value, now, token).ConfigureAwait(false);
                }

                return new DealWriteResult(DealWriteStatus.Ok, reopened);
            },
            ct,
            stepsAsOf: now);

    // The account a new deal of the locked contact begins on: that of the named direct conversation, or without one that of
    // the contact's newest direct conversation, and Guid.Empty for a contact without any. Null when there is no such
    // conversation, and for a group.
    private static async Task<Guid?> FindAccountAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        Guid contactId,
        Guid conversationId,
        CancellationToken ct)
    {
        if (conversationId != Guid.Empty)
        {
            using NpgsqlCommand find = DealSessionQueries.Command(session, DealSql.FindDirectConversationAccount, organizationId.Value, conversationId, contactId);
            return await find.ExecuteScalarAsync(ct).ConfigureAwait(false) as Guid?;
        }

        using NpgsqlCommand newest = DealSessionQueries.Command(session, DealSql.FindContactAccount, organizationId.Value, contactId);
        NpgsqlDataReader reader = await newest.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            if (!await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                return Guid.Empty;
            }

            return reader.GetBoolean(1) ? reader.GetGuid(0) : null;
        }
    }

    private static async Task<(bool Merged, bool Erased)?> LockContactAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        Guid contactId,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = DealSessionQueries.Command(session, DealSql.LockContact, organizationId.Value, contactId);
        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            return await reader.ReadAsync(ct).ConfigureAwait(false) ? (reader.GetBoolean(0), reader.GetBoolean(1)) : null;
        }
    }

    private static async Task<DealRecord?> ReadOpenAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        Guid contactId,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = DealSessionQueries.Command(session, DealSql.GetOpen, organizationId.Value, contactId);
        return await DealSessionQueries.ReadOneAsync(cmd, ct).ConfigureAwait(false);
    }

    // Locks the contact of the deal and then the deal, checks the version and runs the change. A merge that moved the deal
    // between the first read and the locks starts it over.
    private async Task<DealWriteResult> ChangeAsync(
        OrganizationId organizationId,
        Guid dealId,
        long version,
        Change change,
        CancellationToken ct,
        DateTimeOffset? stepsAsOf = null)
    {
        for (int attempt = 0; attempt < MaxWriteAttempts; attempt++)
        {
            OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
            await using (session.ConfigureAwait(false))
            {
                // Before the contact and the deal: an archive of a step holds its lock while it waits for deals.
                if (stepsAsOf is { } now)
                {
                    await DealSessionQueries.EnsureStagesAsync(session, organizationId, now, ct).ConfigureAwait(false);
                    await DealSessionQueries.ShareStagesAsync(session, organizationId, ct).ConfigureAwait(false);
                }

                DealRecord? seen;
                using (NpgsqlCommand get = DealSessionQueries.Command(session, DealSql.Get, organizationId.Value, dealId))
                {
                    seen = await DealSessionQueries.ReadOneAsync(get, ct).ConfigureAwait(false);
                }

                if (seen is null
                    || await LockContactAsync(session, organizationId, seen.ContactId, ct).ConfigureAwait(false) is not { } contact)
                {
                    return new DealWriteResult(DealWriteStatus.NotFound, null);
                }

                DealRecord? deal;
                using (NpgsqlCommand locked = DealSessionQueries.Command(session, DealSql.GetForUpdate, organizationId.Value, dealId))
                {
                    deal = await DealSessionQueries.ReadOneAsync(locked, ct).ConfigureAwait(false);
                }

                if (deal is null || deal.ContactId != seen.ContactId)
                {
                    continue;
                }

                if (deal.Version != version)
                {
                    return new DealWriteResult(DealWriteStatus.Stale, deal);
                }

                DealWriteResult result = await change(session, deal, contact.Erased, ct).ConfigureAwait(false);
                if (result.Status == DealWriteStatus.Ok)
                {
                    await session.CommitAsync(ct).ConfigureAwait(false);
                }

                return result;
            }
        }

        throw new InvalidOperationException("The deal kept moving while it was changed.");
    }
}

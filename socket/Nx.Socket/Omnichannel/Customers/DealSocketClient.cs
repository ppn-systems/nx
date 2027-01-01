// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Contracts.Omnichannel.Deals.C2S;
using Nx.Contracts.Omnichannel.Deals.S2C;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Omnichannel.Abstractions;

namespace Nx.Socket.Omnichannel.Customers;

/// <summary>Deals of customers and their steps.</summary>
internal sealed class DealSocketClient : IDealSocketClient
{
    private readonly ISocketRequestChannel _channel;

    public DealSocketClient(ISocketRequestChannel channel) => _channel = channel;

    /// <inheritdoc />
    public Task<ListDealStagesOutcome> ListDealStagesAsync(bool includeArchived, CancellationToken ct = default)
        => _channel.RequestPooledAsync<ListDealStages, ListDealStagesReply, ListDealStagesOutcome>(
            req => PopulateListDealStages(req, includeArchived),
            static reply => new ListDealStagesOutcome(reply.Status, CopyStages(reply.Stages)),
            ct);

    /// <inheritdoc />
    public Task<UpsertDealStageOutcome> UpsertDealStageAsync(Guid stageId, string name, uint colorArgb, Guid pipelineId = default, CancellationToken ct = default)
        => _channel.RequestPooledAsync<UpsertDealStage, UpsertDealStageReply, UpsertDealStageOutcome>(
            req => PopulateUpsertDealStage(req, stageId, name, colorArgb, pipelineId),
            static reply => new UpsertDealStageOutcome(reply.Status, reply.StageId),
            ct);

    /// <inheritdoc />
    public Task<ListDealPipelinesOutcome> ListDealPipelinesAsync(bool includeArchived, CancellationToken ct = default)
        => _channel.RequestPooledAsync<ListDealPipelines, ListDealPipelinesReply, ListDealPipelinesOutcome>(
            req => PopulateListDealPipelines(req, includeArchived),
            static reply => new ListDealPipelinesOutcome(reply.Status, CopyPipelines(reply.Pipelines)),
            ct);

    /// <inheritdoc />
    public Task<UpsertDealPipelineOutcome> UpsertDealPipelineAsync(DealPipelineDraft draft, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        return _channel.RequestPooledAsync<UpsertDealPipeline, UpsertDealPipelineReply, UpsertDealPipelineOutcome>(
            req => PopulateUpsertDealPipeline(req, draft),
            static reply => new UpsertDealPipelineOutcome(reply.Status, reply.PipelineId),
            ct);
    }

    /// <inheritdoc />
    public Task<OpStatus> ArchiveDealPipelineAsync(Guid pipelineId, bool archived, Guid moveToStageId, CancellationToken ct = default)
        => _channel.RequestPooledAsync<ArchiveDealPipeline, ArchiveDealPipelineReply, OpStatus>(
            req => PopulateArchiveDealPipeline(req, pipelineId, archived, moveToStageId),
            static reply => reply.Status,
            ct);

    /// <inheritdoc />
    public Task<OpStatus> ReorderDealPipelinesAsync(IReadOnlyList<Guid> pipelineIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pipelineIds);
        return _channel.SendMutationAsync<ReorderDealPipelines>(req => PopulateReorderDealPipelines(req, pipelineIds), ct);
    }

    /// <inheritdoc />
    public Task<OpStatus> SetDefaultDealPipelineAsync(Guid pipelineId, CancellationToken ct = default)
        => _channel.SendMutationAsync<SetDefaultDealPipeline>(req => PopulateSetDefaultDealPipeline(req, pipelineId), ct);

    /// <inheritdoc />
    public Task<OpStatus> ArchiveDealStageAsync(Guid stageId, bool archived, Guid moveToStageId, CancellationToken ct = default)
        => _channel.SendMutationAsync<ArchiveDealStage>(req => PopulateArchiveDealStage(req, stageId, archived, moveToStageId), ct);

    /// <inheritdoc />
    public Task<OpStatus> ReorderDealStagesAsync(IReadOnlyList<Guid> stageIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stageIds);
        return _channel.SendMutationAsync<ReorderDealStages>(req => PopulateReorderDealStages(req, stageIds), ct);
    }

    /// <inheritdoc />
    public Task<ContactDealsOutcome> GetContactDealsAsync(Guid contactId, CancellationToken ct = default)
        => _channel.RequestPooledAsync<GetContactDeals, GetContactDealsReply, ContactDealsOutcome>(
            req => PopulateGetContactDeals(req, contactId),
            static reply => new ContactDealsOutcome(reply.Status, CopyDeals(reply.Deals)),
            ct);

    /// <inheritdoc />
    public Task<DealWriteOutcome> OpenDealAsync(Guid contactId, Guid conversationId, Guid pipelineId = default, CancellationToken ct = default)
        => this.WriteAsync<OpenDeal>(req => PopulateOpenDeal(req, contactId, conversationId, pipelineId), ct);

    /// <inheritdoc />
    public Task<DealWriteOutcome> UpdateDealAsync(Guid dealId, long version, string need, long? amount, CancellationToken ct = default)
        => this.WriteAsync<UpdateDeal>(req => PopulateUpdateDeal(req, dealId, version, need, amount), ct);

    /// <inheritdoc />
    public Task<DealWriteOutcome> MoveDealStageAsync(Guid dealId, long version, Guid stageId, CancellationToken ct = default)
        => this.WriteAsync<MoveDealStage>(req => PopulateMoveDealStage(req, dealId, version, stageId), ct);

    /// <inheritdoc />
    public Task<DealWriteOutcome> CloseDealAsWonAsync(Guid dealId, long version, long amount, CancellationToken ct = default)
        => this.WriteAsync<CloseDeal>(req => PopulateCloseDeal(req, dealId, version, DealOutcome.Won, amount, DealLostReason.None), ct);

    /// <inheritdoc />
    public Task<DealWriteOutcome> CloseDealAsLostAsync(Guid dealId, long version, DealLostReason reason, CancellationToken ct = default)
        => this.WriteAsync<CloseDeal>(req => PopulateCloseDeal(req, dealId, version, DealOutcome.Lost, DealWire.NoAmount, reason), ct);

    /// <inheritdoc />
    public Task<DealWriteOutcome> ReopenDealAsync(Guid dealId, long version, CancellationToken ct = default)
        => this.WriteAsync<ReopenDeal>(req => PopulateReopenDeal(req, dealId, version), ct);

    /// <inheritdoc />
    public IDisposable SubscribeDealChanged(Action<DealSnapshot> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return _channel.Subscribe<DealChangedEvent>(pkt => callback(CopyDeal(pkt.Deal)));
    }

    /// <inheritdoc />
    public IDisposable SubscribeDealStagesChanged(Action<IReadOnlyList<DealStageSnapshot>> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return _channel.Subscribe<DealStagesChangedEvent>(pkt =>
        {
            if (pkt.StagesOmitted)
            {
                _ = this.DeliverListedStagesAsync(callback);
                return;
            }

            Guid defaultPipelineId = pkt.DefaultPipelineId;
            callback([.. CopyStages(pkt.Stages).Where(s => s.PipelineId == defaultPipelineId)]);
        });
    }

    internal static void PopulateListDealStages(ListDealStages req, bool includeArchived)
        => req.IncludeArchived = includeArchived;

    internal static void PopulateListDealPipelines(ListDealPipelines req, bool includeArchived)
        => req.IncludeArchived = includeArchived;

    internal static void PopulateUpsertDealPipeline(UpsertDealPipeline req, DealPipelineDraft draft)
    {
        req.PipelineId = draft.PipelineId;
        req.Name = draft.Name ?? string.Empty;
        req.Personal = draft.Personal;
        req.ForEverybody = draft.ForEverybody;
        req.MemberIds = [.. draft.MemberIds ?? []];
    }

    internal static void PopulateArchiveDealPipeline(ArchiveDealPipeline req, Guid pipelineId, bool archived, Guid moveToStageId)
    {
        req.PipelineId = pipelineId;
        req.Archived = archived;
        req.MoveToStageId = moveToStageId;
    }

    internal static void PopulateReorderDealPipelines(ReorderDealPipelines req, IReadOnlyList<Guid> pipelineIds)
        => req.PipelineIds = [.. pipelineIds];

    internal static void PopulateSetDefaultDealPipeline(SetDefaultDealPipeline req, Guid pipelineId)
        => req.PipelineId = pipelineId;

    internal static void PopulateUpsertDealStage(UpsertDealStage req, Guid stageId, string? name, uint colorArgb, Guid pipelineId)
    {
        req.PipelineId = pipelineId;
        req.StageId = stageId;
        req.Name = name ?? string.Empty;
        req.ColorArgb = colorArgb;
    }

    internal static void PopulateArchiveDealStage(ArchiveDealStage req, Guid stageId, bool archived, Guid moveToStageId)
    {
        req.StageId = stageId;
        req.Archived = archived;
        req.MoveToStageId = moveToStageId;
    }

    internal static void PopulateReorderDealStages(ReorderDealStages req, IReadOnlyList<Guid> stageIds)
        => req.StageIds = [.. stageIds];

    internal static void PopulateGetContactDeals(GetContactDeals req, Guid contactId)
        => req.ContactId = contactId;

    internal static void PopulateOpenDeal(OpenDeal req, Guid contactId, Guid conversationId, Guid pipelineId)
    {
        req.PipelineId = pipelineId;
        req.ContactId = contactId;
        req.ConversationId = conversationId;
    }

    internal static void PopulateUpdateDeal(UpdateDeal req, Guid dealId, long version, string? need, long? amount)
    {
        req.DealId = dealId;
        req.Version = version;
        req.Need = need ?? string.Empty;
        req.Amount = amount ?? DealWire.NoAmount;
    }

    internal static void PopulateMoveDealStage(MoveDealStage req, Guid dealId, long version, Guid stageId)
    {
        req.DealId = dealId;
        req.Version = version;
        req.StageId = stageId;
    }

    internal static void PopulateCloseDeal(CloseDeal req, Guid dealId, long version, DealOutcome outcome, long amount, DealLostReason reason)
    {
        req.DealId = dealId;
        req.Version = version;
        req.Outcome = outcome;
        req.Amount = amount;
        req.LostReason = reason;
    }

    internal static void PopulateReopenDeal(ReopenDeal req, Guid dealId, long version)
    {
        req.DealId = dealId;
        req.Version = version;
    }

    internal static DealStageSnapshot[] CopyStages(DealStageWire[]? wire)
    {
        if (wire is null || wire.Length == 0)
        {
            return [];
        }

        DealStageSnapshot[] result = new DealStageSnapshot[wire.Length];
        for (int i = 0; i < wire.Length; i++)
        {
            DealStageWire w = wire[i];
            result[i] = new DealStageSnapshot(w.StageId, w.Name ?? string.Empty, w.ColorArgb, w.SortOrder, w.IsArchived, w.PipelineId);
        }

        return result;
    }

    internal static DealPipelineSnapshot[] CopyPipelines(DealPipelineWire[]? wire)
    {
        if (wire is null || wire.Length == 0)
        {
            return [];
        }

        DealPipelineSnapshot[] result = new DealPipelineSnapshot[wire.Length];
        for (int i = 0; i < wire.Length; i++)
        {
            DealPipelineWire w = wire[i];
            result[i] = new DealPipelineSnapshot(
                w.PipelineId,
                w.Name ?? string.Empty,
                w.SortOrder,
                w.IsArchived,
                w.OwnerMemberId,
                w.ForEverybody,
                [.. w.MemberIds ?? []],
                w.IsDefault,
                w.CanUse,
                w.CanChange,
                CopyStages(w.Stages));
        }

        return result;
    }

    internal static DealSnapshot[] CopyDeals(DealWire[]? wire)
    {
        if (wire is null || wire.Length == 0)
        {
            return [];
        }

        DealSnapshot[] result = new DealSnapshot[wire.Length];
        for (int i = 0; i < wire.Length; i++)
        {
            result[i] = CopyDeal(wire[i]);
        }

        return result;
    }

    internal static DealSnapshot CopyDeal(DealWire w)
        => new(
            w.DealId,
            w.ContactId,
            w.StageId,
            w.Need ?? string.Empty,
            w.Amount < 0 ? null : w.Amount,
            w.Outcome,
            w.LostReason,
            w.OpenedByMemberId,
            w.ChannelAccountId,
            w.OpenedAtUnixMs,
            w.ChangedAtUnixMs,
            w.ClosedAtUnixMs,
            w.ClosedByMemberId,
            w.Version);

    internal static DealWriteOutcome CopyWrite(DealWriteReply reply)
        => new(reply.Status, reply.Deals is { Length: > 0 } ? CopyDeal(reply.Deals[0]) : null);

    // The event could not carry the steps: they are read, and a failure leaves the subscriber with what it has.
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "A push has no caller to tell; the next change or reconnect lists the steps again.")]
    private async Task DeliverListedStagesAsync(Action<IReadOnlyList<DealStageSnapshot>> callback)
    {
        try
        {
            ListDealStagesOutcome outcome = await this.ListDealStagesAsync(includeArchived: true).ConfigureAwait(false);
            if (outcome.IsOk)
            {
                callback(outcome.Stages);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
        }
    }

    private Task<DealWriteOutcome> WriteAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TRequest>(
        Action<TRequest> populate,
        CancellationToken ct)
        where TRequest : PacketBase<TRequest>, IPacketStaticOpcode, new()
        => _channel.RequestPooledAsync<TRequest, DealWriteReply, DealWriteOutcome>(populate, static reply => CopyWrite(reply), ct);
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Omnichannel.Deals;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Deals;
using Nx.Domain.Omnichannel.Inbox;

namespace Nx.Server.TestDoubles.Omnichannel;

/// <summary>
/// In-memory <see cref="IDealStore"/>, <see cref="IDealStageStore"/> and <see cref="IDealPipelineStore"/> for service tests.
/// It keeps the rules a service relies on (one open deal per contact, versions, steps in order, who may change or use a
/// pipeline); limits of pipelines, locking, merge and erasure are the database's.
/// </summary>
public sealed class InMemoryDealStore : IDealStore, IDealStageStore, IDealPipelineStore
{
    private readonly System.Threading.Lock _gate = new();
    private readonly InMemoryOmnichannelStore _conversations;
    private readonly InMemoryInboxQueryStore _inbox;
    private readonly Dictionary<(OrganizationId OrganizationId, Guid Id), DealRecord> _deals = [];
    private readonly Dictionary<OrganizationId, List<DealStageRecord>> _stages = [];
    private readonly Dictionary<OrganizationId, List<DealPipelineRecord>> _pipelines = [];

    /// <summary>Initializes a new <see cref="InMemoryDealStore"/>.</summary>
    public InMemoryDealStore(InMemoryOmnichannelStore conversations, InMemoryInboxQueryStore inbox)
    {
        ArgumentNullException.ThrowIfNull(conversations);
        ArgumentNullException.ThrowIfNull(inbox);
        _conversations = conversations;
        _inbox = inbox;
    }

    /// <summary>Gets the audit entries of the step and pipeline changes, oldest first.</summary>
    public List<AuditLogEntry> Audits { get; } = [];

    /// <inheritdoc />
    public Task<DealRecord?> GetAsync(OrganizationId organizationId, Guid dealId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            return Task.FromResult(_deals.GetValueOrDefault((organizationId, dealId)));
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<DealRecord>> ListForContactAsync(OrganizationId organizationId, Guid contactId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            List<DealRecord> mine = [.. this.Of(organizationId, contactId)];
            IReadOnlyList<DealRecord> listed =
            [
                .. mine.Where(static d => d.Outcome == DealOutcome.Open),
                .. mine.Where(static d => d.Outcome != DealOutcome.Open).OrderByDescending(static d => d.ClosedAt).Take(DealRules.MaxClosedListed),
            ];
            return Task.FromResult(listed);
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
        ContactProfile? contact = await _inbox.GetContactAsync(organizationId, contactId, ct).ConfigureAwait(false);
        ConversationRecord? conversation = await _conversations.GetConversationAsync(organizationId, conversationId, ct).ConfigureAwait(false);
        if (contact?.Id != contactId || conversation?.ContactId != contactId || conversation.Kind != ChannelConversationKind.Direct)
        {
            return new DealWriteResult(DealWriteStatus.NotFound, null);
        }

        lock (_gate)
        {
            if (this.Of(organizationId, contactId).FirstOrDefault(static d => d.Outcome == DealOutcome.Open) is { } open)
            {
                return new DealWriteResult(DealWriteStatus.OpenDealExists, open);
            }

            DealPipelineRecord? pipeline = this.PipelinesOf(organizationId)
                .FirstOrDefault(p => !p.Archived && (pipelineId == Guid.Empty ? p.IsDefault : p.Id == pipelineId));
            if (pipeline is null)
            {
                return new DealWriteResult(DealWriteStatus.NotFound, null);
            }

            if (pipelineId != Guid.Empty && !Usable(pipeline, actor))
            {
                return new DealWriteResult(DealWriteStatus.Forbidden, null);
            }

            DealRecord deal = new()
            {
                Id = Guid.CreateVersion7(),
                ContactId = contactId,
                StageId = this.StagesOf(organizationId).Where(s => !s.Archived && s.PipelineId == pipeline.Id).OrderBy(static s => s.SortOrder).First().Id,
                Need = string.Empty,
                Outcome = DealOutcome.Open,
                LostReason = DealLostReason.None,
                OpenedBy = actor.MemberId,
                ChannelAccountId = conversation.ChannelAccountId,
                OpenedAt = now,
                ChangedAt = now,
                Version = 1,
            };
            _deals[(organizationId, deal.Id)] = deal;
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
        => this.Change(organizationId, dealId, version, static d => d.Outcome == DealOutcome.Open, d => d with { Need = need, Amount = amount }, now);

    /// <inheritdoc />
    public Task<DealWriteResult> MoveAsync(
        OrganizationId organizationId,
        Guid dealId,
        long version,
        Guid stageId,
        DealActor actor,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            List<DealStageRecord> stages = this.StagesOf(organizationId);
            if (_deals.GetValueOrDefault((organizationId, dealId)) is { } deal
                && stages.FirstOrDefault(s => s.Id == stageId) is { } target
                && target.PipelineId != stages.First(s => s.Id == deal.StageId).PipelineId
                && !Usable(this.PipelinesOf(organizationId).First(p => p.Id == target.PipelineId), actor))
            {
                return Task.FromResult(new DealWriteResult(DealWriteStatus.Forbidden, null));
            }
        }

        return this.Change(
            organizationId,
            dealId,
            version,
            d => d.Outcome == DealOutcome.Open && this.StagesOf(organizationId).Any(s => s.Id == stageId && !s.Archived),
            d => d with { StageId = stageId },
            now);
    }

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
        => this.Change(
            organizationId,
            dealId,
            version,
            static d => d.Outcome == DealOutcome.Open,
            d => d with { Outcome = outcome, Amount = amount ?? d.Amount, LostReason = lostReason, ClosedAt = now, ClosedBy = by.Value },
            now);

    /// <inheritdoc />
    public Task<DealWriteResult> ReopenAsync(
        OrganizationId organizationId,
        Guid dealId,
        long version,
        MemberId by,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (_deals.GetValueOrDefault((organizationId, dealId)) is { } deal
                && this.Of(organizationId, deal.ContactId).FirstOrDefault(static d => d.Outcome == DealOutcome.Open) is { } open
                && open.Id != dealId)
            {
                return Task.FromResult(new DealWriteResult(DealWriteStatus.OpenDealExists, open));
            }
        }

        return this.Change(
            organizationId,
            dealId,
            version,
            static d => d.Outcome != DealOutcome.Open,
            static d => d with { Outcome = DealOutcome.Open, LostReason = DealLostReason.None, ClosedAt = null, ClosedBy = null },
            now);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<DealStageRecord>> ListAsync(
        OrganizationId organizationId,
        bool includeArchived,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            Guid pipelineId = this.PipelinesOf(organizationId).First(static p => p.IsDefault).Id;
            IReadOnlyList<DealStageRecord> listed =
                [.. this.StagesOf(organizationId).Where(s => s.PipelineId == pipelineId && (includeArchived || !s.Archived)).OrderBy(static s => s.SortOrder)];
            return Task.FromResult(listed);
        }
    }

    /// <inheritdoc />
    public Task<DealStageSet> ListEveryAsync(OrganizationId organizationId, DateTimeOffset now, CancellationToken ct = default)
    {
        lock (_gate)
        {
            Guid pipelineId = this.PipelinesOf(organizationId).First(static p => p.IsDefault).Id;
            return Task.FromResult(new DealStageSet(pipelineId, [.. this.StagesOf(organizationId).OrderBy(static s => s.SortOrder)]));
        }
    }

    /// <inheritdoc />
    public Task<DealStageUpsertResult> UpsertAsync(
        OrganizationId organizationId,
        DealActor actor,
        Guid stageId,
        Guid pipelineId,
        string name,
        uint colorArgb,
        DateTimeOffset now,
        AuditLogEntry audit,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(audit);
        lock (_gate)
        {
            List<DealStageRecord> stages = this.StagesOf(organizationId);
            int index = stages.FindIndex(s => s.Id == stageId);
            if (stageId != Guid.Empty && index < 0)
            {
                return Task.FromResult(new DealStageUpsertResult(DealStageWriteStatus.NotFound, Guid.Empty));
            }

            Guid wanted = index >= 0 ? stages[index].PipelineId : pipelineId;
            DealPipelineRecord? pipeline = this.PipelinesOf(organizationId)
                .FirstOrDefault(p => !p.Archived && (wanted == Guid.Empty ? p.IsDefault : p.Id == wanted));
            if (pipeline is null)
            {
                return Task.FromResult(new DealStageUpsertResult(DealStageWriteStatus.NotFound, Guid.Empty));
            }

            if (!actor.MayChange(pipeline.OwnerMemberId))
            {
                return Task.FromResult(new DealStageUpsertResult(DealStageWriteStatus.Forbidden, Guid.Empty));
            }

            if (stages.Any(s => !s.Archived && s.PipelineId == pipeline.Id && s.Id != stageId && InMemoryTagStore.Fold(s.Name) == InMemoryTagStore.Fold(name)))
            {
                return Task.FromResult(new DealStageUpsertResult(DealStageWriteStatus.NameConflict, Guid.Empty));
            }

            if (index < 0)
            {
                int active = stages.Count(s => !s.Archived && s.PipelineId == pipeline.Id);
                if (active >= DealRules.MaxActiveStages)
                {
                    return Task.FromResult(new DealStageUpsertResult(DealStageWriteStatus.LimitReached, Guid.Empty));
                }

                stageId = Guid.CreateVersion7();
                stages.Add(new DealStageRecord { Id = stageId, Name = name, ColorArgb = colorArgb, SortOrder = active, PipelineId = pipeline.Id });
            }
            else
            {
                stages[index] = stages[index] with { Name = name, ColorArgb = colorArgb };
            }

            this.Audits.Add(audit with { TargetId = stageId });
            return Task.FromResult(new DealStageUpsertResult(DealStageWriteStatus.Ok, stageId));
        }
    }

    /// <inheritdoc />
    public Task<DealStageWriteStatus> SetArchivedAsync(
        OrganizationId organizationId,
        DealActor actor,
        Guid stageId,
        bool archived,
        Guid moveToStageId,
        DateTimeOffset now,
        AuditLogEntry audit,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(audit);
        lock (_gate)
        {
            List<DealStageRecord> stages = this.StagesOf(organizationId);
            int index = stages.FindIndex(s => s.Id == stageId);
            if (index < 0)
            {
                return Task.FromResult(DealStageWriteStatus.NotFound);
            }

            Guid pipelineId = stages[index].PipelineId;
            if (!actor.MayChange(this.PipelinesOf(organizationId).First(p => p.Id == pipelineId).OwnerMemberId))
            {
                return Task.FromResult(DealStageWriteStatus.Forbidden);
            }

            if (archived && stages.Count(s => !s.Archived && s.PipelineId == pipelineId) <= 1)
            {
                return Task.FromResult(DealStageWriteStatus.LastStage);
            }

            stages[index] = stages[index] with { Archived = archived };
            this.Audits.Add(audit with { TargetId = stageId });
            return Task.FromResult(DealStageWriteStatus.Ok);
        }
    }

    /// <inheritdoc />
    public Task<DealStageWriteStatus> ReorderAsync(
        OrganizationId organizationId,
        DealActor actor,
        IReadOnlyList<Guid> stageIds,
        DateTimeOffset now,
        AuditLogEntry audit,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stageIds);
        lock (_gate)
        {
            List<DealStageRecord> stages = this.StagesOf(organizationId);
            if (stages.FirstOrDefault(s => stageIds.Count > 0 && s.Id == stageIds[0]) is not { } first)
            {
                return Task.FromResult(DealStageWriteStatus.Invalid);
            }

            if (!actor.MayChange(this.PipelinesOf(organizationId).First(p => p.Id == first.PipelineId).OwnerMemberId))
            {
                return Task.FromResult(DealStageWriteStatus.Forbidden);
            }

            if (!stages.Where(s => !s.Archived && s.PipelineId == first.PipelineId).Select(static s => s.Id).ToHashSet().SetEquals(stageIds))
            {
                return Task.FromResult(DealStageWriteStatus.Invalid);
            }

            for (int i = 0; i < stageIds.Count; i++)
            {
                int index = stages.FindIndex(s => s.Id == stageIds[i]);
                stages[index] = stages[index] with { SortOrder = i };
            }

            this.Audits.Add(audit);
            return Task.FromResult(DealStageWriteStatus.Ok);
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<DealPipelineRecord>> ListAsync(
        OrganizationId organizationId,
        DealActor actor,
        bool includeArchived,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            IReadOnlyList<DealPipelineRecord> listed =
            [
                .. this.PipelinesOf(organizationId)
                    .Where(p => (includeArchived || !p.Archived) && (Usable(p, actor) || actor.MayChange(p.OwnerMemberId)))
                    .Select(p => p with
                    {
                        CanUse = !p.Archived && Usable(p, actor),
                        CanChange = actor.MayChange(p.OwnerMemberId),
                        Stages = [.. this.StagesOf(organizationId).Where(s => s.PipelineId == p.Id && (includeArchived || !s.Archived))],
                    }),
            ];
            return Task.FromResult(listed);
        }
    }

    /// <inheritdoc />
    public Task<DealPipelineUpsertResult> UpsertAsync(
        OrganizationId organizationId,
        DealActor actor,
        DealPipelineDraft draft,
        DateTimeOffset now,
        AuditLogEntry audit,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(audit);
        lock (_gate)
        {
            List<DealPipelineRecord> pipelines = this.PipelinesOf(organizationId);
            int index = pipelines.FindIndex(p => p.Id == draft.PipelineId);
            if (draft.PipelineId != Guid.Empty && index < 0)
            {
                return Task.FromResult(new DealPipelineUpsertResult(DealPipelineWriteStatus.NotFound, Guid.Empty));
            }

            Guid owner = index >= 0 ? pipelines[index].OwnerMemberId : draft.Personal ? actor.MemberId : Guid.Empty;
            if (!actor.MayChange(owner))
            {
                return Task.FromResult(new DealPipelineUpsertResult(DealPipelineWriteStatus.Forbidden, Guid.Empty));
            }

            bool forEverybody = owner == Guid.Empty && draft.ForEverybody;
            DealPipelineRecord changed = new()
            {
                Id = index >= 0 ? draft.PipelineId : Guid.CreateVersion7(),
                Name = draft.Name,
                OwnerMemberId = owner,
                ForEverybody = forEverybody,
                MemberIds = owner == Guid.Empty && !forEverybody ? [.. draft.MemberIds] : [],
                IsDefault = index >= 0 && pipelines[index].IsDefault,
                SortOrder = index >= 0 ? pipelines[index].SortOrder : pipelines.Count,
            };
            if (index >= 0)
            {
                pipelines[index] = changed;
            }
            else
            {
                pipelines.Add(changed);
                this.StagesOf(organizationId).AddRange(DefaultStages(changed.Id));
            }

            this.Audits.Add(audit with { TargetId = changed.Id });
            return Task.FromResult(new DealPipelineUpsertResult(DealPipelineWriteStatus.Ok, changed.Id));
        }
    }

    /// <inheritdoc />
    Task<DealPipelineWriteStatus> IDealPipelineStore.SetArchivedAsync(
        OrganizationId organizationId,
        DealActor actor,
        Guid pipelineId,
        bool archived,
        Guid moveToStageId,
        DateTimeOffset now,
        AuditLogEntry audit,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(audit);
        lock (_gate)
        {
            List<DealPipelineRecord> pipelines = this.PipelinesOf(organizationId);
            int index = pipelines.FindIndex(p => p.Id == pipelineId);
            if (index < 0)
            {
                return Task.FromResult(DealPipelineWriteStatus.NotFound);
            }

            if (!actor.MayChange(pipelines[index].OwnerMemberId))
            {
                return Task.FromResult(DealPipelineWriteStatus.Forbidden);
            }

            if (archived && pipelines[index].IsDefault)
            {
                return Task.FromResult(DealPipelineWriteStatus.IsDefault);
            }

            pipelines[index] = pipelines[index] with { Archived = archived };
            this.Audits.Add(audit with { TargetId = pipelineId });
            return Task.FromResult(DealPipelineWriteStatus.Ok);
        }
    }

    /// <inheritdoc />
    Task<DealPipelineWriteStatus> IDealPipelineStore.ReorderAsync(
        OrganizationId organizationId,
        DealActor actor,
        IReadOnlyList<Guid> pipelineIds,
        DateTimeOffset now,
        AuditLogEntry audit,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(pipelineIds);
        ArgumentNullException.ThrowIfNull(audit);
        lock (_gate)
        {
            List<DealPipelineRecord> pipelines = this.PipelinesOf(organizationId);
            if (pipelines.FirstOrDefault(p => p.Id == pipelineIds[0] && !p.Archived) is not { } first)
            {
                return Task.FromResult(DealPipelineWriteStatus.Invalid);
            }

            if (!actor.MayChange(first.OwnerMemberId) || (first.OwnerMemberId != Guid.Empty && first.OwnerMemberId != actor.MemberId))
            {
                return Task.FromResult(DealPipelineWriteStatus.Forbidden);
            }

            List<DealPipelineRecord> group = [.. pipelines.Where(p => p.OwnerMemberId == first.OwnerMemberId && !p.Archived)];
            if (pipelineIds.Count != group.Count || !pipelineIds.ToHashSet().SetEquals(group.Select(static p => p.Id)))
            {
                return Task.FromResult(DealPipelineWriteStatus.Invalid);
            }

            _ = pipelines.RemoveAll(p => pipelineIds.Contains(p.Id));
            pipelines.AddRange(pipelineIds.Select(id => group.Single(p => p.Id == id)));
            this.Audits.Add(audit);
            return Task.FromResult(DealPipelineWriteStatus.Ok);
        }
    }

    /// <inheritdoc />
    public Task<DealPipelineWriteStatus> SetDefaultAsync(
        OrganizationId organizationId,
        Guid pipelineId,
        DateTimeOffset now,
        AuditLogEntry audit,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(audit);
        lock (_gate)
        {
            List<DealPipelineRecord> pipelines = this.PipelinesOf(organizationId);
            if (pipelines.FirstOrDefault(p => p.Id == pipelineId) is not { } wanted)
            {
                return Task.FromResult(DealPipelineWriteStatus.NotFound);
            }

            if (wanted.Archived || !wanted.ForEverybody)
            {
                return Task.FromResult(DealPipelineWriteStatus.Invalid);
            }

            for (int i = 0; i < pipelines.Count; i++)
            {
                pipelines[i] = pipelines[i] with { IsDefault = pipelines[i].Id == pipelineId };
            }

            this.Audits.Add(audit with { TargetId = pipelineId });
            return Task.FromResult(DealPipelineWriteStatus.Ok);
        }
    }

    private static bool Usable(DealPipelineRecord pipeline, DealActor actor)
        => actor.ManagesAll
            || pipeline.OwnerMemberId == actor.MemberId
            || (pipeline.OwnerMemberId == Guid.Empty && (pipeline.ForEverybody || pipeline.MemberIds.Contains(actor.MemberId)));

    private static IEnumerable<DealStageRecord> DefaultStages(Guid pipelineId)
        => DealRules.DefaultStages.Select((s, i) => new DealStageRecord
        {
            Id = Guid.CreateVersion7(),
            Name = s.Name,
            ColorArgb = s.ColorArgb,
            SortOrder = i,
            PipelineId = pipelineId,
        });

    private List<DealPipelineRecord> PipelinesOf(OrganizationId organizationId)
    {
        if (!_pipelines.TryGetValue(organizationId, out List<DealPipelineRecord>? pipelines))
        {
            pipelines = [new DealPipelineRecord { Id = Guid.CreateVersion7(), Name = DealRules.FirstPipelineName, ForEverybody = true, IsDefault = true }];
            _pipelines[organizationId] = pipelines;
        }

        return pipelines;
    }

    private IEnumerable<DealRecord> Of(OrganizationId organizationId, Guid contactId)
        => _deals.Where(p => p.Key.OrganizationId == organizationId && p.Value.ContactId == contactId).Select(static p => p.Value);

    private List<DealStageRecord> StagesOf(OrganizationId organizationId)
    {
        if (!_stages.TryGetValue(organizationId, out List<DealStageRecord>? stages))
        {
            stages = [.. DefaultStages(this.PipelinesOf(organizationId)[0].Id)];
            _stages[organizationId] = stages;
        }

        return stages;
    }

    private Task<DealWriteResult> Change(
        OrganizationId organizationId,
        Guid dealId,
        long version,
        Func<DealRecord, bool> allowed,
        Func<DealRecord, DealRecord> change,
        DateTimeOffset now)
    {
        lock (_gate)
        {
            if (_deals.GetValueOrDefault((organizationId, dealId)) is not { } deal)
            {
                return Task.FromResult(new DealWriteResult(DealWriteStatus.NotFound, null));
            }

            if (deal.Version != version)
            {
                return Task.FromResult(new DealWriteResult(DealWriteStatus.Stale, deal));
            }

            if (!allowed(deal))
            {
                return Task.FromResult(new DealWriteResult(DealWriteStatus.Refused, null));
            }

            DealRecord changed = change(deal) with { ChangedAt = now, Version = version + 1 };
            _deals[(organizationId, dealId)] = changed;
            return Task.FromResult(new DealWriteResult(DealWriteStatus.Ok, changed));
        }
    }
}

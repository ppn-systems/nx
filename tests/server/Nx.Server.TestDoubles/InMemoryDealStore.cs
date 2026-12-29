// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Deals;
using Nx.Domain.Omnichannel.Inbox;

namespace Nx.Server.TestDoubles;

/// <summary>
/// In-memory <see cref="IDealStore"/> and <see cref="IDealStageStore"/> for service tests. It keeps the rules a service
/// relies on (one open deal per contact, versions, steps in order); locking, merge and erasure are the database's.
/// </summary>
public sealed class InMemoryDealStore : IDealStore, IDealStageStore
{
    private readonly System.Threading.Lock _gate = new();
    private readonly InMemoryOmnichannelStore _conversations;
    private readonly InMemoryInboxQueryStore _inbox;
    private readonly Dictionary<(OrganizationId OrganizationId, Guid Id), DealRecord> _deals = [];
    private readonly Dictionary<OrganizationId, List<DealStageRecord>> _stages = [];

    /// <summary>Initializes a new <see cref="InMemoryDealStore"/>.</summary>
    public InMemoryDealStore(InMemoryOmnichannelStore conversations, InMemoryInboxQueryStore inbox)
    {
        ArgumentNullException.ThrowIfNull(conversations);
        ArgumentNullException.ThrowIfNull(inbox);
        _conversations = conversations;
        _inbox = inbox;
    }

    /// <summary>Gets the audit entries of the step changes, oldest first.</summary>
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
        MemberId by,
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

            DealRecord deal = new()
            {
                Id = Guid.CreateVersion7(),
                ContactId = contactId,
                StageId = this.StagesOf(organizationId).First(static s => !s.Archived).Id,
                Need = string.Empty,
                Outcome = DealOutcome.Open,
                LostReason = DealLostReason.None,
                OpenedBy = by.Value,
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
        MemberId by,
        DateTimeOffset now,
        CancellationToken ct = default)
        => this.Change(
            organizationId,
            dealId,
            version,
            d => d.Outcome == DealOutcome.Open && this.StagesOf(organizationId).Any(s => s.Id == stageId && !s.Archived),
            d => d with { StageId = stageId },
            now);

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
            IReadOnlyList<DealStageRecord> listed = [.. this.StagesOf(organizationId).Where(s => includeArchived || !s.Archived).OrderBy(static s => s.SortOrder)];
            return Task.FromResult(listed);
        }
    }

    /// <inheritdoc />
    public Task<DealStageUpsertResult> UpsertAsync(
        OrganizationId organizationId,
        Guid stageId,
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
            if (stages.Any(s => !s.Archived && s.Id != stageId && InMemoryTagStore.Fold(s.Name) == InMemoryTagStore.Fold(name)))
            {
                return Task.FromResult(new DealStageUpsertResult(DealStageWriteStatus.NameConflict, Guid.Empty));
            }

            int index = stages.FindIndex(s => s.Id == stageId);
            if (stageId == Guid.Empty)
            {
                if (stages.Count(static s => !s.Archived) >= DealRules.MaxActiveStages)
                {
                    return Task.FromResult(new DealStageUpsertResult(DealStageWriteStatus.LimitReached, Guid.Empty));
                }

                stageId = Guid.CreateVersion7();
                stages.Add(new DealStageRecord { Id = stageId, Name = name, ColorArgb = colorArgb, SortOrder = stages.Count });
            }
            else if (index < 0)
            {
                return Task.FromResult(new DealStageUpsertResult(DealStageWriteStatus.NotFound, Guid.Empty));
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

            if (archived && stages.Count(static s => !s.Archived) <= 1)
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
        IReadOnlyList<Guid> stageIds,
        DateTimeOffset now,
        AuditLogEntry audit,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stageIds);
        lock (_gate)
        {
            List<DealStageRecord> stages = this.StagesOf(organizationId);
            if (!stages.Where(static s => !s.Archived).Select(static s => s.Id).ToHashSet().SetEquals(stageIds))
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

    private IEnumerable<DealRecord> Of(OrganizationId organizationId, Guid contactId)
        => _deals.Where(p => p.Key.OrganizationId == organizationId && p.Value.ContactId == contactId).Select(static p => p.Value);

    private List<DealStageRecord> StagesOf(OrganizationId organizationId)
    {
        if (!_stages.TryGetValue(organizationId, out List<DealStageRecord>? stages))
        {
            stages =
            [
                .. DealRules.DefaultStages.Select(static (s, i) => new DealStageRecord { Id = Guid.CreateVersion7(), Name = s.Name, ColorArgb = s.ColorArgb, SortOrder = i }),
            ];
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

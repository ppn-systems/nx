// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Shell.Services.Abstractions;
using Nx.Shell.Services.Session;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Contacts;
using Nx.Socket.Omnichannel.Customers;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Rooms;

namespace Nx.Shell.Services.Omnichannel;

/// <summary>
/// Adapts the deal and follow-up socket calls to <see cref="ICustomerCareClient"/>, and keeps the step and the task
/// time of the customer's conversations in step with what the server answers and pushes. Nothing is stored.
/// </summary>
internal sealed class CustomerCareSessionService(
    IDealSocketClient deals,
    IFollowUpSocketClient followUps,
    IWorkspaceSessionState state,
    ChannelRoomStore rooms,
    ICustomerSocketClient customers,
    IChannelContactSocketClient contacts,
    Func<IReadOnlyList<Guid>, CancellationToken, Task<IReadOnlyDictionary<Guid, string>>> memberNames) : ICustomerCareClient
{
    /// <inheritdoc />
    public async Task<(OpStatus Status, IReadOnlyList<CustomerPipeline> Pipelines)> LoadPipelinesAsync(CancellationToken ct = default)
    {
        if (!state.OmnichannelPermissions.CanRead)
        {
            return (OpStatus.Forbidden, []);
        }

        ListDealPipelinesOutcome outcome = await SocketCallGuard.AnsweredAsync(
            () => deals.ListDealPipelinesAsync(includeArchived: true, ct),
            static status => new ListDealPipelinesOutcome(status, []),
            ct).ConfigureAwait(false);
        return (outcome.Status, [.. outcome.Pipelines.Select(static p => new CustomerPipeline(
            p.PipelineId, p.Name, p.SortOrder, p.IsArchived, p.OwnerMemberId, p.IsDefault, p.CanUse, Map(p.Stages)))]);
    }

    /// <inheritdoc />
    public async Task<OpStatus> SavePipelineAsync(Guid pipelineId, string name, CancellationToken ct = default)
    {
        if (!state.OmnichannelPermissions.CanHandle)
        {
            return OpStatus.Forbidden;
        }

        // The app makes the member's own pipelines only; on a rename the server ignores that.
        DealPipelineDraft draft = new(pipelineId, name, Personal: true, ForEverybody: false, []);
        UpsertDealPipelineOutcome outcome = await SocketCallGuard.AnsweredAsync(
            () => deals.UpsertDealPipelineAsync(draft, ct),
            static status => new UpsertDealPipelineOutcome(status, Guid.Empty),
            ct).ConfigureAwait(false);
        return outcome.Status;
    }

    /// <inheritdoc />
    public Task<OpStatus> ArchivePipelineAsync(Guid pipelineId, bool archived, Guid moveToStageId, CancellationToken ct = default)
        => this.ShapeAsync(() => deals.ArchiveDealPipelineAsync(pipelineId, archived, moveToStageId, ct), ct);

    /// <inheritdoc />
    public Task<OpStatus> ReorderPipelinesAsync(IReadOnlyList<Guid> pipelineIds, CancellationToken ct = default)
        => this.ShapeAsync(() => deals.ReorderDealPipelinesAsync(pipelineIds, ct), ct);

    /// <inheritdoc />
    public async Task<OpStatus> SaveStageAsync(Guid pipelineId, Guid stageId, string name, uint colorArgb, CancellationToken ct = default)
    {
        if (!state.OmnichannelPermissions.CanHandle)
        {
            return OpStatus.Forbidden;
        }

        UpsertDealStageOutcome outcome = await SocketCallGuard.AnsweredAsync(
            () => deals.UpsertDealStageAsync(stageId, name, colorArgb, pipelineId, ct),
            static status => new UpsertDealStageOutcome(status, Guid.Empty),
            ct).ConfigureAwait(false);
        return outcome.Status;
    }

    /// <inheritdoc />
    public Task<OpStatus> ArchiveStageAsync(Guid stageId, bool archived, Guid moveToStageId, CancellationToken ct = default)
        => this.ShapeAsync(() => deals.ArchiveDealStageAsync(stageId, archived, moveToStageId, ct), ct);

    /// <inheritdoc />
    public Task<OpStatus> ReorderStagesAsync(IReadOnlyList<Guid> stageIds, CancellationToken ct = default)
        => this.ShapeAsync(() => deals.ReorderDealStagesAsync(stageIds, ct), ct);

    /// <inheritdoc />
    public async Task<CustomerDeals> LoadDealsAsync(Guid contactId, CancellationToken ct = default)
    {
        if (!state.OmnichannelPermissions.CanRead)
        {
            return new CustomerDeals(OpStatus.Forbidden, []);
        }

        ContactDealsOutcome outcome = await SocketCallGuard.AnsweredAsync(
            () => deals.GetContactDealsAsync(contactId, ct),
            static status => new ContactDealsOutcome(status, []),
            ct).ConfigureAwait(false);
        return new CustomerDeals(outcome.Status, [.. outcome.Deals.Select(Map)]);
    }

    /// <inheritdoc />
    public Task<CustomerDealWriteOutcome> OpenDealAsync(Guid contactId, Guid conversationId, Guid pipelineId, CancellationToken ct = default)
        => this.WriteAsync(() => deals.OpenDealAsync(contactId, conversationId, pipelineId, ct), ct);

    /// <inheritdoc />
    public Task<CustomerDealWriteOutcome> UpdateDealAsync(Guid dealId, long version, string need, long? amount, CancellationToken ct = default)
        => this.WriteAsync(() => deals.UpdateDealAsync(dealId, version, need, amount, ct), ct);

    /// <inheritdoc />
    public Task<CustomerDealWriteOutcome> MoveDealAsync(Guid dealId, long version, Guid stageId, CancellationToken ct = default)
        => this.WriteAsync(() => deals.MoveDealStageAsync(dealId, version, stageId, ct), ct);

    /// <inheritdoc />
    public Task<CustomerDealWriteOutcome> WinDealAsync(Guid dealId, long version, long amount, CancellationToken ct = default)
        => this.WriteAsync(() => deals.CloseDealAsWonAsync(dealId, version, amount, ct), ct);

    /// <inheritdoc />
    public Task<CustomerDealWriteOutcome> LoseDealAsync(Guid dealId, long version, DealLostReason reason, CancellationToken ct = default)
        => this.WriteAsync(() => deals.CloseDealAsLostAsync(dealId, version, reason, ct), ct);

    /// <inheritdoc />
    public Task<CustomerDealWriteOutcome> ReopenDealAsync(Guid dealId, long version, CancellationToken ct = default)
        => this.WriteAsync(() => deals.ReopenDealAsync(dealId, version, ct), ct);

    /// <inheritdoc />
    public async Task<CustomerTasks> LoadTasksAsync(Guid contactId, CancellationToken ct = default)
    {
        if (!state.OmnichannelPermissions.CanRead)
        {
            return new CustomerTasks(OpStatus.Forbidden, null, []);
        }

        GetFollowUpsOutcome outcome = await SocketCallGuard.AnsweredAsync(
            () => followUps.GetFollowUpsAsync(contactId, ct),
            static status => new GetFollowUpsOutcome(status, null, []),
            ct).ConfigureAwait(false);
        return new CustomerTasks(outcome.Status, MapOrNull(outcome.Open), [.. outcome.Finished.Select(Map)]);
    }

    /// <inheritdoc />
    public Task<CustomerTaskWriteOutcome> SetTaskAsync(Guid conversationId, CustomerTaskDraft draft, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        Guid contactId = rooms.TryGet(conversationId, out ConversationRoomItem? room) ? room.ChannelContactId : Guid.Empty;
        FollowUpDraft wire = new(draft.Kind, draft.Note, draft.DueAtUtc.ToUnixTimeMilliseconds(), draft.MemberId);
        return this.TaskWriteAsync(contactId, () => followUps.SetFollowUpAsync(conversationId, wire, ct), ct);
    }

    /// <inheritdoc />
    public Task<CustomerTaskWriteOutcome> SetContactTaskAsync(Guid contactId, CustomerTaskDraft draft, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        FollowUpDraft wire = new(draft.Kind, draft.Note, draft.DueAtUtc.ToUnixTimeMilliseconds(), draft.MemberId);
        return this.TaskWriteAsync(contactId, () => followUps.SetContactFollowUpAsync(contactId, wire, ct), ct);
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, string Name)> LoadCustomerNameAsync(Guid contactId, CancellationToken ct = default)
    {
        if (!state.OmnichannelPermissions.CanRead)
        {
            return (OpStatus.Forbidden, string.Empty);
        }

        GetChannelContactOutcome outcome = await SocketCallGuard.AnsweredAsync(
            () => contacts.GetChannelContactAsync(contactId, ct),
            static status => new GetChannelContactOutcome(status, null),
            ct).ConfigureAwait(false);
        return (outcome.Status, outcome.Contact?.DisplayName ?? string.Empty);
    }

    /// <inheritdoc />
    public Task<CustomerTaskWriteOutcome> FinishTaskAsync(CustomerTask task, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(task);
        return this.TaskWriteAsync(task.ContactId, () => followUps.FinishFollowUpAsync(task.TaskId, task.Version, null, ct), ct);
    }

    /// <inheritdoc />
    public async Task<CustomerListPage> LoadCustomersAsync(CustomerListRequest request, CustomerListKey? after, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!state.OmnichannelPermissions.CanRead)
        {
            return new CustomerListPage(OpStatus.Forbidden, [], null);
        }

        CustomerListQuery query = new(
            request.EndOfDayUtc.ToUnixTimeMilliseconds(), request.Filter, request.StageId, request.Mine, PipelineId: request.PipelineId);
        CustomerPageKey? from = after is null ? null : new(after.ContactId, after.HasTask, after.AtUnixMs);
        CustomerListOutcome outcome = await SocketCallGuard.AnsweredAsync(
            () => customers.ListCustomersAsync(query, from, ct),
            static status => new CustomerListOutcome(status, [], null),
            ct).ConfigureAwait(false);
        CustomerListKey? next = outcome.Next is { } key ? new(key.ContactId, key.HasFollowUp, key.AtUnixMs) : null;
        return new CustomerListPage(outcome.Status, [.. outcome.Customers.Select(Map)], next);
    }

    /// <inheritdoc />
    public async Task<CustomerTotals> LoadCustomerTotalsAsync(bool mine, DateTimeOffset endOfDayUtc, Guid pipelineId, CancellationToken ct = default)
    {
        if (!state.OmnichannelPermissions.CanRead)
        {
            return new CustomerTotals(OpStatus.Forbidden, 0, 0, 0, 0, []);
        }

        CustomerTotalsOutcome outcome = await SocketCallGuard.AnsweredAsync(
            () => customers.GetCustomerTotalsAsync(mine, endOfDayUtc.ToUnixTimeMilliseconds(), pipelineId, ct),
            static status => new CustomerTotalsOutcome(status, 0, 0, 0, 0, [], 0, 0, 0),
            ct).ConfigureAwait(false);
        return new CustomerTotals(
            outcome.Status,
            outcome.All,
            outcome.Overdue,
            outcome.Today,
            outcome.WithoutFollowUp,
            [.. outcome.Stages.Select(static s => new CustomerStageTotal(s.StageId, s.OpenDeals, s.Amount))],
            outcome.Won,
            outcome.Lost);
    }

    /// <inheritdoc />
    public async Task<ClosedDealPage> LoadClosedDealsAsync(ClosedDealRequest request, ClosedDealKey? after, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!state.OmnichannelPermissions.CanRead)
        {
            return new ClosedDealPage(OpStatus.Forbidden, [], null);
        }

        ClosedDealQuery query = new(request.Outcome, request.PipelineId, request.Mine);
        ClosedDealPageKey? from = after is null ? null : new(after.DealId, after.ClosedAtUnixMs);
        ClosedDealListOutcome outcome = await SocketCallGuard.AnsweredAsync(
            () => customers.ListClosedDealsAsync(query, from, ct),
            static status => new ClosedDealListOutcome(status, [], null),
            ct).ConfigureAwait(false);
        ClosedDealKey? next = outcome.Next is { } key ? new(key.DealId, key.ClosedAtUnixMs) : null;
        return new ClosedDealPage(outcome.Status, [.. outcome.Customers.Select(Map)], next);
    }

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<Guid, string>> LoadMemberNamesAsync(IReadOnlyList<Guid> memberIds, CancellationToken ct = default)
        => memberNames(memberIds, ct);

    /// <inheritdoc />
    public IDisposable SubscribeDealChanged(Action<CustomerDeal> onChanged)
    {
        ArgumentNullException.ThrowIfNull(onChanged);
        return deals.SubscribeDealChanged(deal => onChanged(Map(deal)));
    }

    /// <inheritdoc />
    public IDisposable SubscribePipelinesChanged(Action onChanged)
    {
        ArgumentNullException.ThrowIfNull(onChanged);
        // The steps the event carries are those of the default pipeline alone: only that something changed counts.
        return deals.SubscribeDealStagesChanged(_ => onChanged());
    }

    /// <inheritdoc />
    public IDisposable SubscribeTaskChanged(Action<Guid, CustomerTask?> onChanged)
    {
        ArgumentNullException.ThrowIfNull(onChanged);
        return followUps.SubscribeFollowUpChanged(change => onChanged(change.ContactId, MapOrNull(change.Open)));
    }

    /// <inheritdoc />
    public IDisposable SubscribeTaskDue(Action<CustomerTask> onDue)
    {
        ArgumentNullException.ThrowIfNull(onDue);
        return followUps.SubscribeFollowUpDue(due => onDue(Map(due)));
    }

    /// <summary>A pushed deal: its step, or none once it is closed, goes to every conversation of the customer.</summary>
    internal void OnDealPush(DealSnapshot deal)
    {
        // A deal a merge closed is not the one the surviving customer works on.
        if (deal.LostReason != DealLostReason.Merged)
        {
            this.ApplyStage(deal.ContactId, deal.Outcome == DealOutcome.Open ? deal.StageId : Guid.Empty);
        }
    }

    /// <summary>A pushed change of the open task goes to every conversation of the customer.</summary>
    internal void OnTaskPush(FollowUpChange change) => this.ApplyDue(change.ContactId, MapOrNull(change.Open)?.DueAtUtc);

    private void ApplyStage(Guid contactId, Guid stageId)
        => this.Apply(contactId, room => room.OpenDealStageId == stageId ? null : room with { OpenDealStageId = stageId });

    private void ApplyDue(Guid contactId, DateTimeOffset? due)
        => this.Apply(contactId, room => room.TaskDueUtc == due ? null : room with { TaskDueUtc = due });

    private void Apply(Guid contactId, Func<ConversationRoomItem, ConversationRoomItem?> change)
    {
        if (contactId == Guid.Empty)
        {
            return;
        }

        foreach (KeyValuePair<Guid, ConversationRoomItem> pair in rooms.Entries)
        {
            if (pair.Value.ChannelContactId != contactId || change(pair.Value) is null)
            {
                continue;
            }

            if (rooms.Update(pair.Key, room => change(room) ?? room) is { } updated)
            {
                rooms.RaiseRoomChanged(updated);
            }
        }
    }

    private async Task<OpStatus> ShapeAsync(Func<Task<OpStatus>> call, CancellationToken ct)
        => state.OmnichannelPermissions.CanHandle
            ? await SocketCallGuard.AnsweredAsync(call, static status => status, ct).ConfigureAwait(false)
            : OpStatus.Forbidden;

    private async Task<CustomerDealWriteOutcome> WriteAsync(Func<Task<DealWriteOutcome>> call, CancellationToken ct)
    {
        if (!state.OmnichannelPermissions.CanHandle)
        {
            return new CustomerDealWriteOutcome(OpStatus.Forbidden, null);
        }

        DealWriteOutcome outcome = await SocketCallGuard.AnsweredAsync(
            call, static status => new DealWriteOutcome(status, null), ct).ConfigureAwait(false);
        if (outcome.Deal is { } deal)
        {
            this.OnDealPush(deal);
        }

        return new CustomerDealWriteOutcome(outcome.Status, outcome.Deal is null ? null : Map(outcome.Deal));
    }

    private async Task<CustomerTaskWriteOutcome> TaskWriteAsync(Guid contactId, Func<Task<FollowUpOutcome>> call, CancellationToken ct)
    {
        if (!state.OmnichannelPermissions.CanHandle)
        {
            return new CustomerTaskWriteOutcome(OpStatus.Forbidden, null);
        }

        FollowUpOutcome outcome = await SocketCallGuard.AnsweredAsync(
            call, static status => new FollowUpOutcome(status, null), ct).ConfigureAwait(false);
        CustomerTask? open = MapOrNull(outcome.Open);
        if (outcome.IsOk)
        {
            this.ApplyDue(contactId, open?.DueAtUtc);
        }

        return new CustomerTaskWriteOutcome(outcome.Status, open);
    }

    private static IReadOnlyList<CustomerDealStage> Map(IReadOnlyList<DealStageSnapshot> stages)
        => [.. stages.Select(static s => new CustomerDealStage(s.StageId, s.Name, s.ColorArgb, s.SortOrder, s.IsArchived))];

    private static CustomerDeal Map(DealSnapshot d)
        => new(
            d.DealId,
            d.ContactId,
            d.StageId,
            d.Need,
            d.Amount,
            d.Outcome,
            d.LostReason,
            d.ClosedAtUnixMs > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(d.ClosedAtUnixMs) : null,
            d.Version);

    private static CustomerListEntry Map(CustomerSnapshot c)
    {
        // The key the server orders by: the due time of the task, or without one when the deal last changed.
        CustomerListKey key = new(c.ContactId, c.FollowUp is not null, c.FollowUp?.DueAtUnixMs ?? c.Deal?.ChangedAtUnixMs ?? 0);
        return new(
            c.DisplayName,
            c.ConversationId,
            c.ChannelKind,
            c.AssigneeMemberIds,
            c.Deal is null ? null : Map(c.Deal),
            MapOrNull(c.FollowUp),
            key);
    }

    private static CustomerTask Map(FollowUpSnapshot f)
        => new(
            f.FollowUpId,
            f.ContactId,
            f.ConversationId,
            f.Kind,
            f.Note,
            DateTimeOffset.FromUnixTimeMilliseconds(f.DueAtUnixMs),
            f.Version,
            f.DoneAtUnixMs > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(f.DoneAtUnixMs) : null)
        {
            MemberId = f.MemberId,
        };

    private static CustomerTask? MapOrNull(FollowUpSnapshot? f) => f is null ? null : Map(f);
}

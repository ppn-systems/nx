// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Socket.Abstractions;
using Nx.Socket.Omnichannel;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// The customers in care, as the board, the list and the member's own tasks show them. It holds them in memory only and
/// drops them when the page is left or the right to read them is lost. A change push updates a row at once and has the
/// list read again, so that filters, order and totals are the server's; an answer of an older wish never lands.
/// </summary>
public sealed class CustomerListScreen : IDisposable
{
    /// <summary>Most pages read before the rest waits for <see cref="LoadMoreAsync"/>.</summary>
    public const int PagesRead = 10;

    /// <summary>How long changes are gathered before the list is read again.</summary>
    public static readonly TimeSpan Gather = TimeSpan.FromSeconds(1);

    private readonly Func<ICustomerSocketClient?> _customersClient;
    private readonly Func<IDealSocketClient?> _dealsClient;
    private readonly Func<IFollowUpSocketClient?> _followUpsClient;
    private readonly Func<string, bool> _can;
    private readonly TimeProvider _time;
    private readonly LoadSequence _sequence = new();
    private readonly ScreenCommand _command = new();
    private readonly ClientSubscription<IDealSocketClient> _dealPush;
    private readonly ClientSubscription<IDealSocketClient> _stagePush;
    private readonly ClientSubscription<IFollowUpSocketClient> _followUpPush;
    private readonly ITimer _gather;
    private List<CustomerSnapshot> _rows = [];
    private IReadOnlyList<DealStageSnapshot> _stages = [];
    private CustomerPageKey? _next;
    private bool _gathering;
    private bool _changed;
    private bool _disposed;

    /// <summary>Initializes the screen.</summary>
    public CustomerListScreen(
        Func<ICustomerSocketClient?> customers,
        Func<IDealSocketClient?> deals,
        Func<IFollowUpSocketClient?> followUps,
        CrmNames names,
        Func<string, bool> can,
        TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(customers);
        ArgumentNullException.ThrowIfNull(deals);
        ArgumentNullException.ThrowIfNull(followUps);
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(can);
        ArgumentNullException.ThrowIfNull(time);
        _customersClient = customers;
        _dealsClient = deals;
        _followUpsClient = followUps;
        this.Names = names;
        _can = can;
        _time = time;
        _dealPush = new(client => client.SubscribeDealChanged(this.OnDealChanged));
        _stagePush = new(client => client.SubscribeDealStagesChanged(this.OnStagesChanged));
        _followUpPush = new(client => client.SubscribeFollowUpChanged(this.OnFollowUpChanged));
        _gather = time.CreateTimer(_ => _ = this.FlushAsync(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    /// <summary>Raised after a change that did not come from a call of the page.</summary>
    public event Action? Changed;

    /// <summary>Gets the names of the members in charge.</summary>
    public CrmNames Names { get; }

    /// <summary>Gets the filters the rows answer.</summary>
    public CrmQuery Query { get; private set; } = new();

    /// <summary>Gets the customers read, in the server's order.</summary>
    public IReadOnlyList<CustomerSnapshot> Customers => _rows;

    /// <summary>Gets the steps in use, in the server's order.</summary>
    public IReadOnlyList<DealStageSnapshot> Stages => [.. _stages.Where(static s => !s.IsArchived).OrderBy(static s => s.SortOrder)];

    /// <summary>Gets the totals of the customers the member sees, or null.</summary>
    public CustomerTotalsOutcome? Totals { get; private set; }

    /// <summary>Gets a value indicating whether the rows are being read.</summary>
    public bool IsLoading { get; private set; }

    /// <summary>Gets a value indicating whether the rows of the present filters arrived.</summary>
    public bool IsLoaded { get; private set; }

    /// <summary>Gets the localization key of why the rows could not be read, or null.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>Gets the localization key of why the last change was refused, or null.</summary>
    public string? ActionErrorKey { get; private set; }

    /// <summary>Gets a value indicating whether more customers can be read.</summary>
    public bool HasMore => _next is not null;

    /// <summary>Gets a value indicating whether a change is in flight.</summary>
    public bool IsBusy => _command.IsBusy;

    /// <summary>Gets a value indicating whether the member may change deals and tasks.</summary>
    public bool CanHandle => _can(AdminPermissions.ConversationHandle);

    /// <summary>Gets the number of customers that have a task and no open deal, which the board has no column for.</summary>
    public int WithoutStage => _rows.Count(static r => r.Deal is null);

    /// <summary>Returns the customers of a step, in the server's order.</summary>
    public IReadOnlyList<CustomerSnapshot> Column(Guid stageId) => [.. _rows.Where(r => r.Deal?.StageId == stageId)];

    /// <summary>
    /// Returns the number at the head of a column. While not every customer is read it is the server's total, which only
    /// stands for the unfiltered board.
    /// </summary>
    public int Count(Guid stageId)
        => this.HasMore && this.Query.Filter == CustomerListFilter.All && this.TotalOf(stageId) is { } total
            ? total.OpenDeals
            : this.Column(stageId).Count;

    /// <summary>Returns the server's total of a step, or null.</summary>
    public CustomerStageTotalSnapshot? TotalOf(Guid stageId) => this.Totals?.Stages.FirstOrDefault(s => s.StageId == stageId);

    /// <summary>Reads the steps, the totals and the customers of <paramref name="query"/>.</summary>
    public async Task LoadAsync(CrmQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        ICustomerSocketClient? customers = _customersClient();
        IDealSocketClient? deals = _dealsClient();
        IFollowUpSocketClient? followUps = _followUpsClient();
        if (_disposed || customers is null || deals is null || followUps is null || !_can(AdminPermissions.ConversationRead))
        {
            return;
        }

        _dealPush.Attach(deals);
        _stagePush.Attach(deals);
        _followUpPush.Attach(followUps);

        // The rows of other filters are not an answer to these.
        if (query != this.Query)
        {
            this.Query = query;
            _rows = [];
            _next = null;
            this.IsLoaded = false;
        }

        _changed = false;
        await _sequence.RunAsync(
            v => this.IsLoading = v,
            k => this.ErrorKey = k,
            async ticket =>
            {
                long endOfDay = CrmText.EndOfDayUnixMs(_time);
                ListDealStagesOutcome stages = await deals.ListDealStagesAsync(false, ct).ConfigureAwait(false);
                CustomerTotalsOutcome totals = await customers.GetCustomerTotalsAsync(query.Mine, endOfDay, ct: ct).ConfigureAwait(false);
                List<CustomerSnapshot> rows = [];
                HashSet<Guid> ids = [];
                CustomerPageKey? after = null;
                for (int page = 0; page < PagesRead && _sequence.IsCurrent(ticket); page++)
                {
                    CustomerListOutcome read = await customers.ListCustomersAsync(Ask(query, endOfDay), after, ct).ConfigureAwait(false);
                    if (read.Status != OpStatus.Ok)
                    {
                        if (_sequence.IsCurrent(ticket))
                        {
                            this.ErrorKey = ScreenErrors.ForStatus(read.Status);
                        }

                        return;
                    }

                    rows.AddRange(read.Customers.Where(r => ids.Add(r.ContactId)));
                    after = read.Next;
                    if (after is null)
                    {
                        break;
                    }
                }

                await this.Names.ReadAsync(rows.SelectMany(Members), ct).ConfigureAwait(false);
                if (!_sequence.IsCurrent(ticket))
                {
                    return;
                }

                if (stages.Status == OpStatus.Ok)
                {
                    _stages = stages.Stages;
                }

                this.Totals = totals.Status == OpStatus.Ok ? totals : null;
                _rows = rows;
                _next = after;
                this.IsLoaded = true;
            },
            ct).ConfigureAwait(false);

        // A change arrived while this read was under way.
        if (_changed)
        {
            this.Gathered();
        }
    }

    /// <summary>Reads the present filters again.</summary>
    public Task ReloadAsync(CancellationToken ct = default) => this.LoadAsync(this.Query, ct);

    /// <summary>Reads the next page.</summary>
    public async Task LoadMoreAsync(CancellationToken ct = default)
    {
        ICustomerSocketClient? customers = _customersClient();
        if (customers is null || _next is not { } after || this.IsLoading)
        {
            return;
        }

        CrmQuery query = this.Query;
        await _sequence.RunAsync(
            v => this.IsLoading = v,
            k => this.ActionErrorKey = k,
            async ticket =>
            {
                CustomerListOutcome read = await customers.ListCustomersAsync(Ask(query, CrmText.EndOfDayUnixMs(_time)), after, ct).ConfigureAwait(false);
                if (read.Status != OpStatus.Ok)
                {
                    this.ActionErrorKey = ScreenErrors.ForStatus(read.Status);
                    return;
                }

                await this.Names.ReadAsync(read.Customers.SelectMany(Members), ct).ConfigureAwait(false);
                if (!_sequence.IsCurrent(ticket))
                {
                    return;
                }

                HashSet<Guid> held = [.. _rows.Select(static r => r.ContactId)];
                _rows = [.. _rows, .. read.Customers.Where(r => held.Add(r.ContactId))];
                _next = read.Next;
            },
            ct).ConfigureAwait(false);

        // A change arrived while this read was under way.
        if (_changed)
        {
            this.Gathered();
        }
    }

    /// <summary>Moves a customer's open deal to another step: shown at once, taken back when the server refuses.</summary>
    public async Task<bool> MoveAsync(Guid contactId, Guid stageId, CancellationToken ct = default)
    {
        CustomerSnapshot? row = this.Find(contactId);
        IDealSocketClient? client = _dealsClient();
        if (!this.CanHandle || this.IsBusy || client is null || row?.Deal is not { } deal || deal.StageId == stageId
            || _stages.All(s => s.StageId != stageId || s.IsArchived))
        {
            return false;
        }

        DealSnapshot shown = deal with { StageId = stageId };
        this.Replace(row with { Deal = shown });
        DealSnapshot? answered = null;
        bool moved = await _command.RunAsync(
            async () =>
            {
                DealWriteOutcome outcome = await client.MoveDealStageAsync(deal.DealId, deal.Version, stageId, ct).ConfigureAwait(false);
                answered = outcome.Deal;
                return outcome.Status;
            },
            k => this.ActionErrorKey = k,
            ct,
            CrmText.RefusalKey,
            this.RaiseChanged).ConfigureAwait(false);

        // A push that arrived meanwhile is newer than what was guessed here.
        if (this.Find(contactId) is { } present && ReferenceEquals(present.Deal, shown))
        {
            this.Replace(present with { Deal = answered ?? (moved ? shown : deal) });
        }

        this.Invalidate();
        return moved;
    }

    /// <summary>Finishes the task of a row.</summary>
    public Task<bool> FinishAsync(Guid contactId, CancellationToken ct = default)
    {
        FollowUpSnapshot? task = this.Find(contactId)?.FollowUp;
        IFollowUpSocketClient? client = _followUpsClient();
        return task is null || client is null
            ? Task.FromResult(false)
            : this.WriteTaskAsync(contactId, () => client.FinishFollowUpAsync(task.FollowUpId, task.Version, null, ct), ct);
    }

    /// <summary>Gives the task of a row another time.</summary>
    public Task<bool> RescheduleAsync(Guid contactId, long dueAtUnixMs, CancellationToken ct = default)
    {
        FollowUpSnapshot? task = this.Find(contactId)?.FollowUp;
        IFollowUpSocketClient? client = _followUpsClient();
        return task is null || client is null
            ? Task.FromResult(false)
            : this.WriteTaskAsync(
                contactId,
                () =>
                {
                    FollowUpDraft moved = new(task.Kind, task.Note, dueAtUnixMs, task.MemberId);
                    return task.ConversationId == Guid.Empty
                        ? client.SetContactFollowUpAsync(contactId, moved, ct)
                        : client.SetFollowUpAsync(task.ConversationId, moved, ct);
                },
                ct);
    }

    /// <summary>Drops every customer and name from memory.</summary>
    public void Clear()
    {
        _ = _sequence.Begin();
        _rows = [];
        _next = null;
        _stages = [];
        this.Totals = null;
        this.IsLoaded = false;
        this.IsLoading = false;
        this.ErrorKey = null;
        this.ActionErrorKey = null;
        this.Names.Clear();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _disposed = true;
        _gather.Dispose();
        _dealPush.Dispose();
        _stagePush.Dispose();
        _followUpPush.Dispose();
        this.Changed = null;
        this.Clear();
    }

    private static CustomerListQuery Ask(CrmQuery query, long endOfDay) => new(endOfDay, query.Filter, query.StageId, query.Mine);

    private static IEnumerable<Guid> Members(CustomerSnapshot row)
        => row.FollowUp is { } task ? row.AssigneeMemberIds.Append(task.MemberId) : row.AssigneeMemberIds;

    private async Task<bool> WriteTaskAsync(Guid contactId, Func<Task<FollowUpOutcome>> send, CancellationToken ct)
    {
        if (!this.CanHandle || this.IsBusy)
        {
            return false;
        }

        FollowUpSnapshot? open = null;
        bool done = await _command.RunAsync(
            async () =>
            {
                FollowUpOutcome outcome = await send().ConfigureAwait(false);
                open = outcome.Open;
                return outcome.Status;
            },
            k => this.ActionErrorKey = k,
            ct,
            CrmText.RefusalKey,
            this.RaiseChanged).ConfigureAwait(false);
        if (done)
        {
            this.ApplyTask(contactId, open);
        }

        this.Invalidate();
        return done;
    }

    private CustomerSnapshot? Find(Guid contactId) => _rows.Find(r => r.ContactId == contactId);

    // A row with neither an open deal nor a task is no longer in care.
    private void Replace(CustomerSnapshot row)
        => _rows = row.Deal is null && row.FollowUp is null
            ? [.. _rows.Where(r => r.ContactId != row.ContactId)]
            : [.. _rows.Select(r => r.ContactId == row.ContactId ? row : r)];

    private void ApplyTask(Guid contactId, FollowUpSnapshot? open)
    {
        if (this.Find(contactId) is { } row)
        {
            this.Replace(row with { FollowUp = open });
        }
    }

    // A customer not held is never added from a push: only the list, which the server scopes, says who is seen.
    private void OnDealChanged(DealSnapshot deal)
    {
        if (this.Find(deal.ContactId) is { } row)
        {
            if (deal.Outcome == DealOutcome.Open)
            {
                if (row.Deal is null || row.Deal.DealId != deal.DealId || deal.Version >= row.Deal.Version)
                {
                    this.Replace(row with { Deal = deal });
                }
            }
            else if (row.Deal?.DealId == deal.DealId)
            {
                this.Replace(row with { Deal = null });
            }
        }

        this.Invalidate();
        this.RaiseChanged();
    }

    private void OnFollowUpChanged(FollowUpChange change)
    {
        this.ApplyTask(change.ContactId, change.Open);
        this.Invalidate();
        this.RaiseChanged();
    }

    private void OnStagesChanged(IReadOnlyList<DealStageSnapshot> stages)
    {
        _stages = stages;
        this.Invalidate();
        this.RaiseChanged();
    }

    private void Invalidate()
    {
        _changed = true;
        if (!this.IsLoading)
        {
            this.Gathered();
        }
    }

    // One timer for a burst of changes: it is not pushed back by the next one, so a busy inbox cannot starve the page.
    private void Gathered()
    {
        if (!_gathering && !_disposed)
        {
            _gathering = true;
            _ = _gather.Change(Gather, Timeout.InfiniteTimeSpan);
        }
    }

    private async Task FlushAsync()
    {
        _gathering = false;
        if (_disposed || this.IsLoading || !_changed)
        {
            return;
        }

        await this.ReloadAsync().ConfigureAwait(false);
        this.RaiseChanged();
    }

    private void RaiseChanged() => this.Changed?.Invoke();
}

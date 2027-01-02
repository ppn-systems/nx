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
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Customers;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.ViewModels.Screens.Crm;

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
    private readonly Dictionary<DealOutcome, (List<CustomerSnapshot> Rows, ClosedDealPageKey? Next)> _closed = [];
    // The deals reopened since the last further page of a closing column was asked for.
    private readonly HashSet<Guid> _reopened = [];
    private List<CustomerSnapshot> _rows = [];
    private CrmQuery _wanted = new();
    private CustomerPageKey? _next;
    private CustomerTotalsOutcome? _every;
    private bool _gathering;
    private bool _changed;
    private bool _disposed;

    /// <summary>Initializes the screen.</summary>
    public CustomerListScreen(
        Func<ICustomerSocketClient?> customers,
        Func<IDealSocketClient?> deals,
        Func<IFollowUpSocketClient?> followUps,
        MemberNames names,
        DealPipelineCatalog pipelines,
        Func<string, bool> can,
        TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(customers);
        ArgumentNullException.ThrowIfNull(deals);
        ArgumentNullException.ThrowIfNull(followUps);
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(pipelines);
        ArgumentNullException.ThrowIfNull(can);
        ArgumentNullException.ThrowIfNull(time);
        _customersClient = customers;
        _dealsClient = deals;
        _followUpsClient = followUps;
        this.Names = names;
        this.Pipelines = pipelines;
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
    public MemberNames Names { get; }

    /// <summary>Gets the pipelines and their steps.</summary>
    public DealPipelineCatalog Pipelines { get; }

    /// <summary>Gets what the rows were read for.</summary>
    public CrmSurface Surface { get; private set; }

    /// <summary>Gets the filters the rows answer.</summary>
    public CrmQuery Query { get; private set; } = new();

    /// <summary>Gets the customers read, in the server's order.</summary>
    public IReadOnlyList<CustomerSnapshot> Customers => _rows;

    /// <summary>Gets the pipeline whose steps the board shows.</summary>
    public Guid ShownPipelineId
        => this.Query.PipelineId != Guid.Empty ? this.Query.PipelineId : this.Pipelines.Default?.PipelineId ?? Guid.Empty;

    /// <summary>Gets the steps in use of <see cref="ShownPipelineId"/>, in the server's order.</summary>
    public IReadOnlyList<DealStageSnapshot> Stages => this.Pipelines.ActiveStagesOf(this.ShownPipelineId);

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

    // A move refused for its target: the pipelines on the screen are no longer the ones to choose from.
    private bool NeedsReload => CrmText.IsTargetGone(_command.LastStatus);

    /// <summary>Gets the card waiting for its order value or reason, or null.</summary>
    public DealCloseDraft? Closing { get; private set; }

    /// <summary>Gets the card waiting for another pipeline, or null.</summary>
    public DealMoveDraft? Moving { get; private set; }

    /// <summary>Gets the localization key of why the open dialog was refused, or null.</summary>
    public string? DialogErrorKey
    {
        get;
        private set
        {
            field = value;
            this.DialogFieldInError = FormField.None;
        }
    }

    /// <summary>Gets the field <see cref="DialogErrorKey"/> is about.</summary>
    public FormField DialogFieldInError { get; private set; }

    /// <summary>Gets a value indicating whether a dialog of this screen is open.</summary>
    public bool HasDialog => this.Closing is not null || this.Moving is not null;

    /// <summary>Returns the closed deals of a column read so far, the latest first.</summary>
    public List<CustomerSnapshot> ClosedOf(DealOutcome outcome)
        => _closed.TryGetValue(outcome, out (List<CustomerSnapshot> Rows, ClosedDealPageKey? Next) held) ? held.Rows : [];

    /// <summary>Returns the server's number of a closing column, or what is read while it is not known.</summary>
    public int ClosedCount(DealOutcome outcome)
        => this.Totals is { } totals ? (outcome == DealOutcome.Won ? totals.Won : totals.Lost) : this.ClosedOf(outcome).Count;

    /// <summary>Returns whether a closing column has another page.</summary>
    public bool HasMoreClosed(DealOutcome outcome)
        => _closed.TryGetValue(outcome, out (List<CustomerSnapshot> Rows, ClosedDealPageKey? Next) held) && held.Next is not null;

    /// <summary>
    /// Gets a value indicating whether the choice of a pipeline may leave customers out that the line under the board
    /// or list has to name.
    /// </summary>
    public bool HasElsewhere
        => this.Query.PipelineId != Guid.Empty && this.Query.StageId == Guid.Empty && this.Elsewhere != 0;

    /// <summary>Gets how many customers of the filter are in other pipelines or in none, or null when that is not known.</summary>
    public int? Elsewhere
        => this.Totals is { } shown && _every is { } every ? Math.Max(0, Of(every, this.Query.Filter) - Of(shown, this.Query.Filter)) : null;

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

    /// <summary>
    /// Reads the pipelines, the totals and the customers of <paramref name="wanted"/> as <paramref name="surface"/>
    /// means it, and for the board the first page of each closing column.
    /// </summary>
    public async Task LoadAsync(CrmQuery wanted, CrmSurface surface = CrmSurface.Tasks, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(wanted);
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
        if (wanted != _wanted || surface != this.Surface)
        {
            _wanted = wanted;
            this.Surface = surface;
            this.Query = this.Pipelines.Resolve(wanted, surface);
            _rows = [];
            _closed.Clear();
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
                CrmQuery query = wanted;
                if (surface != CrmSurface.Tasks)
                {
                    ListDealPipelinesOutcome pipelines = await deals.ListDealPipelinesAsync(true, ct).ConfigureAwait(false);
                    if (!_sequence.IsCurrent(ticket))
                    {
                        return;
                    }

                    if (pipelines.Status == OpStatus.Ok)
                    {
                        this.Pipelines.Apply(pipelines.Pipelines);
                    }

                    query = this.Pipelines.Resolve(wanted, surface);

                    // A pipeline archived meanwhile: what is held answers another question.
                    if (query != this.Query)
                    {
                        this.Query = query;
                        _rows = [];
                        _closed.Clear();
                        _next = null;
                        this.IsLoaded = false;
                    }
                }

                // None of these needs the answer of another: they are asked for together.
                Task<CustomerTotalsOutcome> totalsRead = customers.GetCustomerTotalsAsync(query.Mine, endOfDay, query.PipelineId, ct);
                Task<CustomerTotalsOutcome>? everyRead = query.PipelineId == Guid.Empty
                    ? null
                    : customers.GetCustomerTotalsAsync(query.Mine, endOfDay, ct: ct);
                Task<CustomerListOutcome> firstRead = customers.ListCustomersAsync(Ask(query, endOfDay), null, ct);
                DealOutcome[] columns = surface == CrmSurface.Board ? [DealOutcome.Won, DealOutcome.Lost] : [];
                Task<ClosedDealListOutcome>[] closedReads =
                [
                    .. columns.Select(o => customers.ListClosedDealsAsync(new ClosedDealQuery(o, query.PipelineId, query.Mine), null, ct)),
                ];
                await Task.WhenAll([totalsRead, everyRead ?? totalsRead, firstRead, .. closedReads]).ConfigureAwait(false);
                if (!_sequence.IsCurrent(ticket))
                {
                    return;
                }

                CustomerTotalsOutcome totals = await totalsRead.ConfigureAwait(false);
                CustomerTotalsOutcome? every = everyRead is null ? null : await everyRead.ConfigureAwait(false);
                CustomerListOutcome first = await firstRead.ConfigureAwait(false);
                if (first.Status != OpStatus.Ok)
                {
                    this.ErrorKey = ScreenErrors.ForStatus(first.Status);
                    return;
                }

                Dictionary<DealOutcome, (List<CustomerSnapshot> Rows, ClosedDealPageKey? Next)> closed = [];
                string? refused = null;
                for (int i = 0; i < columns.Length; i++)
                {
                    ClosedDealListOutcome read = await closedReads[i].ConfigureAwait(false);
                    if (read.Status != OpStatus.Ok)
                    {
                        refused = ScreenErrors.ForStatus(read.Status);
                        continue;
                    }

                    closed[columns[i]] = ([.. read.Customers], read.Next);
                }

                HashSet<Guid> ids = [];
                List<CustomerSnapshot> rows = [.. first.Customers.Where(r => ids.Add(r.ContactId))];
                CustomerPageKey? after = first.Next;

                // Where nothing is shown yet, the first page does not wait for the rest. Rows already shown are only
                // replaced once every page is in, or cards would vanish meanwhile.
                int shown = 0;
                if (!this.IsLoaded && after is not null)
                {
                    await this.Names.ReadAsync(rows.SelectMany(Members).Concat(this.Pipelines.Owners), ct).ConfigureAwait(false);
                    if (!_sequence.IsCurrent(ticket))
                    {
                        return;
                    }

                    shown = rows.Count;
                    Show([.. rows], after);
                    this.RaiseChanged();
                }

                for (int page = 1; page < PagesRead && after is not null && _sequence.IsCurrent(ticket); page++)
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
                }

                await this.Names.ReadAsync(rows.SelectMany(Members).Concat(this.Pipelines.Owners), ct).ConfigureAwait(false);
                if (!_sequence.IsCurrent(ticket))
                {
                    return;
                }

                if (shown == 0)
                {
                    Show(rows, after);
                }
                else
                {
                    // What is shown may have been changed by a push or the member meanwhile, so the rest joins it, one
                    // card a customer.
                    HashSet<Guid> held = [.. _rows.Select(static r => r.ContactId)];
                    _rows = [.. _rows, .. rows.Skip(shown).Where(r => held.Add(r.ContactId))];
                    _next = after;
                }

                void Show(List<CustomerSnapshot> read, CustomerPageKey? next)
                {
                    this.Totals = totals.Status == OpStatus.Ok ? totals : null;
                    _every = every is { Status: OpStatus.Ok } ? every : null;
                    _rows = read;
                    _next = next;
                    _closed.Clear();
                    foreach ((DealOutcome outcome, (List<CustomerSnapshot> Rows, ClosedDealPageKey? Next) held) in closed)
                    {
                        _closed[outcome] = held;
                    }

                    if (refused is not null)
                    {
                        this.ActionErrorKey = refused;
                    }

                    this.IsLoaded = true;
                }
            },
            ct).ConfigureAwait(false);

        // A change arrived while this read was under way.
        if (_changed)
        {
            this.Gathered();
        }
    }

    /// <summary>Reads the present filters again.</summary>
    public Task ReloadAsync(CancellationToken ct = default) => this.LoadAsync(_wanted, this.Surface, ct);

    /// <summary>Reads the next page of a closing column.</summary>
    public async Task LoadMoreClosedAsync(DealOutcome outcome, CancellationToken ct = default)
    {
        ICustomerSocketClient? customers = _customersClient();
        if (customers is null || this.IsLoading
            || !_closed.TryGetValue(outcome, out (List<CustomerSnapshot> Rows, ClosedDealPageKey? Next) held) || held.Next is not { } after)
        {
            return;
        }

        CrmQuery query = this.Query;
        _reopened.Clear();
        await _sequence.RunAsync(
            v => this.IsLoading = v,
            k => this.ActionErrorKey = k,
            async ticket =>
            {
                ClosedDealListOutcome read = await customers.ListClosedDealsAsync(
                    new ClosedDealQuery(outcome, query.PipelineId, query.Mine), after, ct).ConfigureAwait(false);
                if (read.Status != OpStatus.Ok)
                {
                    this.ActionErrorKey = ScreenErrors.ForStatus(read.Status);
                    return;
                }

                if (!_sequence.IsCurrent(ticket) || !_closed.TryGetValue(outcome, out (List<CustomerSnapshot> Rows, ClosedDealPageKey? Next) now))
                {
                    return;
                }

                // One card a deal: a customer may have several closed ones. The column is taken as it is now, and a
                // deal reopened while the page was read stays out.
                HashSet<Guid> ids = [.. now.Rows.Select(static r => r.Deal!.DealId)];
                ids.UnionWith(_reopened);
                _closed[outcome] = ([.. now.Rows, .. read.Customers.Where(r => r.Deal is { } deal && ids.Add(deal.DealId))], read.Next);
            },
            ct).ConfigureAwait(false);

        if (_changed)
        {
            this.Gathered();
        }
    }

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
            || this.Pipelines.FindStage(stageId) is not { IsArchived: false })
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

    /// <summary>Asks for the order value or the reason; nothing is sent and the card stays.</summary>
    public void AskClose(Guid contactId, DealOutcome outcome)
    {
        if (this.CanHandle && !this.IsBusy && this.Find(contactId) is { Deal: { } deal } row)
        {
            this.Closing = new DealCloseDraft(row.DisplayName, deal, outcome);
            this.DialogErrorKey = null;
        }
    }

    /// <summary>Asks for the pipeline and step a card is to move to.</summary>
    public void AskMoveAway(Guid contactId)
    {
        if (this.CanHandle && !this.IsBusy && this.Find(contactId) is { Deal: { } deal } row
            && this.Pipelines.Targets(deal.StageId).Count > 0)
        {
            this.Moving = new DealMoveDraft(row.DisplayName, deal);
            this.DialogErrorKey = null;
        }
    }

    /// <summary>Closes the dialog; nothing is sent.</summary>
    public void CancelDialog()
    {
        this.Closing = null;
        this.Moving = null;
        this.DialogErrorKey = null;
    }

    /// <summary>Closes the deal of the dialog; the card leaves its column once the server says yes.</summary>
    public async Task<bool> ConfirmCloseAsync(CancellationToken ct = default)
    {
        IDealSocketClient? client = _dealsClient();
        if (this.Closing is not { } draft || client is null || this.IsBusy)
        {
            return false;
        }

        DealSnapshot deal = draft.Deal;
        Func<Task<DealWriteOutcome>> send;
        if (draft.Outcome == DealOutcome.Won)
        {
            if (!CrmText.TryReadAmount(draft.AmountInput, out long? amount) || amount is not { } won)
            {
                this.DialogErrorKey = "Crm_Error_Amount";
                this.DialogFieldInError = FormField.Amount;
                return false;
            }

            send = () => client.CloseDealAsWonAsync(deal.DealId, deal.Version, won, ct);
        }
        else
        {
            if (draft.Reason == DealLostReason.None)
            {
                this.DialogErrorKey = "Crm_Error_Reason";
                this.DialogFieldInError = FormField.Reason;
                return false;
            }

            DealLostReason reason = draft.Reason;
            send = () => client.CloseDealAsLostAsync(deal.DealId, deal.Version, reason, ct);
        }

        return await this.WriteDialogAsync(deal, send, static d => d.Deal = null, static status => CrmText.RefusalKey(status), ct)
            .ConfigureAwait(false);
    }

    /// <summary>Moves the deal of the dialog to the chosen pipeline; its card then leaves this one.</summary>
    public async Task<bool> ConfirmMoveAsync(CancellationToken ct = default)
    {
        IDealSocketClient? client = _dealsClient();
        if (this.Moving is not { } draft || client is null || this.IsBusy || this.Pipelines.Choice(draft) is not { } chosen)
        {
            return false;
        }

        DealSnapshot deal = draft.Deal;
        bool moved = await this.WriteDialogAsync(
            deal,
            () => client.MoveDealStageAsync(deal.DealId, deal.Version, chosen.Stage.StageId, ct),
            row =>
            {
                // Under every pipeline the card stays, on its new step.
                row.Deal = this.Query.PipelineId == Guid.Empty ? deal with { StageId = chosen.Stage.StageId } : null;
                row.Gone = this.Query.PipelineId != Guid.Empty;
            },
            CrmText.TargetRefusalKey,
            ct).ConfigureAwait(false);

        // A target that was archived or taken away: the pipelines are read again.
        if (!moved && this.NeedsReload)
        {
            await this.ReloadAsync(ct).ConfigureAwait(false);
        }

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
        _closed.Clear();
        _next = null;
        _every = null;
        this.Pipelines.Clear();
        this.CancelDialog();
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

    private static CustomerListQuery Ask(CrmQuery query, long endOfDay)
        => new(endOfDay, query.Filter, query.StageId, query.Mine, PipelineId: query.PipelineId);

    private static int Of(CustomerTotalsOutcome totals, CustomerListFilter filter)
        => filter switch
        {
            CustomerListFilter.Overdue => totals.Overdue,
            CustomerListFilter.Today => totals.Today,
            CustomerListFilter.WithoutFollowUp => totals.WithoutFollowUp,
            CustomerListFilter.All => totals.All,
            _ => totals.All,
        };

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

    // One write of an open dialog. A stale one keeps the dialog on the present deal, or closes it when that is closed.
    private async Task<bool> WriteDialogAsync(
        DealSnapshot deal,
        Func<Task<DealWriteOutcome>> send,
        Action<WrittenRow> written,
        Func<OpStatus, string> refusal,
        CancellationToken ct)
    {
        DealSnapshot? answered = null;
        OpStatus status = OpStatus.Ok;
        bool done = await _command.RunAsync(
            async () =>
            {
                DealWriteOutcome outcome = await send().ConfigureAwait(false);
                answered = outcome.Deal;
                return status = outcome.Status;
            },
            k => this.DialogErrorKey = k,
            ct,
            refusal,
            this.RaiseChanged).ConfigureAwait(false);
        if (done)
        {
            this.CancelDialog();
            if (this.Find(deal.ContactId) is { Deal: { } held } row && held.DealId == deal.DealId)
            {
                WrittenRow change = new() { Deal = held };
                written(change);
                if (change.Gone)
                {
                    _rows = [.. _rows.Where(r => r.ContactId != row.ContactId)];
                }
                else
                {
                    this.Replace(row with { Deal = change.Deal });
                }
            }
        }
        else if (CrmText.IsStale(status))
        {
            if (answered is { Outcome: DealOutcome.Open })
            {
                if (this.Closing is { } closing)
                {
                    closing.Deal = answered;
                }

                if (this.Moving is { } moving)
                {
                    moving.Deal = answered;
                }
            }
            else
            {
                this.ActionErrorKey = this.DialogErrorKey;
                this.CancelDialog();
            }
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
                // Moved to another pipeline than the one shown: it leaves at once.
                if (this.Query.PipelineId != Guid.Empty && this.Pipelines.FindByStage(deal.StageId) is { } other
                    && other.PipelineId != this.Query.PipelineId)
                {
                    _rows = [.. _rows.Where(r => r.ContactId != deal.ContactId)];
                }
                else if (row.Deal is null || row.Deal.DealId != deal.DealId || deal.Version >= row.Deal.Version)
                {
                    this.Replace(row with { Deal = deal });
                }
            }
            else if (row.Deal?.DealId == deal.DealId)
            {
                this.Replace(row with { Deal = null });
            }
        }

        // Reopened: its closed card goes. A card is never added from a push, which carries no name.
        if (deal.Outcome != DealOutcome.Open)
        {
            _ = _reopened.Remove(deal.DealId);
        }
        else
        {
            _ = _reopened.Add(deal.DealId);
            foreach (DealOutcome outcome in _closed.Keys.ToList())
            {
                (List<CustomerSnapshot> rows, ClosedDealPageKey? next) = _closed[outcome];
                _closed[outcome] = ([.. rows.Where(r => r.Deal?.DealId != deal.DealId)], next);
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

    // The event is only a signal: the pipelines are read again with the rest.
    private void OnStagesChanged(IReadOnlyList<DealStageSnapshot> stages)
    {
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

    private sealed class WrittenRow
    {
        public DealSnapshot? Deal { get; set; }

        public bool Gone { get; set; }
    }
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Customers;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Workspace.Omnichannel;
using Nx.UI.ViewModels.Workspace.Rooms;

namespace Nx.UI.ViewModels.Workspace.Customers;

/// <summary>
/// The customers in care, as the second view of the omnichannel section. It reads and listens only while it is on screen.
/// Every read belongs to one set of filters; an answer to an older set is dropped, and a deal or a task pushed while a
/// read was under way wins over what the read answers. Nothing is stored on the device.
/// </summary>
public sealed partial class CustomerListViewModel : ObservableObject, IDisposable
{
    private static readonly TimeSpan s_totalsGap = TimeSpan.FromSeconds(2);

    private readonly IWorkspaceSession _session;
    private readonly ICustomerCareClient? _client;
    private readonly IUIDispatcher _dispatcher;
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly WorkspaceNavigationViewModel _navigation;
    private readonly CustomerStageCatalog _stages;
    private readonly Func<OmnichannelPermissionSet> _permissions;
    private readonly Func<Guid, ConversationRoomItem?> _room;
    private readonly Func<Guid, Task> _openConversation;
    private readonly Action<Guid, Action<byte[]>> _requestAvatar;
    private readonly Action<string> _late;
    private readonly DeadlineTimer _clock;
    private readonly List<IDisposable> _subscriptions = [];
    private readonly Dictionary<Guid, CustomerRowViewModel> _byContact = [];

    // What was pushed about a customer while the list is open, numbered, so that an older read cannot put it back.
    private readonly Dictionary<Guid, Pushed> _pushed = [];
    private readonly Dictionary<Guid, string> _names = [];

    // Contacts with a write under way, here or on the card: neither lets a second one out.
    private readonly HashSet<Guid> _busy;

    private long _pushSequence;
    private int _generation;
    private int _totalsGeneration;
    private DateTimeOffset _totalsAskedAt = DateTimeOffset.MinValue;
    private CancellationTokenSource? _totalsTimer;
    private CustomerTotals? _totals;
    private CustomerListKey? _next;
    private CustomerListFilter _filter = CustomerListFilter.All;
    private Guid _stageId;
    private bool? _mineChosen;
    private bool _mine;
    private OpStatus? _failure;
    private bool _reading;
    private bool _loadingMore;
    private bool _loaded;
    private bool _open;
    private bool _disposed;
    private DateTimeOffset _boundary = DateTimeOffset.MaxValue;
    private (Guid ContactId, string Name, CustomerTask Task)? _rescheduled;

    // The next task of today that the rows may not hold, and what reads it.
    private DateTimeOffset? _dueElsewhere;
    private DateTimeOffset _dueAskedAt = DateTimeOffset.MinValue;
    private CancellationTokenSource? _dueTimer;
    private int _dueGeneration;
    private (string Name, string Key)? _notice;

    internal CustomerListViewModel(
        IWorkspaceSession session,
        IUIDispatcher dispatcher,
        LocalizationService localization,
        TimeProvider time,
        WorkspaceNavigationViewModel navigation,
        CustomerStageCatalog stages,
        Func<OmnichannelPermissionSet> permissions,
        Func<Guid, ConversationRoomItem?> room,
        Func<Guid, Task> openConversation,
        Action<Guid, Action<byte[]>> requestAvatar,
        Action<string> late,
        HashSet<Guid> busy)
    {
        _busy = busy;
        _session = session;
        _client = session.CustomerCareClient;
        _dispatcher = dispatcher;
        _loc = localization;
        _time = time;
        _navigation = navigation;
        _stages = stages;
        _permissions = permissions;
        _room = room;
        _openConversation = openConversation;
        _requestAvatar = requestAvatar;
        _late = late;
        _clock = new DeadlineTimer(time, dispatcher.Post, this.ArmedBoundary, this.OnClock, TimeSpan.FromHours(1));
        this.TaskForm = new CustomerTaskFormViewModel(session, localization, time, this.RescheduleToAsync, this.IsReplyClosedAt);
        this.Chips =
        [
            new(CustomerListFilter.All),
            new(CustomerListFilter.Overdue),
            new(CustomerListFilter.Today),
            new(CustomerListFilter.WithoutFollowUp),
        ];
        _mine = this.MineByDefault;
        _navigation.PropertyChanged += this.OnNavigationChanged;
        _stages.Changed += this.OnStagesChanged;
        _loc.LocaleChanged += this.OnLocaleChanged;
        this.ShowTexts();
    }

    /// <summary>The form that moves a task to another time.</summary>
    public CustomerTaskFormViewModel TaskForm { get; }

    /// <summary>The rows, in the server's order.</summary>
    public ObservableRangeList<CustomerRowViewModel> Rows { get; } = [];

    /// <summary>The four filters.</summary>
    public IReadOnlyList<CustomerChipViewModel> Chips { get; }

    /// <summary>All steps, then one choice for each step.</summary>
    public ObservableRangeList<CustomerStepOptionViewModel> Steps { get; } = [];

    /// <summary>True when the member may read customer conversations, so that the switch is there.</summary>
    public bool IsAvailable => _client is not null && _permissions().CanRead;

    /// <summary>True when the member chose the customer list; the choice holds until the app closes.</summary>
    [ObservableProperty]
    public partial bool ShowsCustomers { get; private set; }

    /// <summary>True when the customer list stands in place of the conversation list.</summary>
    public bool IsShown => this.ShowsCustomers && this.IsAvailable && _navigation.IsOmnichannelSection;

    /// <summary>True when the switch above the list is there.</summary>
    public bool ShowsSwitch => this.IsAvailable && _navigation.IsOmnichannelSection;

    /// <summary>True when the conversation list is the chosen view.</summary>
    public bool IsConversationsChosen => !this.IsShown;

    /// <summary>The row the member opened last.</summary>
    [ObservableProperty]
    public partial CustomerRowViewModel? SelectedRow { get; set; }

    /// <summary>True when only the member's own customers are listed.</summary>
    public bool IsMineOnly
    {
        get => _mine;
        set
        {
            if (value != _mine)
            {
                _mineChosen = value;
                this.ChangeMine();
            }
        }
    }

    /// <summary>True when a step or a changed "mine" narrows or widens the list.</summary>
    [ObservableProperty]
    public partial bool HasExtraFilter { get; private set; }

    /// <summary>Text of the filter button.</summary>
    [ObservableProperty]
    public partial string FilterText { get; private set; } = string.Empty;

    /// <summary>True while nothing is on screen and a read is under way.</summary>
    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    /// <summary>True when no customer is in care.</summary>
    [ObservableProperty]
    public partial bool IsEmpty { get; private set; }

    /// <summary>True when the filters leave nothing.</summary>
    [ObservableProperty]
    public partial bool IsNothingForFilter { get; private set; }

    /// <summary>True when the server refused the list.</summary>
    [ObservableProperty]
    public partial bool IsRefused { get; private set; }

    /// <summary>True when the last read got no answer; the rows of before stay.</summary>
    [ObservableProperty]
    public partial bool IsOffline { get; private set; }

    /// <summary>One line about the last thing that did not work.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotice))]
    public partial string Notice { get; private set; } = string.Empty;

    /// <summary>True when <see cref="Notice"/> is shown.</summary>
    public bool HasNotice => this.Notice.Length > 0;

    /// <summary>Title of the form that moves a task.</summary>
    [ObservableProperty]
    public partial string RescheduleTitle { get; private set; } = string.Empty;

    /// <summary>Text of the switch's first part.</summary>
    public string ConversationsText => _loc.Get("CustomerTabConversations");

    /// <summary>Text of the switch's second part.</summary>
    public string CustomersText => _loc.Get("CustomerTabCustomers");

    /// <summary>Name of the list for a screen reader.</summary>
    public string ListName => _loc.Get("CustomerViewName");

    /// <summary>Text of the "mine" choice.</summary>
    public string MineText => _loc.Get("CustomerMineOnly");

    /// <summary>Text while loading.</summary>
    public string LoadingText => _loc.Get("CustomerLoading");

    /// <summary>Title with nothing in care.</summary>
    public string EmptyText => _loc.Get("CustomerEmpty");

    /// <summary>How a customer gets on the list.</summary>
    public string EmptyHint => _loc.Get("CustomerEmptyHint");

    /// <summary>Text when the filters leave nothing.</summary>
    public string NothingText => _loc.Get("CustomerNothingForFilter");

    /// <summary>Text when the server refused.</summary>
    public string RefusedText => _loc.Get("CustomerRefused");

    /// <summary>Text without a connection.</summary>
    public string OfflineText => _loc.Get("CustomerOffline");

    /// <summary>Text of the finish action.</summary>
    public string DoneText => _loc.Get("CustomerDone");

    /// <summary>Text of the move action.</summary>
    public string RescheduleText => _loc.Get("CustomerReschedule");

    private bool MineByDefault => _permissions() is { CanHandle: true, CanAssign: false };

    private Guid Me => _session.Account.MemberId;

    /// <summary>Follows the member's rights.</summary>
    internal void OnPermissionsChanged()
    {
        if (!this.IsAvailable)
        {
            // Closed before anything else changes, so that nothing is read without the right.
            this.Forget();
            this.ShowTabs();
        }

        this.OnPropertyChanged(nameof(this.IsAvailable));
        if ((_mineChosen ?? this.MineByDefault) != _mine)
        {
            this.ChangeMine();
        }

        this.ShowTabs();
        this.ShowAll();
        this.ShowFilterButton();
    }

    /// <summary>The connection came back: pushes may have been missed.</summary>
    internal void Reload()
    {
        if (_open)
        {
            _ = this.RefreshAsync(keepTail: true);
        }
    }

    /// <summary>The connection went: the rows stay, and the list says why they may be old.</summary>
    internal void ShowDisconnected()
    {
        if (_open)
        {
            // What is under way will not answer for this connection.
            _generation++;
            _reading = false;
            _loadingMore = false;
            _failure = OpStatus.Unavailable;
            this.ShowState();
        }
    }

    /// <summary>A conversation the member can no longer see takes its row with it.</summary>
    internal void OnConversationGone(Guid conversationId)
    {
        if (_open && this.Rows.FirstOrDefault(r => r.ConversationId == conversationId) is { } row)
        {
            this.Remove(row);
            this.AskTotals();
            this.AfterRowsChanged();
        }
    }

    /// <summary>The customer conversations are withheld, or back.</summary>
    internal void OnAccessChanged(bool withheld)
    {
        if (withheld)
        {
            this.Forget();
        }
        else if (_open)
        {
            _ = this.RefreshAsync(keepTail: false);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _disposed = true;
        _navigation.PropertyChanged -= this.OnNavigationChanged;
        _stages.Changed -= this.OnStagesChanged;
        _loc.LocaleChanged -= this.OnLocaleChanged;
        this.Close();
        _clock.Dispose();
    }

    [RelayCommand]
    private void ShowConversations()
    {
        this.ShowsCustomers = false;
        this.ShowTabs();
    }

    [RelayCommand]
    private void ShowCustomerList()
    {
        this.ShowsCustomers = true;
        this.ShowTabs();
    }

    [RelayCommand]
    private void ChooseChip(CustomerChipViewModel? chip)
    {
        if (chip is not null && chip.Filter != _filter)
        {
            _filter = chip.Filter;
            this.StartOver();
        }
    }

    [RelayCommand]
    private void ChooseStep(CustomerStepOptionViewModel? step)
    {
        if (step is not null && step.StageId != _stageId)
        {
            _stageId = step.StageId;
            this.StartOver();
        }
    }

    [RelayCommand]
    private Task RetryAsync() => _open ? this.RefreshAsync(keepTail: true) : Task.CompletedTask;

    [RelayCommand]
    private void DismissNotice()
    {
        _notice = null;
        this.Notice = string.Empty;
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task LoadMoreAsync()
    {
        // After a failure only a retry asks again, or every layout pass would.
        if (!_open || _reading || _loadingMore || _next is null || _failure is not null)
        {
            return;
        }

        _loadingMore = true;
        int generation = _generation;
        long since = _pushSequence;
        CustomerListPage page = await this.ReadPageAsync(_next).ConfigureAwait(true);
        if (generation != _generation)
        {
            return;
        }

        _loadingMore = false;
        if (page.Status != OpStatus.Ok)
        {
            _failure = page.Status;
            this.ShowState();
            return;
        }

        _next = page.Next;
        foreach (CustomerListEntry entry in page.Customers)
        {
            bool held = _byContact.ContainsKey(entry.Key.ContactId);
            CustomerRowViewModel row = this.Take(entry, since);
            if (!this.Fits(row))
            {
                if (held)
                {
                    this.Remove(row);
                }

                _ = _byContact.Remove(row.ContactId);
            }
            else if (!held)
            {
                this.Rows.Add(row);
            }
        }

        this.AfterRowsChanged();
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task OpenAsync(CustomerRowViewModel? row)
    {
        if (row is null)
        {
            return;
        }

        this.SelectedRow = row;
        this.DismissNotice();
        if (row.ConversationId == Guid.Empty)
        {
            this.Tell(row.Name, "CustomerNoConversation");
        }
        else
        {
            await _openConversation(row.ConversationId).ConfigureAwait(true);
        }
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task FinishAsync(CustomerRowViewModel? row)
    {
        if (row?.NextTask is not { } task || !_permissions().CanHandle || !this.TryBegin(row.ContactId, row.Name))
        {
            return;
        }

        long since = _pushSequence;
        CustomerTaskWrite answer = await SaveCall
            .RunAsync(() => _client!.FinishTaskAsync(task), new CustomerTaskWrite(OpStatus.Unavailable, null))
            .ConfigureAwait(true);
        _ = _busy.Remove(row.ContactId);
        this.Settle(row.ContactId, row.Name, answer, since);
    }

    [RelayCommand]
    private void Reschedule(CustomerRowViewModel? row)
    {
        if (row?.NextTask is not { } task || !_permissions().CanHandle)
        {
            return;
        }

        _rescheduled = (row.ContactId, row.Name, task);
        this.RescheduleTitle = _loc.Format("CustomerRescheduleTitleFormat", row.Name);
        this.TaskForm.Close();
        this.TaskForm.Open(canChooseMember: false, preset: task.DueAtUtc > _time.GetUtcNow() ? task.DueAtUtc : null);

        // Only the time changes: the kind, the note and the member of the task go along.
        this.TaskForm.Note = task.Note;
        this.TaskForm.ChooseKindCommand.Execute(this.TaskForm.Kinds.FirstOrDefault(k => k.Value.Equals(task.Kind)));
        this.TaskForm.ChooseMemberCommand.Execute(
            task.MemberId == Guid.Empty || task.MemberId == this.Me
                ? null
                : new ConversationMemberItem { MemberId = task.MemberId, DisplayName = _names.GetValueOrDefault(task.MemberId, string.Empty) });
    }

    private async Task RescheduleToAsync(CustomerTaskDraft draft)
    {
        // The row may have left the list since the form opened; the task is still the one to move.
        if (_rescheduled is not { } held || !this.TryBegin(held.ContactId, held.Name))
        {
            return;
        }

        long since = _pushSequence;
        CustomerTaskWrite answer = await SaveCall
            .RunAsync(() => _client!.SetTaskAsync(held.Task.ConversationId, draft), new CustomerTaskWrite(OpStatus.Unavailable, null))
            .ConfigureAwait(true);
        _ = _busy.Remove(held.ContactId);

        // A refused time stays in the form; a form moved to another customer meanwhile is left alone.
        if (answer.Status == OpStatus.Ok && _rescheduled?.ContactId == held.ContactId)
        {
            _rescheduled = null;
            this.TaskForm.Close();
        }

        this.Settle(held.ContactId, held.Name, answer, since);
    }

    private bool TryBegin(Guid contactId, string name)
    {
        if (!_busy.Add(contactId))
        {
            this.Tell(name, "CareBusy");
            return false;
        }

        this.DismissNotice();
        return true;
    }

    // What became of a write: the row takes the server's task, or the refusal is said and the task is read again.
    private void Settle(Guid contactId, string name, CustomerTaskWrite answer, long since)
    {
        if (_disposed)
        {
            return;
        }

        if (answer.Status != OpStatus.Ok)
        {
            this.Tell(name, answer.Status switch
            {
                OpStatus.Stale or OpStatus.Conflict => "CareStale",
                OpStatus.Forbidden => "CareForbidden",
                OpStatus.Ok or OpStatus.Unauthorized or OpStatus.NotFound or OpStatus.Invalid or OpStatus.RateLimited
                    or OpStatus.Unavailable or OpStatus.Fault or _ => "CareWriteFailed",
            });
            _ = this.ReadTaskAsync(contactId);
            return;
        }

        // A push that came after the write was sent is newer than its answer.
        if (_open && !(_pushed.TryGetValue(contactId, out Pushed? pushed) && pushed.TaskSequence > since))
        {
            this.TakeTask(contactId, answer.Open);
        }
    }

    private async Task ReadTaskAsync(Guid contactId)
    {
        if (!_open)
        {
            return;
        }

        int generation = _generation;
        long since = _pushSequence;
        CustomerTasks tasks = await SaveCall
            .RunAsync(() => _client!.LoadTasksAsync(contactId), new CustomerTasks(OpStatus.Unavailable, null, []))
            .ConfigureAwait(true);
        if (generation == _generation && tasks.Status == OpStatus.Ok
            && !(_pushed.TryGetValue(contactId, out Pushed? pushed) && pushed.TaskSequence > since))
        {
            this.TakeTask(contactId, tasks.Open);
        }
    }

    // The newest task of a customer, remembered against reads under way, and shown on its row.
    private void TakeTask(Guid contactId, CustomerTask? task)
    {
        Pushed pushed = this.PushedOf(contactId);
        pushed.Task = task;
        pushed.TaskSequence = ++_pushSequence;
        if (_byContact.TryGetValue(contactId, out CustomerRowViewModel? row))
        {
            row.NextTask = task;
            this.Refit(row);
        }

        this.AskTotals();
        this.AfterRowsChanged();
    }

    private void OnTaskPush(Guid contactId, CustomerTask? task)
    {
        if (!_open)
        {
            return;
        }

        this.CloseStaleForm(contactId, task);
        if (task is not null && task.DueAtUtc > _time.GetUtcNow() && !(_dueElsewhere <= task.DueAtUtc))
        {
            _dueElsewhere = task.DueAtUtc;
        }

        this.TakeTask(contactId, task);
    }

    // A colleague finished or moved the task under the form: saving it would bring the old one back.
    private void CloseStaleForm(Guid contactId, CustomerTask? task)
    {
        if (_rescheduled is { } held && held.ContactId == contactId && !_busy.Contains(contactId) && this.TaskForm.IsOpen
            && (task is null || task.TaskId != held.Task.TaskId || task.Version != held.Task.Version))
        {
            _rescheduled = null;
            this.TaskForm.Close();
            this.Tell(held.Name, "CareStale");
        }
    }

    private void OnDealPush(CustomerDeal deal)
    {
        if (!_open)
        {
            return;
        }

        Pushed pushed = this.PushedOf(deal.ContactId);
        if (pushed.Deal?.DealId != deal.DealId || deal.Version >= pushed.Deal.Version)
        {
            pushed.Deal = deal;
            pushed.DealSequence = ++_pushSequence;
        }

        if (_byContact.TryGetValue(deal.ContactId, out CustomerRowViewModel? row))
        {
            row.ApplyDeal(deal);
            this.Refit(row);
        }

        this.AskTotals();
        this.AfterRowsChanged();
    }

    private Pushed PushedOf(Guid contactId)
    {
        if (!_pushed.TryGetValue(contactId, out Pushed? pushed))
        {
            _pushed[contactId] = pushed = new Pushed();
        }

        return pushed;
    }

    private void OnNavigationChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(WorkspaceNavigationViewModel.ActiveSection))
        {
            this.ShowTabs();
        }
        else if (e.PropertyName == nameof(WorkspaceNavigationViewModel.IsInView) && _navigation.IsInView)
        {
            // A computer that slept or a phone in the background may have missed its clock.
            this.OnClock();
        }
    }

    private void ShowTabs()
    {
        this.OnPropertyChanged(nameof(this.IsShown));
        this.OnPropertyChanged(nameof(this.ShowsSwitch));
        this.OnPropertyChanged(nameof(this.IsConversationsChosen));
        if (_disposed || this.IsShown == _open)
        {
            return;
        }

        if (this.IsShown)
        {
            this.OpenView();
        }
        else
        {
            this.Close();
        }
    }

    private void OpenView()
    {
        _open = true;
        _subscriptions.Add(_client!.SubscribeDealChanged(deal => _dispatcher.Post(() => this.OnDealPush(deal))));
        _subscriptions.Add(_client.SubscribeTaskChanged((contact, task) => _dispatcher.Post(() => this.OnTaskPush(contact, task))));
        _stages.EnsureLoaded();
        _ = this.RefreshAsync(keepTail: false);
    }

    // Ends the subscriptions and the timers; the rows stay for when the view opens again.
    private void Close()
    {
        _open = false;
        _generation++;
        _totalsGeneration++;
        _reading = false;
        _loadingMore = false;
        foreach (IDisposable subscription in _subscriptions)
        {
            subscription.Dispose();
        }

        _subscriptions.Clear();
        _pushed.Clear();
        this.StopTotalsTimer();
        this.ForgetNextDue();
        _boundary = DateTimeOffset.MaxValue;
        _clock.Rearm();
        _rescheduled = null;
        this.TaskForm.Close();
    }

    private void Forget()
    {
        _generation++;
        _totalsGeneration++;
        _reading = false;
        _loadingMore = false;
        _loaded = false;
        _failure = null;
        _next = null;
        _totals = null;
        this.ForgetNextDue();
        this.SelectedRow = null;
        this.Rows.Clear();
        _byContact.Clear();
        _pushed.Clear();
        _rescheduled = null;
        this.TaskForm.Close();
        this.DismissNotice();
        this.ShowChips();
        this.ShowState();
    }

    private void ChangeMine()
    {
        _mine = _mineChosen ?? this.MineByDefault;
        _totals = null;
        this.ForgetNextDue();
        this.OnPropertyChanged(nameof(this.IsMineOnly));
        this.StartOver();
    }

    // Other filters: the rows of the old ones go at once, and their answers never land.
    private void StartOver()
    {
        _generation++;
        _reading = false;
        _loadingMore = false;
        _loaded = false;
        _failure = null;
        _next = null;
        this.SelectedRow = null;
        this.Rows.Clear();
        _byContact.Clear();
        _rescheduled = null;
        this.TaskForm.Close();
        this.ShowChips();
        this.ShowFilterButton();
        this.ShowState();
        if (_open)
        {
            _ = this.RefreshAsync(keepTail: false);
        }
    }

    private CustomerListRequest Request()
        => new(CustomerListText.NextMidnight(_time).AddMilliseconds(-1), _filter, _stageId, _mine);

    private Task<CustomerListPage> ReadPageAsync(CustomerListKey? after)
    {
        CustomerListRequest request = this.Request();
        return SaveCall.RunAsync(
            () => _client!.LoadCustomersAsync(request, after),
            new CustomerListPage(OpStatus.Unavailable, [], null));
    }

    // Reads the first page and the totals. With keepTail the rows below that page stay, so the list does not jump.
    private async Task RefreshAsync(bool keepTail)
    {
        int generation = ++_generation;
        long since = _pushSequence;
        _reading = true;
        _loadingMore = false;
        this.ShowState();
        this.StopTotalsTimer();
        _ = this.ReadTotalsAsync();
        CustomerListPage page = await this.ReadPageAsync(after: null).ConfigureAwait(true);
        if (generation != _generation)
        {
            return;
        }

        _reading = false;
        if (page.Status != OpStatus.Ok)
        {
            _failure = page.Status;
            this.ShowState();
            return;
        }

        _failure = null;
        _loaded = true;
        this.Land(page, since, keepTail);
    }

    private void Land(CustomerListPage page, long since, bool keepTail)
    {
        List<CustomerRowViewModel> target = [.. page.Customers.Select(entry => this.Take(entry, since))];
        List<CustomerRowViewModel> tail = [];
        if (keepTail && page.Next is not null && page.Customers.Count > 0)
        {
            CustomerListKey last = page.Customers[^1].Key;
            HashSet<CustomerRowViewModel> listed = [.. target];
            tail.AddRange(this.Rows.Where(r => !listed.Contains(r) && Compare(r.Key, last) > 0));
        }

        _next = tail.Count > 0 ? _next : page.Next;
        target.AddRange(tail);
        _ = target.RemoveAll(row => !(tail.Contains(row) || this.Fits(row) || !this.WasPushedSince(row.ContactId, since)));
        _byContact.Clear();
        foreach (CustomerRowViewModel row in target)
        {
            _byContact[row.ContactId] = row;
        }

        // A list control drops its selection when a row moves, and writes that back.
        CustomerRowViewModel? selected = this.SelectedRow;
        this.Rows.SynchronizeTo(target);
        if (selected is not null)
        {
            this.SelectedRow = _byContact.ContainsKey(selected.ContactId) ? selected : null;
        }

        // Without a push, after a reconnect, only this read says that the task under the form changed.
        foreach (CustomerListEntry entry in page.Customers)
        {
            if (_byContact.TryGetValue(entry.Key.ContactId, out CustomerRowViewModel? row))
            {
                this.CloseStaleForm(row.ContactId, row.NextTask);
            }
        }

        this.AfterRowsChanged();
        this.AskNextDue();
    }

    private bool WasPushedSince(Guid contactId, long since)
        => _pushed.TryGetValue(contactId, out Pushed? pushed) && (pushed.DealSequence > since || pushed.TaskSequence > since);

    // The server's order: those with a task first, then by time, then by contact.
    private static int Compare(CustomerListKey a, CustomerListKey b)
    {
        int order = b.HasTask.CompareTo(a.HasTask);
        order = order != 0 ? order : a.AtUnixMs.CompareTo(b.AtUnixMs);
        return order != 0 ? order : a.ContactId.CompareTo(b.ContactId);
    }

    // The row of a listed customer, the same object as before, with what was pushed since the read was sent.
    private CustomerRowViewModel Take(CustomerListEntry entry, long since)
    {
        string badge = ChannelPresentationTable.For(entry.ConversationId == Guid.Empty ? null : entry.Channel).BadgeText;
        if (_byContact.TryGetValue(entry.Key.ContactId, out CustomerRowViewModel? row))
        {
            row.Take(entry);
            row.ChannelBadgeText = badge;
        }
        else
        {
            row = new CustomerRowViewModel(entry, badge);
            _byContact[row.ContactId] = row;
        }

        row.ListedForMyTask = !row.IsAssignedTo(this.Me) && entry.Task?.MemberId == this.Me;
        if (_pushed.TryGetValue(row.ContactId, out Pushed? pushed))
        {
            if (pushed.DealSequence > since && pushed.Deal is { } deal)
            {
                row.ApplyDeal(deal);
            }

            if (pushed.TaskSequence > since)
            {
                row.NextTask = pushed.Task;
            }
        }

        this.Show(row);
        if (_room(row.ConversationId) is { AvatarObjectId: var picture } && picture != Guid.Empty)
        {
            CustomerRowViewModel shown = row;
            _requestAvatar(picture, bytes => shown.AvatarBytes = bytes);
        }

        return row;
    }

    private bool Fits(CustomerRowViewModel row)
    {
        CustomerTask? task = row.NextTask;
        DateTimeOffset now = _time.GetUtcNow();
        bool inCare = row.Deal is not null || task is not null;
        bool step = _stageId == Guid.Empty || row.Deal?.StageId == _stageId;
        // A customer may be the member's own through a conversation the list does not name: only the task can end it.
        bool mine = !_mine || !row.ListedForMyTask || task?.MemberId == this.Me;
        bool filter = _filter switch
        {
            CustomerListFilter.Overdue => task is not null && task.DueAtUtc <= now,
            CustomerListFilter.Today => task is not null && task.DueAtUtc > now && task.DueAtUtc < CustomerListText.NextMidnight(_time),
            CustomerListFilter.WithoutFollowUp => task is null,
            CustomerListFilter.All or _ => true,
        };
        return inCare && step && mine && filter;
    }

    private void Refit(CustomerRowViewModel row)
    {
        if (this.Fits(row))
        {
            this.Show(row);
        }
        else
        {
            this.Remove(row);
        }
    }

    private void Remove(CustomerRowViewModel row)
    {
        if (ReferenceEquals(this.SelectedRow, row))
        {
            this.SelectedRow = null;
        }

        _ = this.Rows.Remove(row);
        _ = _byContact.Remove(row.ContactId);
    }

    private void AfterRowsChanged()
    {
        this.ShowState();
        this.ArmClock();
        this.AskNames();

        // Rows that left can leave too few to scroll, and then nothing else would ask for more.
        if (this.Rows.Count < 20 && _next is not null)
        {
            _ = this.LoadMoreAsync();
        }
    }

    private void Show(CustomerRowViewModel row)
    {
        CustomerDeal? deal = row.Deal;
        CustomerDealStage? stage = deal is null ? null : _stages.Find(deal.StageId);
        row.HasStep = stage is not null;
        row.StepName = stage?.Name ?? string.Empty;
        row.StepColorArgb = stage?.ColorArgb ?? 0;

        CustomerTask? task = row.NextTask;
        row.IsOverdue = task is not null && task.DueAtUtc <= _time.GetUtcNow();
        row.TaskText = task is null
            ? _loc.Get("CustomerNoTask")
            : CustomerCareText.Kind(task.Kind, _loc) + " · " + CustomerListText.Due(task.DueAtUtc, _time, _loc);
        row.HasActions = task is not null && _permissions().CanHandle;

        Guid other = row.IsAssignedTo(this.Me) || row.AssigneeIds.Count == 0 ? Guid.Empty : row.AssigneeIds[0];
        string name = _names.GetValueOrDefault(other, string.Empty);
        row.HasAssignee = name.Length > 0;
        row.AssigneeInitials = row.HasAssignee ? VietnameseTextFolder.ExtractInitials(name) : string.Empty;
        row.AssigneeColorIndex = AvatarPalette.FromId(other);

        string channelKey = ChannelPresentationTable.For(row.ConversationId == Guid.Empty ? null : row.Channel).NameKey;
        row.AccessibleName = string.Join(", ", new[]
        {
            row.Name,
            channelKey.Length == 0 ? string.Empty : _loc.Get(channelKey),
            row.StepName,
            row.TaskText,
            row.HasAssignee ? _loc.Format("CustomerAssignedFormat", name) : string.Empty,
        }.Where(static t => t.Length > 0));
    }

    private void ShowAll()
    {
        foreach (CustomerRowViewModel row in this.Rows)
        {
            this.Show(row);
        }
    }

    private void AskNames()
    {
        List<Guid> unknown = [.. this.Rows.SelectMany(static r => r.AssigneeIds)
            .Where(id => id != this.Me && !_names.ContainsKey(id))
            .Distinct()];
        if (unknown.Count == 0 || !_open)
        {
            return;
        }

        // Asked once: a member the directory does not know stays without a badge.
        foreach (Guid id in unknown)
        {
            _names[id] = string.Empty;
        }

        _ = this.ReadNamesAsync(unknown);
    }

    private async Task ReadNamesAsync(IReadOnlyList<Guid> memberIds)
    {
        IReadOnlyDictionary<Guid, string>? names = await SaveCall
            .RunAsync<IReadOnlyDictionary<Guid, string>?>(async () => await _client!.LoadMemberNamesAsync(memberIds).ConfigureAwait(true), null)
            .ConfigureAwait(true);
        foreach (Guid id in memberIds)
        {
            if (names is null)
            {
                // No answer: the next change of the rows asks again.
                _ = _names.Remove(id);
            }
            else
            {
                _names[id] = names.GetValueOrDefault(id, string.Empty);
            }
        }

        if (!_disposed)
        {
            this.ShowAll();
        }
    }

    private async Task ReadTotalsAsync()
    {
        _totalsAskedAt = _time.GetUtcNow();
        int generation = ++_totalsGeneration;
        bool mine = _mine;
        DateTimeOffset endOfDay = this.Request().EndOfDayUtc;
        CustomerTotals totals = await SaveCall
            .RunAsync(() => _client!.LoadCustomerTotalsAsync(mine, endOfDay), new CustomerTotals(OpStatus.Unavailable, 0, 0, 0, 0, []))
            .ConfigureAwait(true);
        if (generation == _totalsGeneration && mine == _mine && totals.Status == OpStatus.Ok)
        {
            _totals = totals;
            this.ShowChips();
            this.ShowSteps();
            this.ShowState();
        }
    }

    // New totals at most once in two seconds: what is pushed within that time is answered by one read after it.
    private void AskTotals()
    {
        if (!_open || _totalsTimer is not null)
        {
            return;
        }

        TimeSpan wait = _totalsAskedAt + s_totalsGap - _time.GetUtcNow();
        if (wait <= TimeSpan.Zero)
        {
            _ = this.ReadTotalsAsync();
            return;
        }

        _totalsTimer = new CancellationTokenSource();
        _ = this.ReadTotalsAfterAsync(wait, _totalsTimer.Token);
    }

    private async Task ReadTotalsAfterAsync(TimeSpan wait, CancellationToken token)
    {
        try
        {
            await Task.Delay(wait, _time, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        _dispatcher.Post(() =>
        {
            if (!token.IsCancellationRequested)
            {
                this.StopTotalsTimer();
                _ = this.ReadTotalsAsync();
                this.AskNextDue();
            }
        });
    }

    private void StopTotalsTimer()
    {
        _totalsTimer?.Cancel();
        _totalsTimer?.Dispose();
        _totalsTimer = null;
    }

    // The rows say when the next task of today passes only when they are ordered by time and hold one, or hold everybody.
    private bool RowsGiveNextDue()
        => _stageId == Guid.Empty && _filter is CustomerListFilter.All or CustomerListFilter.Today
            && (_next is null || this.Rows.Any(r => r.NextTask is { } task && task.DueAtUtc > _time.GetUtcNow()));

    // Otherwise the first customer of today is read, at most once in two seconds like the totals.
    private void AskNextDue()
    {
        if (!_open || _dueTimer is not null || this.RowsGiveNextDue())
        {
            return;
        }

        TimeSpan wait = _dueAskedAt + s_totalsGap - _time.GetUtcNow();
        if (wait <= TimeSpan.Zero)
        {
            _ = this.ReadNextDueAsync();
            return;
        }

        _dueTimer = new CancellationTokenSource();
        _ = this.ReadNextDueAfterAsync(wait, _dueTimer.Token);
    }

    private async Task ReadNextDueAfterAsync(TimeSpan wait, CancellationToken token)
    {
        try
        {
            await Task.Delay(wait, _time, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        _dispatcher.Post(() =>
        {
            if (!token.IsCancellationRequested)
            {
                _dueTimer?.Dispose();
                _dueTimer = null;
                _ = this.ReadNextDueAsync();
            }
        });
    }

    private async Task ReadNextDueAsync()
    {
        _dueAskedAt = _time.GetUtcNow();
        int generation = ++_dueGeneration;
        CustomerListRequest request = this.Request() with { Filter = CustomerListFilter.Today, StageId = Guid.Empty };
        CustomerListPage page = await SaveCall
            .RunAsync(() => _client!.LoadCustomersAsync(request, null), new CustomerListPage(OpStatus.Unavailable, [], null))
            .ConfigureAwait(true);
        if (generation == _dueGeneration && page.Status == OpStatus.Ok)
        {
            _dueElsewhere = page.Customers.Count > 0 ? page.Customers[0].Task?.DueAtUtc : null;
            this.ArmClock();
        }
    }

    private void ForgetNextDue()
    {
        _dueGeneration++;
        _dueElsewhere = null;
        _dueTimer?.Cancel();
        _dueTimer?.Dispose();
        _dueTimer = null;
    }

    private DateTimeOffset? ArmedBoundary() => _open && _boundary != DateTimeOffset.MaxValue ? _boundary : null;

    // The next moment that changes what the list says: a task passing its time, or midnight.
    private void ArmClock()
    {
        if (!_open)
        {
            return;
        }

        // A moment that passed and was not acted on yet stays: moving on would lose what it changes.
        DateTimeOffset now = _time.GetUtcNow();
        if (_boundary <= now)
        {
            _clock.Rearm();
            return;
        }

        DateTimeOffset next = CustomerListText.NextMidnight(_time);
        foreach (CustomerRowViewModel row in this.Rows)
        {
            if (row.NextTask is { } task && task.DueAtUtc > now && task.DueAtUtc < next)
            {
                next = task.DueAtUtc;
            }
        }

        if (_dueElsewhere is { } elsewhere && elsewhere > now && elsewhere < next)
        {
            next = elsewhere;
        }

        _boundary = next;
        _clock.Rearm();
    }

    // The timer also ticks in between, so that a sleeping computer is not missed: only a passed moment reads again.
    private void OnClock()
    {
        if (!_open || _time.GetUtcNow() < _boundary)
        {
            return;
        }

        _boundary = DateTimeOffset.MaxValue;
        foreach (CustomerRowViewModel row in this.Rows.ToArray())
        {
            this.Refit(row);
        }

        this.ArmClock();
        _ = this.RefreshAsync(keepTail: true);
    }

    private void OnStagesChanged()
    {
        if (_disposed)
        {
            return;
        }

        if (_stageId != Guid.Empty && _stages.Find(_stageId) is not { IsArchived: false })
        {
            _stageId = Guid.Empty;
            this.StartOver();
        }
        else if (_open && this.Rows.Any(r => r.Deal is { } deal && _stages.Find(deal.StageId) is { IsArchived: true }))
        {
            // Archiving a step moves its open deals, and no push says so for each of them.
            _ = this.RefreshAsync(keepTail: true);
        }

        this.ShowAll();
        this.ShowSteps();
        this.ShowFilterButton();
    }

    private void OnLocaleChanged()
    {
        this.ShowTexts();
        this.ShowAll();
        if (_notice is { } notice)
        {
            this.Notice = _loc.Format("CustomerNoticeFormat", notice.Name, _loc.Get(notice.Key));
        }

        if (_rescheduled is { } held)
        {
            this.RescheduleTitle = _loc.Format("CustomerRescheduleTitleFormat", held.Name);
            this.TaskForm.Refill();
        }

        this.OnPropertyChanged(string.Empty);
    }

    private void ShowTexts()
    {
        this.ShowChips();
        this.ShowSteps();
        this.ShowFilterButton();
    }

    private void ShowChips()
    {
        foreach (CustomerChipViewModel chip in this.Chips)
        {
            (string key, int? count) = chip.Filter switch
            {
                CustomerListFilter.Overdue => ("CustomerChipOverdue", _totals?.Overdue),
                CustomerListFilter.Today => ("CustomerChipToday", _totals?.Today),
                CustomerListFilter.WithoutFollowUp => ("CustomerChipNoTask", _totals?.WithoutTask),
                CustomerListFilter.All or _ => ("CustomerChipAll", _totals?.All),
            };
            string text = _loc.Get(key);
            chip.IsSelected = chip.Filter == _filter;
            chip.Label = text;
            chip.CountText = count is { } n ? n.ToString(CultureInfo.CurrentCulture) : string.Empty;
            chip.AccessibleName = count is { } c ? _loc.Format("CustomerChipNameFormat", text, c) : text;
        }
    }

    // The one place the list writes money: the sums of the step menu. A row shows no amount.
    private string Money(long amount) => _loc.Format("CustomerAmountFormat", CustomerCareText.Amount(amount));

    private void ShowSteps()
    {
        List<CustomerStepOptionViewModel> steps = [new(Guid.Empty, _loc.Get("CustomerAllSteps"), 0, _stageId == Guid.Empty)];
        foreach (CustomerDealStage stage in _stages.Active)
        {
            CustomerStageTotal? total = _totals?.Stages.FirstOrDefault(s => s.StageId == stage.StageId);
            // A sum of nothing is not written.
            string text = _totals is null
                ? stage.Name
                : total is { Amount: > 0 }
                    ? _loc.Format("CustomerStepTotalFormat", stage.Name, total.OpenDeals, this.Money(total.Amount))
                    : _loc.Format("CustomerStepCountFormat", stage.Name, total?.OpenDeals ?? 0);
            steps.Add(new(stage.StageId, text, stage.ColorArgb, stage.StageId == _stageId));
        }

        this.Steps.ReplaceAll(steps);
    }

    private void ShowFilterButton()
    {
        List<string> parts = [];
        if (_stageId != Guid.Empty)
        {
            parts.Add(_stages.Find(_stageId)?.Name ?? string.Empty);
        }

        if (_mine != this.MineByDefault)
        {
            parts.Add(_loc.Get(_mine ? "CustomerMineOnly" : "CustomerEveryone"));
        }

        this.HasExtraFilter = parts.Count > 0;
        this.FilterText = parts.Count > 0 ? string.Join(" · ", parts) : _loc.Get("CustomerFilterButton");
    }

    private void ShowState()
    {
        bool none = this.Rows.Count == 0;
        bool failed = _failure is not null;
        this.IsRefused = _failure == OpStatus.Forbidden;
        this.IsOffline = failed && !this.IsRefused;
        this.IsLoading = none && !failed && (_reading || _loadingMore || !_loaded);
        bool empty = none && !failed && !_reading && !_loadingMore && _loaded;
        bool narrowed = _filter != CustomerListFilter.All || _stageId != Guid.Empty || _mine != this.MineByDefault;
        this.IsNothingForFilter = empty && narrowed;
        this.IsEmpty = empty && !narrowed;
    }

    // Said on the list while it is on screen, and in the workspace's notice once it is not.
    private void Tell(string name, string key)
    {
        // Without the right to read, not even the name of a customer is said.
        if (!this.IsAvailable)
        {
            return;
        }

        if (_open)
        {
            _notice = (name, key);
            this.Notice = _loc.Format("CustomerNoticeFormat", name, _loc.Get(key));
        }
        else
        {
            _late(_loc.Format("CustomerNoticeFormat", name, _loc.Get(key)));
        }
    }

    private bool IsReplyClosedAt(DateTimeOffset instant)
        => _rescheduled is { } held && (_room(held.Task.ConversationId)?.IsReplyWindowClosed(instant) ?? false);

    private sealed class Pushed
    {
        public CustomerDeal? Deal { get; set; }

        public long DealSequence { get; set; }

        public CustomerTask? Task { get; set; }

        public long TaskSequence { get; set; }
    }
}

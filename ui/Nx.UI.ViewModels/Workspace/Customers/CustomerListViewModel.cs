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
using Nx.Contracts.Omnichannel.Deals;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Common;
using Nx.UI.ViewModels.Workspace.Omnichannel;
using Nx.UI.ViewModels.Workspace.Rooms;

namespace Nx.UI.ViewModels.Workspace.Customers;

/// <summary>
/// The customers in care, as a board of the steps or as a list. It reads and listens only while the customers section is
/// on screen. Every read belongs to one set of filters; an answer to an older set is dropped, and a deal or a task pushed
/// while a read was under way wins over what the read answers. Nothing about a customer is stored on the device.
///
/// The rows stand in buckets: the list is one, and the board has one for each step. Each pages by itself; everything
/// else, the pushes, the clock and the writes, is the same for both.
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
    private readonly Action<Guid, Action<byte[]>> _requestAvatar;
    private readonly Action<string> _late;
    private readonly DeadlineTimer _clock;
    private readonly List<IDisposable> _subscriptions = [];
    private readonly Dictionary<Guid, CustomerRowViewModel> _byContact = [];
    private readonly CustomerColumnViewModel _list;

    // The board waits for the pipelines: there is no column yet to wait in.
    private readonly LoadingPlaceholder _columnsWait;

    // A deal moved on screen whose write has not been answered.
    private readonly Dictionary<Guid, CustomerDeal> _moving = [];

    // What was pushed about a customer while the list is open, numbered, so that an older read cannot put it back.
    private readonly Dictionary<Guid, Pushed> _pushed = [];
    private readonly Dictionary<Guid, string> _names = [];

    // By conversation, what of a pushed one the totals can depend on: a contact may have two with different assignees.
    private readonly Dictionary<Guid, (Guid ContactId, IReadOnlyList<Guid> Assignees, Guid StageId)> _heard = [];

    // Contacts with a write under way, here or on the card: neither lets a second one out.
    private readonly HashSet<Guid> _busy;

    private long _pushSequence;
    private int _generation;
    private int _totalsGeneration;
    private DateTimeOffset _totalsAskedAt = DateTimeOffset.MinValue;
    private CancellationTokenSource? _totalsTimer;
    private CustomerTotals? _totals;

    // The totals of every pipeline; the same as _totals while the view shows them all.
    private CustomerTotals? _everyPipeline;

    // The pipeline the rows on screen were asked for.
    private Guid _scope;

    // Columns that may have got a customer from a push, read with the next totals.
    private readonly HashSet<CustomerColumnViewModel> _stale = [];
    private CustomerListFilter _filter = CustomerListFilter.All;
    private Guid _stageId;
    private bool? _mineChosen;
    private bool _mine;
    private bool? _boardChosen;
    private bool _book;
    private bool _open;
    private bool _disposed;
    private DateTimeOffset _boundary = DateTimeOffset.MaxValue;
    private (Guid ContactId, string Name, CustomerTask Task)? _rescheduled;

    // The next task of today that the rows may not hold, and what reads it.
    private DateTimeOffset? _dueElsewhere;
    private DateTimeOffset _dueAskedAt = DateTimeOffset.MinValue;
    private CancellationTokenSource? _dueTimer;
    private int _dueGeneration;
    private int _namesGeneration;
    private bool _readAfterLock;
    private bool _withheld;
    private (string Name, string Key, string Argument)? _notice;

    internal CustomerListViewModel(
        IWorkspaceSession session,
        IUIDispatcher dispatcher,
        LocalizationService localization,
        TimeProvider time,
        WorkspaceNavigationViewModel navigation,
        CustomerStageCatalog stages,
        Func<OmnichannelPermissionSet> permissions,
        Func<Guid, ConversationRoomItem?> room,
        CustomerRecordViewModel record,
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
        this.Record = record;
        _requestAvatar = requestAvatar;
        _late = late;
        _clock = new DeadlineTimer(time, dispatcher.Post, this.ArmedBoundary, this.OnClock, TimeSpan.FromHours(1));
        _list = new(Guid.Empty, time, dispatcher.Post);
        _list.Screen.Changed += this.ShowState;
        _columnsWait = new LoadingPlaceholder(time, dispatcher.Post);
        _columnsWait.PropertyChanged += (_, _) => this.ShowState();
        this.TaskForm = new CustomerTaskFormViewModel(session, localization, time, this.RescheduleToAsync, this.IsReplyClosedAt);
        this.Chips =
        [
            new(CustomerListFilter.All),
            new(CustomerListFilter.Overdue),
            new(CustomerListFilter.Today),
            new(CustomerListFilter.WithoutFollowUp),
        ];
        _mine = this.MineByDefault;
        this.Chooser = new CustomerPipelineChooserViewModel(stages, localization);
        this.Closed = new CustomerClosedDealsViewModel(
            _client, localization, time, () => (_scope, _mine), room, requestAvatar, dispatcher.Post, this.OnClosedRead);
        this.Closing = new CustomerCloseDealViewModel(
            session,
            localization,
            time,
            () => _permissions().CanAssign,
            busy,
            this.OnOwnDeal,
            this.OnOwnTask,
            this.Tell,
            (conversationId, instant) => _room(conversationId)?.IsReplyWindowClosed(instant) ?? false);
        this.Pipelines = new CustomerPipelinesViewModel(
            _client, stages, localization, permissions, session.Account.MemberId, key => this.Tell(string.Empty, key));
        this.Record.PropertyChanged += this.OnRecordChanged;
        _navigation.PropertyChanged += this.OnNavigationChanged;
        _stages.Changed += this.OnStagesChanged;
        _stages.ReadFailed += this.OnStagesFailed;
        _loc.LocaleChanged += this.OnLocaleChanged;
        this.ShowTexts();
    }

    /// <summary>Which pipeline is shown.</summary>
    public CustomerPipelineChooserViewModel Chooser { get; }

    /// <summary>The closing columns of the board.</summary>
    internal CustomerClosedDealsViewModel Closed { get; }

    /// <summary>The question asked before a deal is closed.</summary>
    public CustomerCloseDealViewModel Closing { get; }

    /// <summary>The pipelines of the member's own.</summary>
    public CustomerPipelinesViewModel Pipelines { get; private set; } = null!;

    /// <summary>The columns of the board as shown: the steps, then the two closing ones.</summary>
    public ObservableRangeList<CustomerBoardColumnViewModel> BoardColumns { get; } = [];

    /// <summary>Raised when the member chooses a pipeline: the id, and whether the list shows it alone.</summary>
    internal event Action<Guid, bool>? PipelineChosen;

    /// <summary>The form that moves a task to another time.</summary>
    public CustomerTaskFormViewModel TaskForm { get; }

    /// <summary>The record of the chosen customer.</summary>
    public CustomerRecordViewModel Record { get; }

    /// <summary>The rows of the list, in the server's order.</summary>
    public ObservableRangeList<CustomerRowViewModel> Rows => _list.Rows;

    /// <summary>The list as one bucket.</summary>
    public CustomerColumnViewModel List => _list;

    /// <summary>The columns of the board, one for each shown step.</summary>
    public ObservableRangeList<CustomerColumnViewModel> Columns { get; } = [];

    /// <summary>The column a phone shows.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedStepColumn))]
    [NotifyPropertyChangedFor(nameof(SelectedClosedColumn))]
    public partial CustomerBoardColumnViewModel? SelectedColumn { get; private set; }

    /// <summary>The step a phone shows; null while it shows a closing column.</summary>
    public CustomerColumnViewModel? SelectedStepColumn => this.SelectedColumn as CustomerColumnViewModel;

    /// <summary>The closing column a phone shows; null while it shows a step.</summary>
    public CustomerClosedColumnViewModel? SelectedClosedColumn => this.SelectedColumn as CustomerClosedColumnViewModel;

    /// <summary>The four filters.</summary>
    public IReadOnlyList<CustomerChipViewModel> Chips { get; }

    /// <summary>All steps, then one choice for each step.</summary>
    public ObservableRangeList<CustomerStepOptionViewModel> Steps { get; } = [];

    /// <summary>True when the member may read customer conversations, so that the section is there.</summary>
    public bool IsAvailable => _client is not null && _permissions().CanRead;

    /// <summary>True while the section is on screen.</summary>
    public bool IsShown => this.IsAvailable && _navigation.IsCrmSection;

    /// <summary>True for the board: as chosen, or else by the width.</summary>
    public bool IsBoard => !_book && (_boardChosen ?? !_navigation.IsCompactLayout);

    /// <summary>True for the list.</summary>
    public bool IsList => !_book && !this.IsBoard;

    /// <summary>True for the book of all customers, which <see cref="CustomerBookViewModel"/> reads.</summary>
    public bool IsBook => _book;

    /// <summary>True when the board shows its columns beside each other.</summary>
    public bool ShowsColumns => this.IsBoard && !_navigation.IsCompactLayout;

    /// <summary>True when the board shows one step at a time, as on a phone.</summary>
    public bool ShowsOneStep => this.IsBoard && _navigation.IsCompactLayout;

    /// <summary>Raised when the member chooses a view: true for the board, false for the list, none for the book.</summary>
    internal event Action<bool?>? ViewChosen;

    /// <summary>True when the member may move a card to another step.</summary>
    public bool CanMove => _permissions().CanHandle;

    /// <summary>The quiet line of the board about customers who stand on no step; empty when there is none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoStepLine))]
    public partial string NoStepText { get; private set; } = string.Empty;

    /// <summary>True when <see cref="NoStepText"/> is shown.</summary>
    public bool HasNoStepLine => this.NoStepText.Length > 0;

    /// <summary>True when the quiet line is about customers of other pipelines and opens the list of all of them.</summary>
    [ObservableProperty]
    public partial bool OffersEveryPipeline { get; private set; }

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

    /// <summary>True while a placeholder stands on screen where rows will.</summary>
    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    /// <summary>True while the board waits, long enough to say so, for its columns.</summary>
    [ObservableProperty]
    public partial bool IsLoadingColumns { get; private set; }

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

    /// <summary>Title of the section.</summary>
    public string TitleText => _loc.Get("CustomerSectionTitle");

    /// <summary>Text of the switch's first part.</summary>
    public string BoardText => _loc.Get("CustomerViewBoard");

    /// <summary>Text of the switch's second part.</summary>
    public string ListText => _loc.Get("CustomerViewList");

    /// <summary>Text of the switch's third part.</summary>
    public string BookText => _loc.Get("CustomerViewBook");

    /// <summary>Name of the step line of a phone.</summary>
    public string StepsName => _loc.Get("CustomerStepsName");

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

    /// <summary>Text of the action that moves a card to <paramref name="column"/>.</summary>
    public string MoveToText(CustomerBoardColumnViewModel column)
    {
        ArgumentNullException.ThrowIfNull(column);
        return _loc.Format("CustomerMoveToFormat", column.Name);
    }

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
        this.OnPropertyChanged(nameof(this.CanMove));
        if (!this.CanMove)
        {
            this.Closing.Close();
        }

        this.Pipelines.OnPermissionsChanged();
        if ((_mineChosen ?? this.MineByDefault) != _mine)
        {
            // Rows of everybody are not the member's to look at once the right is gone.
            this.ChangeMine(keep: false);
        }

        this.ShowTabs();
        this.ShowAll();
        this.ShowFilterButton();
        this.ShowChooser();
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
            foreach (CustomerColumnViewModel bucket in this.Buckets)
            {
                bucket.StopReading();
                bucket.Failure = OpStatus.Unavailable;
            }

            this.StopWaiting();

            this.ShowState();
        }
    }

    /// <summary>A conversation the member can no longer see takes its row with it.</summary>
    internal void OnConversationGone(Guid conversationId)
    {
        this.Record.OnConversationGone(conversationId);
        this.Closing.OnConversationGone(conversationId);
        this.Closed.OnConversationGone(conversationId);
        // Handed back later, it is new again.
        _ = _heard.Remove(conversationId);
        foreach (CustomerColumnViewModel bucket in this.Columns.Append(_list))
        {
            bucket.Screen.RemoveOld(r => r.ConversationId == conversationId);
        }

        if (_open && _byContact.Values.FirstOrDefault(r => r.ConversationId == conversationId) is { } row)
        {
            this.Remove(row);
            this.AskTotals();
            this.AfterRowsChanged();
        }
    }

    /// <summary>The customer conversations are withheld, or back.</summary>
    internal void OnAccessChanged(bool withheld)
    {
        _withheld = withheld;
        if (withheld)
        {
            this.Forget();
        }
        else if (_open)
        {
            this.ShowChooser();
            _ = this.RefreshAsync(keepTail: false);
        }
    }

    /// <summary>The app's lock covers the section: rows of an older question do not wait behind it.</summary>
    internal void SetLocked(bool locked)
    {
        if (locked)
        {
            // A read under way does not put rows behind the lock; it is asked again afterwards.
            if (_open && this.Buckets.Any(static b => b.Reading))
            {
                _generation++;
                _readAfterLock = true;
                foreach (CustomerColumnViewModel bucket in this.Buckets)
                {
                    bucket.StopReading();
                }
            }

            this.StopWaiting();
            this.ShowState();
        }
        else if (_readAfterLock)
        {
            _readAfterLock = false;
            if (_open)
            {
                _ = this.RefreshAsync(keepTail: false);
            }
        }
    }

    // Nothing of an older question stays on screen, and no placeholder waits.
    private void StopWaiting()
    {
        foreach (CustomerColumnViewModel bucket in this.Columns.Append(_list))
        {
            bucket.Screen.Stop();
        }

        this.Closed.StopWaiting();
        _columnsWait.Stop();
    }

    /// <summary>What the member chose before, on this device; <see langword="null"/> leaves it to the width.</summary>
    internal void RememberView(bool? board, bool book)
    {
        if (board != _boardChosen || book != _book)
        {
            (bool, bool) before = (this.IsBoard, _book);
            _boardChosen = board;
            _book = book;
            this.ShowView(before);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _disposed = true;
        _navigation.PropertyChanged -= this.OnNavigationChanged;
        _stages.Changed -= this.OnStagesChanged;
        _stages.ReadFailed -= this.OnStagesFailed;
        _loc.LocaleChanged -= this.OnLocaleChanged;
        this.Record.PropertyChanged -= this.OnRecordChanged;
        this.Close();
        this.Forget();
        this.Pipelines.Dispose();
        _clock.Dispose();
    }

    [RelayCommand]
    private void ShowBoard() => this.ChooseView(board: true);

    [RelayCommand]
    private void ShowList() => this.ChooseView(board: false);

    [RelayCommand]
    private void ShowBook()
    {
        (bool, bool) before = (this.IsBoard, _book);
        _book = true;
        this.ShowView(before);
        this.ViewChosen?.Invoke(null);
    }

    private void ChooseView(bool board)
    {
        (bool, bool) before = (this.IsBoard, _book);
        _boardChosen = board;
        _book = false;
        this.ShowView(before);
        this.ViewChosen?.Invoke(board);
    }

    private void ShowView((bool Board, bool Book) before)
    {
        this.ShowViewKind();
        if (_book)
        {
            // The book reads for itself: the board and the list stop listening.
            this.Chooser.Release();
            this.ShowTabs();
        }
        else if (before.Book)
        {
            this.StartOver(keep: false);
            this.ShowTabs();
        }
        else if (this.IsBoard != before.Board)
        {
            this.StartOver(keep: false);
        }
    }

    private void ShowViewKind()
    {
        this.OnPropertyChanged(nameof(this.IsBoard));
        this.OnPropertyChanged(nameof(this.IsList));
        this.OnPropertyChanged(nameof(this.IsBook));
        this.OnPropertyChanged(nameof(this.ShowsColumns));
        this.OnPropertyChanged(nameof(this.ShowsOneStep));
    }

    [RelayCommand]
    private void ChooseColumn(CustomerBoardColumnViewModel? column)
    {
        if (column is not null)
        {
            this.Select(column);
        }
    }

    private void Select(CustomerBoardColumnViewModel? column)
    {
        this.SelectedColumn = column;
        foreach (CustomerBoardColumnViewModel each in this.BoardColumns)
        {
            each.IsSelected = ReferenceEquals(each, column);
        }

        this.ShowState();
    }

    [RelayCommand]
    private void ChooseChip(CustomerChipViewModel? chip)
    {
        if (chip is not null && chip.Filter != _filter)
        {
            _filter = chip.Filter;
            this.StartOver(keep: true);
        }
    }

    // What the filter sheet of a phone takes away: the step, and a choice about "mine".
    [RelayCommand]
    private void ClearFilters()
    {
        if (!this.HasExtraFilter)
        {
            return;
        }

        _stageId = Guid.Empty;
        _mineChosen = null;
        if (_mine != this.MineByDefault)
        {
            this.ChangeMine();
        }
        else
        {
            this.StartOver(keep: true);
        }
    }

    [RelayCommand]
    private void ChooseStep(CustomerStepOptionViewModel? step)
    {
        if (step is not null && step.StageId != _stageId)
        {
            _stageId = step.StageId;
            this.StartOver(keep: true);
        }
    }

    /// <summary>Takes what the chooser remembered on this device.</summary>
    internal void RememberPipeline(Guid pipelineId, bool listsOne)
    {
        if (this.Chooser.Remember(pipelineId, listsOne))
        {
            this.ShowPipeline();
        }
    }

    [RelayCommand]
    private void ChoosePipeline(CustomerPipelineChoice? choice)
    {
        // In the board there is no entry for all of them.
        if (choice is not null && this.Chooser.Choose(choice.PipelineId))
        {
            this.PipelineChosen?.Invoke(this.Chooser.Chosen, this.Chooser.ListsOne);
            this.ShowPipeline();
        }
    }

    // Another pipeline: the step filter was one of the old one.
    private void ShowPipeline()
    {
        _stageId = Guid.Empty;
        this.StartOver(keep: true);
    }

    // The quiet line leads to the customers it counts.
    [RelayCommand]
    private void ShowQuietLine()
    {
        if (this.OffersEveryPipeline)
        {
            this.ShowEveryPipeline();
        }
        else
        {
            this.ShowList();
        }
    }

    // The list of all pipelines, with the same chip.
    private void ShowEveryPipeline()
    {
        bool changed = this.Chooser.Choose(Guid.Empty);
        if (changed)
        {
            this.PipelineChosen?.Invoke(this.Chooser.Chosen, this.Chooser.ListsOne);
        }

        _stageId = Guid.Empty;
        if (this.IsBoard)
        {
            this.ChooseView(board: false);
        }
        else
        {
            this.StartOver(keep: true);
        }
    }

    [RelayCommand]
    private Task RetryAsync()
    {
        _stages.Reload();
        return _open ? this.RefreshAsync(keepTail: true) : Task.CompletedTask;
    }

    [RelayCommand]
    private void DismissNotice()
    {
        _notice = null;
        this.Notice = string.Empty;
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task LoadMoreAsync(CustomerBoardColumnViewModel? column = null)
        => column is CustomerClosedColumnViewModel closed
            ? this.Closed.LoadMoreAsync(closed)
            : this.LoadMoreOfAsync(column as CustomerColumnViewModel ?? _list);

    private async Task LoadMoreOfAsync(CustomerColumnViewModel bucket)
    {
        // After a failure only a retry asks again, or every layout pass would.
        if (!_open || bucket.Reading || bucket.LoadingMore || bucket.Next is null || bucket.Failure is not null
            || !this.Buckets.Contains(bucket))
        {
            return;
        }

        bucket.LoadingMore = true;
        int generation = _generation;
        long since = _pushSequence;
        CustomerListPage page = await this.ReadPageAsync(bucket.StageId, bucket.Next).ConfigureAwait(true);
        if (generation != _generation)
        {
            return;
        }

        bucket.LoadingMore = false;
        if (page.Status != OpStatus.Ok)
        {
            bucket.Failure = page.Status;
            this.ShowState();
            return;
        }

        bucket.Next = page.Next;
        foreach (CustomerListEntry entry in page.Customers)
        {
            CustomerRowViewModel row = this.Take(entry, since);
            if (row.Bucket is null)
            {
                if (this.Fits(row, bucket))
                {
                    row.Bucket = bucket;
                    bucket.Rows.Add(row);
                }
                else
                {
                    this.Refit(row);
                }
            }
            else
            {
                this.Refit(row);
            }
        }

        this.AfterRowsChanged();
    }

    [RelayCommand]
    private void Open(CustomerRowViewModel? row)
    {
        if (row is null or { IsOld: true })
        {
            return;
        }

        this.DismissNotice();
        this.Record.Open(
            row.ContactId,
            row.ConversationId,
            row.Name,
            new(row.Initials, row.ColorIndex, row.AvatarBytes, row.ChannelBadgeText, row.StageName, row.StepColorArgb, row.Deal?.Outcome == DealOutcome.Open));
    }

    [RelayCommand]
    private void OpenCard(CustomerDealCardViewModel? card)
    {
        if (card is null or { IsOld: true })
        {
            return;
        }

        this.DismissNotice();
        this.Record.Open(
            card.ContactId,
            card.ConversationId,
            card.Name,
            new(card.Initials, card.ColorIndex, card.AvatarBytes, card.ChannelBadgeText, string.Empty, 0, HasDeal: false));
    }

    /// <summary>
    /// Moves the deal of a card to another step. The card moves at once, and goes back with a word when the server
    /// refuses.
    /// </summary>
    internal async Task MoveAsync(CustomerRowViewModel row, Guid stageId)
    {
        if (!this.CanMove || row.IsOld || row.Deal is not { } deal || deal.StageId == stageId
            || _stages.Find(stageId) is not { IsArchived: false } || !this.TryBegin(row.ContactId, row.Name))
        {
            return;
        }

        Guid from = _stages.PipelineOf(deal.StageId);
        Guid into = _stages.PipelineOf(stageId);

        CustomerDeal moved = deal with { StageId = stageId };
        _moving[row.ContactId] = moved;
        row.Deal = moved;
        this.Refit(row);
        this.AfterRowsChanged();
        CustomerDealWrite answer = await SaveCall
            .RunAsync(() => _client!.MoveDealAsync(deal.DealId, deal.Version, stageId), new CustomerDealWrite(OpStatus.Unavailable, null))
            .ConfigureAwait(true);
        _ = _busy.Remove(row.ContactId);
        _ = _moving.Remove(row.ContactId);
        if (_disposed)
        {
            return;
        }

        if (answer.Status != OpStatus.Ok)
        {
            this.Tell(row.Name, RefusalKey(answer.Status));
        }
        else if (from != into && _stages.Pipeline(into) is { } pipeline)
        {
            // The card goes to another board: that is said, and is not an error.
            this.Tell(row.Name, "CustomerMovedToPipelineFormat", pipeline.Name);
        }

        // The rows may have been read again meanwhile, and a push may have replaced the deal that was moved.
        if (_open && _byContact.TryGetValue(row.ContactId, out CustomerRowViewModel? held))
        {
            if (ReferenceEquals(held.Deal, moved))
            {
                held.Deal = deal;
            }

            if (answer.Deal is { } now)
            {
                held.ApplyDeal(now);
            }

            this.Refit(held);
        }
        else if (_open && answer.Status != OpStatus.Ok)
        {
            _ = this.RefreshAsync(keepTail: true);
        }

        if (answer.Deal is { } moved2)
        {
            this.AfterDealElsewhere(moved2);
        }

        this.AskTotals();
        this.AfterRowsChanged();
    }

    /// <summary>The steps a card can be moved to in other pipelines: the first of each the member may use.</summary>
    public IReadOnlyList<CustomerPipelineTarget> PipelineTargets(CustomerRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return this.CanMove && row.Deal is { } deal ? CustomerPipelineTarget.For(_stages, deal.StageId) : [];
    }

    /// <summary>Text of the menu that moves a card to another pipeline.</summary>
    public string ChangePipelineText => _loc.Get("CustomerChangePipeline");

    /// <summary>Text of the action that opens a closed deal again.</summary>
    public string ReopenText => _loc.Get("CustomerReopen");

    /// <summary>Asks the amount or the reason: the card stays where it is until that is answered.</summary>
    [RelayCommand]
    private void CloseCard(CustomerClose? close)
    {
        if (close is not { Row: { IsOld: false, Deal: { } deal } row } || !this.CanMove)
        {
            return;
        }

        this.DismissNotice();
        this.Closing.Open(close.Outcome, row.ContactId, row.ConversationId, row.Name, deal);
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task ReopenCardAsync(CustomerReopen? reopen)
    {
        if (reopen is not { Card: { IsOld: false } card } || !this.CanMove || !this.TryBegin(card.ContactId, card.Name))
        {
            return;
        }

        CustomerDeal closed = card.Deal;
        Guid pipeline = _stages.PipelineOf(closed.StageId);
        CustomerDealWrite answer = await SaveCall
            .RunAsync(() => _client!.ReopenDealAsync(closed.DealId, closed.Version), new CustomerDealWrite(OpStatus.Unavailable, null))
            .ConfigureAwait(true);
        if (_disposed)
        {
            return;
        }

        if (answer.Status == OpStatus.Ok && answer.Deal is { } open)
        {
            this.OnOwnDeal(open);
            if (_stages.PipelineOf(open.StageId) != pipeline)
            {
                // Its pipeline was archived: the server put it into the default one, where no step of the drop is.
                this.Tell(card.Name, "CustomerReopenedElsewhereFormat", _stages.Pipeline(_stages.PipelineOf(open.StageId))?.Name ?? string.Empty);
            }
            else if (reopen.StageId != Guid.Empty && reopen.StageId != open.StageId)
            {
                CustomerDealWrite moved = await SaveCall
                    .RunAsync(
                        () => _client!.MoveDealAsync(open.DealId, open.Version, reopen.StageId),
                        new CustomerDealWrite(OpStatus.Unavailable, null))
                    .ConfigureAwait(true);
                if (_disposed)
                {
                    return;
                }

                if (moved.Deal is { } now)
                {
                    this.OnOwnDeal(now);
                }

                if (moved.Status != OpStatus.Ok)
                {
                    this.Tell(card.Name, "CustomerReopenedNotMoved");
                }
            }
        }
        else if (answer.Status == OpStatus.Conflict)
        {
            // The customer has an open deal again; it never takes the place of this closed one.
            this.Tell(card.Name, "CustomerAlreadyInCare");
        }
        else
        {
            this.Tell(card.Name, RefusalKey(answer.Status));
            if (answer.Deal is { } now)
            {
                this.OnOwnDeal(now);
            }
        }

        _ = _busy.Remove(card.ContactId);
    }

    // What a write of this member answered counts as a push: the server may send none to the writer.
    private void OnOwnDeal(CustomerDeal deal)
    {
        if (!_disposed)
        {
            this.OnDealPush(deal);
        }
    }

    private void OnOwnTask(Guid contactId, CustomerTask? task)
    {
        if (_open)
        {
            this.TakeTask(contactId, task);
        }
    }

    private void OnClosedRead()
    {
        this.ShowColumns();
        this.ShowState();
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task MoveToAsync(CustomerMove? move) => move is null ? Task.CompletedTask : this.MoveAsync(move.Row, move.StageId);

    private static string RefusalKey(OpStatus status) => status switch
    {
        OpStatus.Stale or OpStatus.Conflict => "CareStale",
        OpStatus.Forbidden => "CareForbidden",
        OpStatus.Ok or OpStatus.Unauthorized or OpStatus.NotFound or OpStatus.Invalid or OpStatus.RateLimited
            or OpStatus.Unavailable or OpStatus.Fault or _ => "CareWriteFailed",
    };

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task FinishAsync(CustomerRowViewModel? row)
    {
        if (row is not { IsOld: false, NextTask: { } task } || !_permissions().CanHandle || !this.TryBegin(row.ContactId, row.Name))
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
        if (row is not { IsOld: false, NextTask: { } task } || !_permissions().CanHandle)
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
            .RunAsync(
                () => held.Task.ConversationId == Guid.Empty
                    ? _client!.SetContactTaskAsync(held.ContactId, draft)
                    : _client!.SetTaskAsync(held.Task.ConversationId, draft),
                new CustomerTaskWrite(OpStatus.Unavailable, null))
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
            this.Tell(name, RefusalKey(answer.Status));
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

        this.Closing.OnDeal(deal);
        if (_byContact.TryGetValue(deal.ContactId, out CustomerRowViewModel? row))
        {
            row.ApplyDeal(deal);
            this.Refit(row);
        }

        this.AfterDealElsewhere(deal);
        this.AskTotals();
        this.AfterRowsChanged();
    }

    // What the rows held do not show: a customer who now belongs into a column, or a closed deal. A push never makes a
    // card, so the column is read again.
    private void AfterDealElsewhere(CustomerDeal deal)
    {
        Guid pipeline = _stages.PipelineOf(deal.StageId);
        if (this.IsBoard)
        {
            _ = this.Closed.OnDeal(deal, _scope == Guid.Empty || pipeline == Guid.Empty || pipeline == _scope);
        }

        if (deal.Outcome != DealOutcome.Open || _byContact.ContainsKey(deal.ContactId))
        {
            return;
        }

        CustomerColumnViewModel? home = this.IsBoard
            ? this.Columns.FirstOrDefault(c => c.StageId == deal.StageId)
            : _scope == Guid.Empty || pipeline == _scope ? _list : null;
        if (home is { Loaded: true })
        {
            _ = _stale.Add(home);
        }
    }

    private void ReadStale()
    {
        CustomerColumnViewModel[] stale = [.. _stale.Where(this.Buckets.Contains)];
        _stale.Clear();
        foreach (CustomerColumnViewModel bucket in stale.Where(static b => !b.Reading))
        {
            bucket.Reading = true;
            _ = this.ReadBucketAsync(bucket, _generation, _pushSequence, keepTail: true, atLeast: 0);
        }

        this.Closed.ReadStale();
    }

    // A customer handed to the member shows in no push of a deal or a task: the totals say it. A new message alone
    // changes no count.
    private void OnConversationPushed(ConversationRoomItem room)
    {
        if (_open && room.Section == WorkspaceSection.Omnichannel)
        {
            _ = _stages.Find(room.OpenDealStageId);
            if (!_heard.TryGetValue(room.RoomId, out (Guid ContactId, IReadOnlyList<Guid> Assignees, Guid StageId) heard)
                || heard.ContactId != room.ChannelContactId || heard.StageId != room.OpenDealStageId || !heard.Assignees.SequenceEqual(room.AssigneeMemberIds))
            {
                _heard[room.RoomId] = (room.ChannelContactId, room.AssigneeMemberIds, room.OpenDealStageId);
                this.AskTotals();
            }
        }
    }

    private void OnConversationPushedOffThread(ConversationRoomItem room) => _dispatcher.Post(() => this.OnConversationPushed(room));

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
            this.Record.OnSectionChanged();
        }
        else if (e.PropertyName == nameof(WorkspaceNavigationViewModel.IsCompactLayout))
        {
            // Without a choice the width decides between the board and the list.
            this.ShowViewKind();
            if (_boardChosen is null)
            {
                this.StartOver(keep: false);
            }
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
        bool wanted = this.IsShown && !_book;
        if (_disposed || wanted == _open)
        {
            return;
        }

        if (wanted)
        {
            this.OpenView();
        }
        else
        {
            this.Close();
        }
    }

    // The rows of before are read again, as many as there were, so that the place in them is kept.
    private void OpenView()
    {
        _open = true;
        _heard.Clear();
        _subscriptions.Add(_client!.SubscribeDealChanged(deal => _dispatcher.Post(() => this.OnDealPush(deal))));
        _subscriptions.Add(_client.SubscribeTaskChanged((contact, task) => _dispatcher.Post(() => this.OnTaskPush(contact, task))));
        _session.OmnichannelConversationChanged += this.OnConversationPushedOffThread;
        _stages.EnsureLoaded();
        Guid scope = this.Chooser.Scope(this.IsBoard);
        if (scope != _scope)
        {
            this.StartOver(keep: false);
            return;
        }

        this.BuildColumns();
        this.ShowChooser();
        _ = this.RefreshAsync(keepTail: false, asMany: true);
    }

    // Ends the subscriptions and the timers; the rows stay for when the view opens again.
    private void Close()
    {
        _open = false;
        _generation++;
        _totalsGeneration++;
        foreach (CustomerColumnViewModel bucket in this.Buckets)
        {
            bucket.StopReading();
        }

        this.StopWaiting();
        foreach (IDisposable subscription in _subscriptions)
        {
            subscription.Dispose();
        }

        _session.OmnichannelConversationChanged -= this.OnConversationPushedOffThread;
        _subscriptions.Clear();
        _stale.Clear();
        this.Closed.Stop();
        this.Closing.Close();
        this.Chooser.Release();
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
        _totals = null;
        _everyPipeline = null;
        this.ForgetNextDue();
        this.Closed.Clear();
        _columnsWait.Stop();
        this.Closing.Close();
        this.Pipelines.Close();
        this.Record.Close();
        this.ClearBuckets();
        _pushed.Clear();
        _rescheduled = null;
        this.TaskForm.Close();
        this.DismissNotice();
        _namesGeneration++;
        _names.Clear();
        this.Chooser.Forget();
        this.ShowChips();
        this.ShowState();
    }

    private void ChangeMine(bool keep = true)
    {
        _mine = _mineChosen ?? this.MineByDefault;
        _totals = null;
        _everyPipeline = null;
        this.ForgetNextDue();
        this.OnPropertyChanged(nameof(this.IsMineOnly));
        this.StartOver(keep);
    }

    // Other filters: the rows of the old ones leave the state at once, and their answers never land. With keep they
    // stay on screen, only to be looked at, until the answer or the placeholder takes their place.
    private void StartOver(bool keep)
    {
        keep &= _open;
        _generation++;
        this.ClearBuckets(keep);
        this.Closed.Clear(keep && this.IsBoard);
        this.Closing.Close();
        _rescheduled = null;
        this.TaskForm.Close();
        _stale.Clear();
        // A pipeline that is no longer listed stays on the board until the member leaves it.
        if (!this.IsBoard)
        {
            this.Chooser.Release();
        }

        Guid scope = this.Chooser.Scope(this.IsBoard);
        if (scope != _scope)
        {
            _scope = scope;
            _totals = null;
            _everyPipeline = null;
            this.ForgetNextDue();
        }

        this.BuildColumns();
        this.ShowChooser();
        this.ShowChips();
        this.ShowFilterButton();
        this.ShowState();
        if (_open)
        {
            _ = this.RefreshAsync(keepTail: false);
        }
    }

    private CustomerListRequest Request(Guid stageId)
        => new(CustomerListText.NextMidnight(_time).AddMilliseconds(-1), _filter, stageId, _mine, _scope);

    private Task<CustomerListPage> ReadPageAsync(Guid stageId, CustomerListKey? after)
    {
        CustomerListRequest request = this.Request(stageId);
        return SaveCall.RunAsync(
            () => _client!.LoadCustomersAsync(request, after),
            new CustomerListPage(OpStatus.Unavailable, [], null));
    }

    // The buckets of the view that is chosen.
    private IEnumerable<CustomerColumnViewModel> Buckets => this.IsBoard ? this.Columns : [_list];

    private void ClearBuckets(bool keep = false)
    {
        CustomerColumnViewModel[] shown = keep ? [.. this.Buckets] : [];
        foreach (CustomerColumnViewModel bucket in this.Columns.Append(_list))
        {
            if (shown.Contains(bucket))
            {
                foreach (CustomerRowViewModel row in bucket.Rows)
                {
                    row.IsOld = true;
                }

                bucket.Screen.Age();
            }
            else
            {
                bucket.Screen.Drop();
            }

            bucket.Forget();
        }

        foreach (CustomerRowViewModel row in _byContact.Values)
        {
            row.Bucket = null;
        }

        _byContact.Clear();
    }

    // One column for each step a new deal can stand on in the shown pipeline, or for the chosen one; then the closing ones.
    private void BuildColumns()
    {
        _list.StageId = _stageId;
        List<CustomerColumnViewModel> columns = [];
        if (this.IsBoard)
        {
            CustomerPipeline? pipeline = _stages.Pipeline(this.Chooser.BoardPipeline);
            foreach (CustomerDealStage stage in CustomerStageCatalog.StagesOf(pipeline).Where(s => _stageId == Guid.Empty || s.StageId == _stageId))
            {
                CustomerColumnViewModel column = this.Columns.FirstOrDefault(c => c.StageId == stage.StageId) ?? this.NewColumn(stage.StageId);
                column.Name = stage.Name;
                column.ColorArgb = stage.ColorArgb;
                columns.Add(column);
            }

            if (_open)
            {
                this.Chooser.Hold();
            }
        }

        this.CarryOldCards(columns);
        foreach (CustomerColumnViewModel gone in this.Columns.Except(columns).ToArray())
        {
            foreach (CustomerRowViewModel row in gone.Rows.ToArray())
            {
                this.Remove(row);
            }

            gone.Screen.Stop();
        }

        if (!columns.SequenceEqual(this.Columns))
        {
            this.Columns.SynchronizeTo(columns);
        }

        List<CustomerBoardColumnViewModel> board = [.. columns];
        if (this.IsBoard && _stages.IsKnown)
        {
            this.Closed.ShowTexts();
            board.AddRange(this.Closed.Columns);
        }

        if (!board.SequenceEqual(this.BoardColumns))
        {
            this.BoardColumns.SynchronizeTo(board);
        }

        this.Select(this.SelectedColumn is { } chosen && board.Contains(chosen) ? chosen : board.FirstOrDefault());
        this.ShowColumns();
    }

    // Another pipeline or step brings other columns: the old cards stay where they stood, under the new heads, until
    // the answer or the placeholder. A phone shows one column, so the one it showed goes to the one it will show.
    private void CarryOldCards(List<CustomerColumnViewModel> columns)
    {
        for (int i = 0; i < columns.Count; i++)
        {
            if (this.Columns.Contains(columns[i]))
            {
                continue;
            }

            CustomerColumnViewModel? from = i == 0 && _navigation.IsCompactLayout && this.SelectedColumn is CustomerColumnViewModel seen
                ? seen
                : i < this.Columns.Count ? this.Columns[i] : null;
            if (from is not null && !columns.Contains(from))
            {
                columns[i].Screen.Adopt(from.Screen);
            }
        }
    }

    private CustomerColumnViewModel NewColumn(Guid stageId)
    {
        CustomerColumnViewModel column = new(stageId, _time, _dispatcher.Post);
        column.Screen.Changed += this.ShowState;
        return column;
    }

    private void ShowColumns()
    {
        foreach (CustomerColumnViewModel column in this.Columns)
        {
            // The totals count without the chips; under one, the cards say what there is.
            int? total = _totals is null || _filter != CustomerListFilter.All
                ? null
                : _totals.Stages.FirstOrDefault(s => s.StageId == column.StageId)?.OpenDeals ?? 0;
            column.CountText = total is { } n
                ? n.ToString(CultureInfo.CurrentCulture)
                : column.Loaded
                    ? column.Rows.Count.ToString(CultureInfo.CurrentCulture) + (column.Next is null ? string.Empty : "+")
                    : string.Empty;
            column.AccessibleName = column.CountText.Length == 0
                ? column.Name
                : _loc.Format("CustomerChipNameFormat", column.Name, column.CountText);
        }

        foreach (CustomerClosedColumnViewModel column in this.Closed.Columns)
        {
            int? total = _totals is null ? null : column.Outcome == DealOutcome.Won ? _totals.Won : _totals.Lost;
            column.CountText = total?.ToString(CultureInfo.CurrentCulture) ?? string.Empty;
            column.AccessibleName = total is { } n
                ? _loc.Format("CustomerChipNameFormat", column.Name, n) + ", " + column.PeriodText
                : column.Name + ", " + column.PeriodText;
        }

        this.ShowNoStep();
    }

    // Customers of other pipelines, or with a task and no deal, have no place on screen: the quiet line counts them.
    private void ShowNoStep()
    {
        int? count = null;
        bool everywhere = _scope != Guid.Empty;
        if (_stageId == Guid.Empty && _totals is not null)
        {
            if (everywhere)
            {
                count = _everyPipeline is { } all
                    ? _filter switch
                    {
                        CustomerListFilter.Overdue => all.Overdue - _totals.Overdue,
                        CustomerListFilter.Today => all.Today - _totals.Today,
                        CustomerListFilter.WithoutFollowUp => all.WithoutTask - _totals.WithoutTask,
                        CustomerListFilter.All or _ => all.All - _totals.All,
                    }
                    : null;
            }
            else if (this.IsBoard && _filter == CustomerListFilter.All)
            {
                count = _totals.All - _totals.Stages.Sum(static s => s.OpenDeals);
            }
            else if (this.IsBoard && _filter != CustomerListFilter.WithoutFollowUp
                && this.Columns.Count > 0 && this.Columns.All(static c => c.Loaded && c.Next is null))
            {
                count = (_filter == CustomerListFilter.Overdue ? _totals.Overdue : _totals.Today)
                    - this.Columns.Sum(static c => c.Rows.Count);
            }
        }

        this.OffersEveryPipeline = everywhere && count is > 0;
        this.NoStepText = count is > 0
            ? _loc.Format(everywhere ? "CustomerElsewhereFormat" : "CustomerNoStepFormat", count)
            : string.Empty;
    }

    // Reads the first page of each bucket and the totals. With keepTail the rows below that page stay, so the list does
    // not jump; with asMany, as many rows are read as the bucket held.
    private async Task RefreshAsync(bool keepTail, bool asMany = false)
    {
        int generation = ++_generation;
        long since = _pushSequence;
        CustomerColumnViewModel[] buckets = [.. this.Buckets];
        foreach (CustomerColumnViewModel bucket in buckets)
        {
            bucket.Reading = true;
            bucket.LoadingMore = false;
            if (!bucket.Loaded)
            {
                bucket.Screen.Begin();
            }
        }

        this.ShowState();
        this.StopTotalsTimer();
        _stale.Clear();
        _ = this.ReadTotalsAsync();
        if (this.IsBoard)
        {
            _ = this.Closed.RefreshAsync(keepTail);
        }
        await Task.WhenAll(buckets.Select(b => this.ReadBucketAsync(b, generation, since, keepTail, asMany ? b.Rows.Count : 0))).ConfigureAwait(true);
    }

    private async Task ReadBucketAsync(CustomerColumnViewModel bucket, int generation, long since, bool keepTail, int atLeast)
    {
        CustomerListPage page = await this.ReadPageAsync(bucket.StageId, after: null).ConfigureAwait(true);
        List<CustomerListEntry> read = [.. page.Customers];
        while (generation == _generation && page is { Status: OpStatus.Ok, Next: { } next } && read.Count < atLeast)
        {
            page = await this.ReadPageAsync(bucket.StageId, next).ConfigureAwait(true);
            read.AddRange(page.Customers);
        }

        if (generation != _generation)
        {
            return;
        }

        bucket.Reading = false;
        if (page.Status != OpStatus.Ok)
        {
            bucket.Failure = page.Status;
            bucket.Screen.Stop();
            this.ShowState();
            return;
        }

        bucket.Failure = null;
        bucket.Loaded = true;
        this.Land(bucket, page with { Customers = read }, since, keepTail);
        bucket.Screen.End();
    }

    private void Land(CustomerColumnViewModel bucket, CustomerListPage page, long since, bool keepTail)
    {
        List<CustomerRowViewModel> target = [.. page.Customers.Select(entry => this.Take(entry, since))];
        List<CustomerRowViewModel> tail = [];
        if (keepTail && page.Next is not null && page.Customers.Count > 0)
        {
            CustomerListKey last = page.Customers[^1].Key;
            HashSet<CustomerRowViewModel> listed = [.. target];
            tail.AddRange(bucket.Rows.Where(r => !listed.Contains(r) && Compare(r.Key, last) > 0));
        }

        bucket.Next = tail.Count > 0 ? bucket.Next : page.Next;
        target.AddRange(tail);

        // What was pushed or moved here since the read was sent stands in this column, though the answer does not list it.
        HashSet<CustomerRowViewModel> answered = [.. target];
        target.AddRange(bucket.Rows.Where(row => !answered.Contains(row) && this.IsNewerThan(row.ContactId, since) && this.Fits(row, bucket)));

        // And it may have taken a listed row elsewhere, or out.
        List<CustomerRowViewModel> pushedAway = [.. target.Where(row => !tail.Contains(row) && !this.Fits(row, bucket) && this.IsNewerThan(row.ContactId, since))];
        _ = target.RemoveAll(pushedAway.Contains);
        foreach (CustomerRowViewModel gone in bucket.Rows.Except(target).ToArray())
        {
            gone.Bucket = null;
            _ = _byContact.Remove(gone.ContactId);
        }

        foreach (CustomerRowViewModel row in target)
        {
            if (row.Bucket is { } other && !ReferenceEquals(other, bucket))
            {
                _ = other.Rows.Remove(row);
            }

            row.Bucket = bucket;
            _byContact[row.ContactId] = row;
        }

        bucket.Rows.SynchronizeTo(target);

        foreach (CustomerRowViewModel row in pushedAway)
        {
            _byContact[row.ContactId] = row;
            this.Refit(row);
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

    // True when a push or a move not answered yet says more about a customer than a read sent at since.
    private bool IsNewerThan(Guid contactId, long since) => _moving.ContainsKey(contactId) || this.WasPushedSince(contactId, since);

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
        row.IsRecordOpen = row.ContactId == this.Record.ContactId;
        if (_moving.TryGetValue(row.ContactId, out CustomerDeal? moving) && entry.Deal?.DealId == moving.DealId
            && entry.Deal.Version <= moving.Version)
        {
            row.Deal = moving;
        }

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

    private bool Fits(CustomerRowViewModel row, CustomerColumnViewModel bucket)
    {
        CustomerTask? task = row.NextTask;
        DateTimeOffset now = _time.GetUtcNow();
        bool inCare = row.Deal is not null || task is not null;
        // The list of one pipeline and its board hold only those whose open deal stands in it.
        bool pipeline = _scope == Guid.Empty || (row.Deal is { } open && _stages.PipelineOf(open.StageId) == _scope);
        bool step = bucket.StageId == Guid.Empty || row.Deal?.StageId == bucket.StageId;
        // A customer may be the member's own through a conversation the list does not name: only the task can end it.
        bool mine = !_mine || !row.ListedForMyTask || task?.MemberId == this.Me;
        bool filter = _filter switch
        {
            CustomerListFilter.Overdue => task is not null && task.DueAtUtc <= now,
            CustomerListFilter.Today => task is not null && task.DueAtUtc > now && task.DueAtUtc < CustomerListText.NextMidnight(_time),
            CustomerListFilter.WithoutFollowUp => task is null,
            CustomerListFilter.All or _ => true,
        };
        return inCare && pipeline && step && mine && filter;
    }

    // Where a row belongs now: the list, or the column of the step of its deal.
    private CustomerColumnViewModel? HomeOf(CustomerRowViewModel row)
        => this.IsBoard ? this.Columns.FirstOrDefault(c => c.StageId == row.Deal?.StageId) : _list;

    private void Refit(CustomerRowViewModel row)
    {
        if (this.HomeOf(row) is not { } home || !this.Fits(row, home))
        {
            this.Remove(row);
            return;
        }

        if (!ReferenceEquals(row.Bucket, home))
        {
            _ = row.Bucket?.Rows.Remove(row);
            int at = 0;
            while (at < home.Rows.Count && Compare(home.Rows[at].Key, row.Key) <= 0)
            {
                at++;
            }

            home.Rows.Insert(at, row);
            row.Bucket = home;
        }

        this.Show(row);
    }

    private void Remove(CustomerRowViewModel row)
    {
        _ = row.Bucket?.Rows.Remove(row);
        row.Bucket = null;
        _ = _byContact.Remove(row.ContactId);
    }

    private void AfterRowsChanged()
    {
        this.ShowState();
        this.ShowColumns();
        this.ArmClock();
        this.AskNames();

        // Rows that left can leave too few to scroll, and then nothing else would ask for more.
        foreach (CustomerColumnViewModel bucket in this.Buckets.Where(static b => b.Rows.Count < 20 && b.Next is not null).ToArray())
        {
            _ = this.LoadMoreOfAsync(bucket);
        }
    }

    private void Show(CustomerRowViewModel row)
    {
        CustomerDeal? deal = row.Deal;
        CustomerDealStage? stage = deal is null ? null : _stages.Find(deal.StageId);
        row.HasStep = stage is not null;
        // Two pipelines may name a step alike.
        row.StageName = stage?.Name ?? string.Empty;
        row.PipelineName = stage is not null && this.IsList && _scope == Guid.Empty && this.Chooser.IsMulti
            ? _stages.Pipeline(_stages.PipelineOf(stage.StageId))?.Name ?? string.Empty
            : string.Empty;
        row.StepName = row.PipelineName.Length > 0 ? row.PipelineName + " · " + row.StageName : row.StageName;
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
        foreach (CustomerRowViewModel row in _byContact.Values)
        {
            this.Show(row);
        }
    }

    private void AskNames()
    {
        List<Guid> unknown = [.. _byContact.Values.SelectMany(static r => r.AssigneeIds)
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
        int generation = _namesGeneration;
        IReadOnlyDictionary<Guid, string>? names = await SaveCall
            .RunAsync<IReadOnlyDictionary<Guid, string>?>(async () => await _client!.LoadMemberNamesAsync(memberIds).ConfigureAwait(true), null)
            .ConfigureAwait(true);

        // Forgotten meanwhile: a late answer brings no name back.
        if (generation != _namesGeneration)
        {
            return;
        }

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
            this.ShowChooser();
        }
    }

    private async Task ReadTotalsAsync()
    {
        _totalsAskedAt = _time.GetUtcNow();
        int generation = ++_totalsGeneration;
        bool mine = _mine;
        DateTimeOffset endOfDay = this.Request(Guid.Empty).EndOfDayUtc;
        Guid scope = _scope;
        CustomerTotals none = new(OpStatus.Unavailable, 0, 0, 0, 0, []);
        Task<CustomerTotals> everyRead = SaveCall.RunAsync(() => _client!.LoadCustomerTotalsAsync(mine, endOfDay, Guid.Empty), none);
        Task<CustomerTotals> scopeRead = scope == Guid.Empty
            ? everyRead
            : SaveCall.RunAsync(() => _client!.LoadCustomerTotalsAsync(mine, endOfDay, scope), none);
        CustomerTotals every = await everyRead.ConfigureAwait(true);
        CustomerTotals totals = await scopeRead.ConfigureAwait(true);
        // The newest read got no totals: what was heard is not counted yet, so the next push asks again.
        if (generation == _totalsGeneration && (totals.Status != OpStatus.Ok || every.Status != OpStatus.Ok))
        {
            _heard.Clear();
        }

        if (generation == _totalsGeneration && mine == _mine && scope == _scope && totals.Status == OpStatus.Ok
            && every.Status == OpStatus.Ok)
        {
            _totals = totals;
            _everyPipeline = every;

            // A step nobody knows stands in the totals: the pipelines are read again.
            foreach (CustomerStageTotal total in every.Stages)
            {
                _ = _stages.Find(total.StageId);
            }

            this.ShowChooser();
            this.ShowChips();
            this.ShowSteps();
            this.ShowColumns();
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
            this.ReadStale();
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
                this.ReadStale();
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
        => !this.IsBoard && _stageId == Guid.Empty && _filter is CustomerListFilter.All or CustomerListFilter.Today
            && (_list.Next is null || this.Rows.Any(r => r.NextTask is { } task && task.DueAtUtc > _time.GetUtcNow()));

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
        CustomerListRequest request = this.Request(Guid.Empty) with { Filter = CustomerListFilter.Today };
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
        foreach (CustomerRowViewModel row in _byContact.Values)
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
        foreach (CustomerRowViewModel row in _byContact.Values.ToArray())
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

        Guid scope = this.Chooser.Scope(this.IsBoard);
        bool stepLost = _stageId != Guid.Empty
            && (_stages.Find(_stageId) is not { IsArchived: false } || (scope != Guid.Empty && _stages.PipelineOf(_stageId) != scope));
        if (stepLost)
        {
            _stageId = Guid.Empty;
        }

        // The shown pipeline fell back, or there are now several to tell apart.
        if (scope != _scope || stepLost)
        {
            this.StartOver(keep: true);
        }
        else
        {
            bool retired = _byContact.Values.Any(r => r.Deal is { } deal && _stages.Retired.Contains(deal.StageId));
            int columns = this.Columns.Count(static c => c.Loaded);
            this.BuildColumns();

            // Archiving a step or a pipeline moves its open deals, and no push says so for each of them. A new step is
            // read too.
            if (_open && (retired || this.Columns.Count(static c => c.Loaded) < this.Columns.Count))
            {
                _ = this.RefreshAsync(keepTail: true);
            }
            else if (_open)
            {
                this.AskTotals();
            }
        }

        this.ShowAll();
        this.ShowSteps();
        this.ShowFilterButton();
        this.ShowChooser();
    }

    private void OnStagesFailed()
    {
        if (!_disposed)
        {
            this.ShowState();
        }
    }

    private void ShowChooser()
    {
        if (_withheld)
        {
            return;
        }

        foreach (CustomerPipeline pipeline in _stages.Active)
        {
            if (pipeline.OwnerMemberId != Guid.Empty && pipeline.OwnerMemberId != this.Me)
            {
                this.AskName(pipeline.OwnerMemberId);
            }
        }

        OmnichannelPermissionSet permissions = _permissions();
        this.Chooser.Show(
            this.IsBoard,
            permissions.CanHandle,
            permissions.CanOwnPipelines,
            _everyPipeline,
            this.Me,
            id => _names.GetValueOrDefault(id, string.Empty));
    }

    private void AskName(Guid memberId)
    {
        if (_open && !_names.ContainsKey(memberId))
        {
            _names[memberId] = string.Empty;
            _ = this.ReadNamesAsync([memberId]);
        }
    }

    private void OnLocaleChanged()
    {
        this.ShowTexts();
        this.ShowAll();
        this.Record.ShowTexts();
        this.Closed.ShowTexts();
        this.Closing.ShowTexts();
        this.Pipelines.ShowTexts();
        this.ShowColumns();
        this.ShowChooser();
        if (_notice is { } notice)
        {
            this.Notice = this.NoticeText(notice.Name, notice.Key, notice.Argument);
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

    // The steps of the shown pipeline, or with all of them shown those of each under its name.
    private void ShowSteps()
    {
        List<CustomerStepOptionViewModel> steps = [new(Guid.Empty, _loc.Get("CustomerAllSteps"), 0, _stageId == Guid.Empty)];
        bool grouped = _scope == Guid.Empty && this.Chooser.IsMulti;
        IReadOnlyList<CustomerPipeline> pipelines = grouped
            ? _stages.Active
            : _stages.Pipeline(this.Chooser.BoardPipeline) is { } shown ? [shown] : [];
        foreach (CustomerPipeline pipeline in pipelines)
        {
            string group = grouped ? pipeline.Name : string.Empty;
            foreach (CustomerDealStage stage in CustomerStageCatalog.StagesOf(pipeline))
            {
                CustomerStageTotal? total = _totals?.Stages.FirstOrDefault(s => s.StageId == stage.StageId);
                // A sum of nothing is not written.
                string text = _totals is null
                    ? stage.Name
                    : total is { Amount: > 0 }
                        ? _loc.Format("CustomerStepTotalFormat", stage.Name, total.OpenDeals, CustomerCareText.Money(total.Amount))
                        : _loc.Format("CustomerStepCountFormat", stage.Name, total?.OpenDeals ?? 0);
                steps.Add(new(stage.StageId, text, stage.ColorArgb, stage.StageId == _stageId) { GroupText = group });
                group = string.Empty;
            }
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
        CustomerColumnViewModel[] buckets = [.. this.Buckets];
        bool none = buckets.All(static b => b.Rows.Count == 0);
        // Without any pipeline the board has no column to load, and no row its step: that is said, with the retry.
        OpStatus? failure = buckets.Select(static b => b.Failure).FirstOrDefault(static f => f is not null) ?? _stages.Failure;
        bool reading = buckets.Any(static b => b.Reading || b.LoadingMore);
        bool loaded = buckets.Length > 0 && buckets.All(static b => b.Loaded);
        this.IsRefused = failure == OpStatus.Forbidden;
        this.IsOffline = failure is not null && !this.IsRefused;
        // The board has no column until the pipelines are read.
        if (_open && this.IsBoard && buckets.Length == 0 && failure is null)
        {
            _columnsWait.Begin();
        }
        else
        {
            _columnsWait.End();
        }

        this.IsLoadingColumns = _columnsWait.IsShown;
        // Only what is on screen is said: a phone shows one column of the board.
        bool skeleton = !this.IsBoard ? _list.Screen.IsSkeleton
            : this.ShowsOneStep ? this.SelectedColumn is { Waiting.IsSkeleton: true }
            : this.BoardColumns.Any(static c => c.Waiting.IsSkeleton);
        this.IsLoading = _open && (_columnsWait.IsShown || skeleton);
        // A placeholder that stays its time holds the answer back, so nothing is said about it yet.
        bool held = buckets.Any(static b => b.Screen.IsSkeleton);
        bool empty = none && failure is null && !reading && loaded && !held;
        // A board without a card may still have customers who stand on no step, and says so in its own line.
        bool narrowed = _filter != CustomerListFilter.All || _stageId != Guid.Empty || _mine != this.MineByDefault;
        this.IsNothingForFilter = empty && narrowed && !this.HasNoStepLine;
        this.IsEmpty = empty && !narrowed && !this.HasNoStepLine;
    }

    private void OnRecordChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(CustomerRecordViewModel.ContactId))
        {
            return;
        }

        foreach (CustomerRowViewModel row in _byContact.Values)
        {
            row.IsRecordOpen = row.ContactId == this.Record.ContactId;
        }
    }

    // Said on the list while it is on screen, and in the workspace's notice once it is not.
    private void Tell(string name, string key) => this.Tell(name, key, string.Empty);

    private void Tell(string name, string key, string argument)
    {
        // Without the right to read, not even the name of a customer is said.
        if (!this.IsAvailable || _withheld)
        {
            return;
        }

        if (_open)
        {
            _notice = (name, key, argument);
            this.Notice = this.NoticeText(name, key, argument);
        }
        else
        {
            _late(this.NoticeText(name, key, argument));
        }
    }

    private string NoticeText(string name, string key, string argument)
    {
        string text = argument.Length == 0 ? _loc.Get(key) : _loc.Format(key, argument);
        return name.Length == 0 ? text : _loc.Format("CustomerNoticeFormat", name, text);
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

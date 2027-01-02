// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Contracts.Omnichannel.Deals;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Text;
using Nx.UI.Core.Text.Search;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Common;
using Nx.UI.ViewModels.Workspace.Omnichannel.CustomerCare;

namespace Nx.UI.ViewModels.Workspace.Customers;

/// <summary>
/// The customers in care, as a board of the steps or as a list. It reads and listens only while the customers section is
/// on screen. Every read belongs to one set of filters; an answer to an older set is dropped, and a deal or a task pushed
/// while a read was under way wins over what the read answers. Nothing about a customer is stored on the device.
///
/// The rows stand in buckets: the list is one, and the board has one for each step (<see cref="CustomerBuckets"/>). Each
/// pages by itself; everything else, the pushes, the clock and the writes, is the same for both. The totals and the clock
/// are <see cref="CustomerTotalsReader"/>'s.
/// </summary>
public sealed partial class CustomerListViewModel : ObservableObject, IDisposable
{
    private readonly IWorkspaceSession _session;
    private readonly ICustomerCareClient _client;
    private readonly IUIDispatcher _dispatcher;
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly WorkspaceNavigationViewModel _navigation;
    private readonly CustomerStageCatalog _stages;
    private readonly Func<OmnichannelPermissionSet> _permissions;
    private readonly Func<Guid, ConversationRoomItem?> _room;
    private readonly Action<Guid, Action<byte[]>> _requestAvatar;
    private readonly Action<string> _late;
    private readonly CustomerTotalsReader _reader;
    private readonly List<IDisposable> _subscriptions = [];
    private readonly CustomerBuckets _buckets;

    // The board waits for the pipelines: there is no column yet to wait in.
    private readonly LoadingPlaceholder _columnsWait;
    private readonly MemberNameLookup _names;

    // Contacts with a write under way, here or on the card: neither lets a second one out.
    private readonly CustomerWrites _writes;

    private int _generation;

    // The pipeline the rows on screen were asked for.
    private Guid _scope;

    private CustomerListFilter _filter = CustomerListFilter.All;
    private Guid _stageId;
    private bool? _mineChosen;
    private bool _mine;
    private bool? _boardChosen;
    private bool _book;
    private bool _open;
    private bool _disposed;
    private (Guid ContactId, string Name, CustomerTask Task)? _rescheduled;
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
        CustomerWrites writes)
    {
        _writes = writes;
        _session = session;
        _client = session.CustomerCareClient;
        _names = new MemberNameLookup(_client);
        _names.Changed += this.OnNamesRead;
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
        _buckets = new CustomerBuckets(
            time, dispatcher.Post, this.ShowState, this.Me, () => this.IsBoard, () => (_filter, _mine, _scope),
            _stages.PipelineOf, this.Show, this.OnRowTaken);
        _reader = new CustomerTotalsReader(
            _client, time, dispatcher.Post, () => _open, () => this.Request(Guid.Empty), this.RowsGiveNextDue, _buckets.FirstDue);
        _reader.Read += this.OnTotalsRead;
        _reader.Asked += this.ReadStale;
        _reader.BoundaryPassed += this.OnBoundaryPassed;
        _columnsWait = new LoadingPlaceholder(time, dispatcher.Post);
        _columnsWait.PropertyChanged += (_, _) => this.ShowState();
        this.TaskForm = new CustomerTaskFormViewModel(session.MemberDirectory, localization, time, this.RescheduleToAsync, this.IsReplyClosedAt);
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
            writes,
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
    public ObservableRangeList<CustomerRowViewModel> Rows => _buckets.List.Rows;

    /// <summary>The list as one bucket.</summary>
    public CustomerColumnViewModel List => _buckets.List;

    /// <summary>The columns of the board, one for each shown step.</summary>
    public ObservableRangeList<CustomerColumnViewModel> Columns => _buckets.Columns;

    /// <summary>The column a phone shows.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedStepColumn))]
    [NotifyPropertyChangedFor(nameof(SelectedClosedColumn))]
    public partial CustomerBoardColumnViewModel? SelectedColumn { get; private set; }

    /// <summary>The step a phone shows; null while it shows a closing column.</summary>
    public CustomerColumnViewModel? SelectedStepColumn => this.SelectedColumn as CustomerColumnViewModel;

    /// <summary>The closing column a phone shows; null while it shows a step.</summary>
    public ClosedDealsColumnViewModel? SelectedClosedColumn => this.SelectedColumn as ClosedDealsColumnViewModel;

    /// <summary>The four filters.</summary>
    public IReadOnlyList<CustomerFilterChipViewModel> Chips { get; }

    /// <summary>All steps, then one choice for each step.</summary>
    public ObservableRangeList<CustomerStageOptionViewModel> Steps { get; } = [];

    /// <summary>True when the member may read customer conversations, so that the section is there.</summary>
    public bool IsAvailable => _permissions().CanRead;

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
    public string TitleText => _loc.CustomerSectionTitle;

    /// <summary>Text of the switch's first part.</summary>
    public string BoardText => _loc.CustomerViewBoard;

    /// <summary>Text of the switch's second part.</summary>
    public string ListText => _loc.CustomerViewList;

    /// <summary>Text of the switch's third part.</summary>
    public string BookText => _loc.CustomerViewBook;

    /// <summary>Name of the step line of a phone.</summary>
    public string StepsName => _loc.CustomerStepsName;

    /// <summary>Name of the list for a screen reader.</summary>
    public string ListName => _loc.CustomerViewName;

    /// <summary>Text of the "mine" choice.</summary>
    public string MineText => _loc.CustomerMineOnly;

    /// <summary>Text while loading.</summary>
    public string LoadingText => _loc.CustomerLoading;

    /// <summary>Title with nothing in care.</summary>
    public string EmptyText => _loc.CustomerEmpty;

    /// <summary>How a customer gets on the list.</summary>
    public string EmptyHint => _loc.CustomerEmptyHint;

    /// <summary>Text when the filters leave nothing.</summary>
    public string NothingText => _loc.CustomerNothingForFilter;

    /// <summary>Text when the server refused.</summary>
    public string RefusedText => _loc.CustomerRefused;

    /// <summary>Text without a connection.</summary>
    public string OfflineText => _loc.CustomerOffline;

    /// <summary>Text of the action that moves a card to <paramref name="column"/>.</summary>
    public string MoveToText(CustomerBoardColumnViewModel column)
    {
        ArgumentNullException.ThrowIfNull(column);
        return _loc.Format(nameof(LocalizationService.CustomerMoveToFormat), column.Name);
    }

    /// <summary>Text of the finish action.</summary>
    public string DoneText => _loc.CustomerDone;

    /// <summary>Text of the move action.</summary>
    public string RescheduleText => _loc.CustomerReschedule;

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
            foreach (CustomerColumnViewModel bucket in _buckets.Shown)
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
        _reader.Unhear(conversationId);
        foreach (CustomerColumnViewModel bucket in _buckets.All)
        {
            bucket.Screen.RemoveOld(r => r.ConversationId == conversationId);
        }

        if (_open && _buckets.Rows.FirstOrDefault(r => r.ConversationId == conversationId) is { } row)
        {
            _buckets.Remove(row);
            _reader.Ask();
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
            if (_open && _buckets.Shown.Any(static b => b.IsReading))
            {
                _generation++;
                _readAfterLock = true;
                foreach (CustomerColumnViewModel bucket in _buckets.Shown)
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
        foreach (CustomerColumnViewModel bucket in _buckets.All)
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
        _reader.Dispose();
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
    private void ChooseChip(CustomerFilterChipViewModel? chip)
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
    private void ChooseStep(CustomerStageOptionViewModel? step)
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
        => column is ClosedDealsColumnViewModel closed
            ? this.Closed.LoadMoreAsync(closed)
            : this.LoadMoreOfAsync(column as CustomerColumnViewModel ?? _buckets.List);

    private async Task LoadMoreOfAsync(CustomerColumnViewModel bucket)
    {
        // After a failure only a retry asks again, or every layout pass would.
        if (!_open || bucket.IsReading || bucket.IsLoadingMore || bucket.Next is null || bucket.Failure is not null
            || !_buckets.Shown.Contains(bucket))
        {
            return;
        }

        bucket.IsLoadingMore = true;
        int generation = _generation;
        long since = _buckets.Sequence;
        CustomerListPage page = await this.ReadPageAsync(bucket.StageId, bucket.Next).ConfigureAwait(true);
        if (generation != _generation)
        {
            return;
        }

        bucket.IsLoadingMore = false;
        if (page.Status != OpStatus.Ok)
        {
            bucket.Failure = page.Status;
            this.ShowState();
            return;
        }

        _buckets.Append(bucket, page, since);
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
            new(row.Initials, row.ColorIndex, row.AvatarBytes, row.ChannelBadgeText, row.StageName, row.StageColorArgb, row.Deal?.Outcome == DealOutcome.Open));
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
            || _stages.Find(stageId) is not { IsArchived: false })
        {
            return;
        }

        Guid from = _stages.PipelineOf(deal.StageId);
        Guid into = _stages.PipelineOf(stageId);

        CustomerDeal moved = deal with { StageId = stageId };
        CustomerDealWriteOutcome? answer = await _writes
            .TryDealAsync(row.ContactId, () => _client.MoveDealAsync(deal.DealId, deal.Version, stageId), () =>
            {
                this.DismissNotice();
                _buckets.StartMove(row, moved);
                this.AfterRowsChanged();
            })
            .ConfigureAwait(true);
        if (answer is null)
        {
            this.Tell(row.Name, nameof(LocalizationService.CareBusy));
            return;
        }

        _buckets.EndMove(row.ContactId);
        if (_disposed)
        {
            return;
        }

        if (answer.Status != OpStatus.Ok)
        {
            this.Tell(row.Name, CustomerWrites.RefusalKey(answer.Status));
        }
        else if (from != into && _stages.Pipeline(into) is { } pipeline)
        {
            // The card goes to another board: that is said, and is not an error.
            this.Tell(row.Name, nameof(LocalizationService.CustomerMovedToPipelineFormat), pipeline.Name);
        }

        // The rows may have been read again meanwhile, and a push may have replaced the deal that was moved.
        if (_open && _buckets.Find(row.ContactId) is { } held)
        {
            if (ReferenceEquals(held.Deal, moved))
            {
                held.Deal = deal;
            }

            if (answer.Deal is { } now)
            {
                held.ApplyDeal(now);
            }

            _buckets.Refit(held);
        }
        else if (_open && answer.Status != OpStatus.Ok)
        {
            _ = this.RefreshAsync(keepTail: true);
        }

        if (answer.Deal is { } moved2)
        {
            this.AfterDealElsewhere(moved2);
        }

        _reader.Ask();
        this.AfterRowsChanged();
    }

    /// <summary>The steps a card can be moved to in other pipelines: the first of each the member may use.</summary>
    public IReadOnlyList<CustomerPipelineTarget> PipelineTargets(CustomerRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return this.CanMove && row.Deal is { } deal ? CustomerPipelineTarget.For(_stages, deal.StageId) : [];
    }

    /// <summary>Text of the menu that moves a card to another pipeline.</summary>
    public string ChangePipelineText => _loc.CustomerChangePipeline;

    /// <summary>Text of the action that opens a closed deal again.</summary>
    public string ReopenText => _loc.CustomerReopen;

    /// <summary>Asks the amount or the reason: the card stays where it is until that is answered.</summary>
    [RelayCommand]
    private void CloseCard(DealCloseRequest? close)
    {
        if (close is not { Row: { IsOld: false, Deal: { } deal } row } || !this.CanMove)
        {
            return;
        }

        this.DismissNotice();
        this.Closing.Open(close.Outcome, row.ContactId, row.ConversationId, row.Name, deal);
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task ReopenCardAsync(DealReopenRequest? reopen)
    {
        if (reopen is not { Card: { IsOld: false } card } || !this.CanMove)
        {
            return;
        }

        CustomerDeal closed = card.Deal;
        Guid pipeline = _stages.PipelineOf(closed.StageId);

        // The drop may have named another step of the same pipeline: the deal is moved there under the same mark.
        CustomerDealWriteOutcome? moved = null;
        CustomerDealWriteOutcome? answer = await _writes
            .TryDealAsync(
                card.ContactId,
                async () =>
                {
                    CustomerDealWriteOutcome reopened = await _client.ReopenDealAsync(closed.DealId, closed.Version).ConfigureAwait(true);
                    if (!_disposed && reopened is { Status: OpStatus.Ok, Deal: { } open } && _stages.PipelineOf(open.StageId) == pipeline
                        && reopen.StageId != Guid.Empty && reopen.StageId != open.StageId)
                    {
                        this.OnOwnDeal(open);
                        moved = await SessionCallGuard
                            .RunAsync(
                                () => _client.MoveDealAsync(open.DealId, open.Version, reopen.StageId),
                                new CustomerDealWriteOutcome(OpStatus.Unavailable, null))
                            .ConfigureAwait(true);
                    }

                    return reopened;
                },
                this.DismissNotice)
            .ConfigureAwait(true);
        if (answer is null)
        {
            this.Tell(card.Name, nameof(LocalizationService.CareBusy));
            return;
        }

        if (_disposed)
        {
            return;
        }

        if (moved is not null)
        {
            if (moved.Deal is { } now)
            {
                this.OnOwnDeal(now);
            }

            if (moved.Status != OpStatus.Ok)
            {
                this.Tell(card.Name, nameof(LocalizationService.CustomerReopenedNotMoved));
            }
        }
        else if (answer.Status == OpStatus.Ok && answer.Deal is { } open)
        {
            this.OnOwnDeal(open);
            if (_stages.PipelineOf(open.StageId) != pipeline)
            {
                // Its pipeline was archived: the server put it into the default one, where no step of the drop is.
                this.Tell(card.Name, nameof(LocalizationService.CustomerReopenedElsewhereFormat), _stages.Pipeline(_stages.PipelineOf(open.StageId))?.Name ?? string.Empty);
            }
        }
        else if (answer.Status == OpStatus.Conflict)
        {
            // The customer has an open deal again; it never takes the place of this closed one.
            this.Tell(card.Name, nameof(LocalizationService.CustomerAlreadyInCare));
        }
        else
        {
            this.Tell(card.Name, CustomerWrites.RefusalKey(answer.Status));
            if (answer.Deal is { } now)
            {
                this.OnOwnDeal(now);
            }
        }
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
    private Task MoveToAsync(DealMoveRequest? move) => move is null ? Task.CompletedTask : this.MoveAsync(move.Row, move.StageId);

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task FinishAsync(CustomerRowViewModel? row)
    {
        if (row is not { IsOld: false, NextTask: { } task } || !_permissions().CanHandle)
        {
            return;
        }

        long since = _buckets.Sequence;
        CustomerTaskWriteOutcome? answer = await _writes
            .TryTaskAsync(row.ContactId, () => _client.FinishTaskAsync(task), this.DismissNotice)
            .ConfigureAwait(true);
        if (answer is null)
        {
            this.Tell(row.Name, nameof(LocalizationService.CareBusy));
            return;
        }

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
        this.RescheduleTitle = _loc.Format(nameof(LocalizationService.CustomerRescheduleTitleFormat), row.Name);
        this.TaskForm.Close();
        this.TaskForm.Open(canChooseMember: false, preset: task.DueAtUtc > _time.GetUtcNow() ? task.DueAtUtc : null);

        // Only the time changes: the kind, the note and the member of the task go along.
        this.TaskForm.Note = task.Note;
        this.TaskForm.ChooseKindCommand.Execute(this.TaskForm.Kinds.FirstOrDefault(k => k.Value.Equals(task.Kind)));
        this.TaskForm.ChooseMemberCommand.Execute(
            task.MemberId == Guid.Empty || task.MemberId == this.Me
                ? null
                : new ConversationMemberItem { MemberId = task.MemberId, DisplayName = _names.NameOf(task.MemberId) });
    }

    private async Task RescheduleToAsync(CustomerTaskDraft draft)
    {
        // The row may have left the list since the form opened; the task is still the one to move.
        if (_rescheduled is not { } held)
        {
            return;
        }

        long since = _buckets.Sequence;
        CustomerTaskWriteOutcome? answer = await _writes
            .TryTaskAsync(
                held.ContactId,
                () => held.Task.ConversationId == Guid.Empty
                    ? _client.SetContactTaskAsync(held.ContactId, draft)
                    : _client.SetTaskAsync(held.Task.ConversationId, draft),
                this.DismissNotice)
            .ConfigureAwait(true);
        if (answer is null)
        {
            this.Tell(held.Name, nameof(LocalizationService.CareBusy));
            return;
        }

        // A refused time stays in the form; a form moved to another customer meanwhile is left alone.
        if (answer.Status == OpStatus.Ok && _rescheduled?.ContactId == held.ContactId)
        {
            _rescheduled = null;
            this.TaskForm.Close();
        }

        this.Settle(held.ContactId, held.Name, answer, since);
    }

    // What became of a write: the row takes the server's task, or the refusal is said and the task is read again.
    private void Settle(Guid contactId, string name, CustomerTaskWriteOutcome answer, long since)
    {
        if (_disposed)
        {
            return;
        }

        if (answer.Status != OpStatus.Ok)
        {
            this.Tell(name, CustomerWrites.RefusalKey(answer.Status));
            _ = this.ReadTaskAsync(contactId);
            return;
        }

        // A push that came after the write was sent is newer than its answer.
        if (_open && !_buckets.IsTaskNewerThan(contactId, since))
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
        long since = _buckets.Sequence;
        CustomerTasks tasks = await SessionCallGuard
            .RunAsync(() => _client.LoadTasksAsync(contactId), new CustomerTasks(OpStatus.Unavailable, null, []))
            .ConfigureAwait(true);
        if (generation == _generation && tasks.Status == OpStatus.Ok && !_buckets.IsTaskNewerThan(contactId, since))
        {
            this.TakeTask(contactId, tasks.Open);
        }
    }

    private void TakeTask(Guid contactId, CustomerTask? task)
    {
        _buckets.TakeTask(contactId, task);
        _reader.Ask();
        this.AfterRowsChanged();
    }

    private void OnTaskPush(Guid contactId, CustomerTask? task)
    {
        if (!_open)
        {
            return;
        }

        this.CloseStaleForm(contactId, task);
        if (task is not null)
        {
            _reader.NoteDue(task.DueAtUtc);
        }

        this.TakeTask(contactId, task);
    }

    // A colleague finished or moved the task under the form: saving it would bring the old one back.
    private void CloseStaleForm(Guid contactId, CustomerTask? task)
    {
        if (_rescheduled is { } held && held.ContactId == contactId && !_writes.IsBusy(contactId) && this.TaskForm.IsOpen
            && (task is null || task.TaskId != held.Task.TaskId || task.Version != held.Task.Version))
        {
            _rescheduled = null;
            this.TaskForm.Close();
            this.Tell(held.Name, nameof(LocalizationService.CareStale));
        }
    }

    private void OnDealPush(CustomerDeal deal)
    {
        if (!_open)
        {
            return;
        }

        this.Closing.OnDeal(deal);
        _buckets.TakeDeal(deal);
        this.AfterDealElsewhere(deal);
        _reader.Ask();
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

        _buckets.MarkStale(deal);
    }

    private void ReadStale()
    {
        foreach (CustomerColumnViewModel bucket in _buckets.TakeStale())
        {
            bucket.IsReading = true;
            _ = this.ReadBucketAsync(bucket, _generation, _buckets.Sequence, keepTail: true, atLeast: 0);
        }

        this.Closed.ReadStale();
    }

    private void OnConversationPushed(ConversationRoomItem room)
    {
        if (_open && room.Section == WorkspaceSection.Omnichannel)
        {
            _ = _stages.Find(room.OpenDealStageId);
            _reader.Hear(room);
        }
    }

    private void OnConversationPushedOffThread(ConversationRoomItem room) => _dispatcher.Post(() => this.OnConversationPushed(room));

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
            _reader.OnClock();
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
        _reader.UnhearAll();
        _subscriptions.Add(_client.SubscribeDealChanged(deal => _dispatcher.Post(() => this.OnDealPush(deal))));
        _subscriptions.Add(_client.SubscribeTaskChanged((contact, task) => _dispatcher.Post(() => this.OnTaskPush(contact, task))));
        _session.CustomerConversations.OmnichannelConversationChanged += this.OnConversationPushedOffThread;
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
        foreach (CustomerColumnViewModel bucket in _buckets.Shown)
        {
            bucket.StopReading();
        }

        this.StopWaiting();
        foreach (IDisposable subscription in _subscriptions)
        {
            subscription.Dispose();
        }

        _session.CustomerConversations.OmnichannelConversationChanged -= this.OnConversationPushedOffThread;
        _subscriptions.Clear();
        _buckets.ClearStale();
        this.Closed.Stop();
        this.Closing.Close();
        this.Chooser.Release();
        _buckets.ForgetPushed();
        _reader.Stop();
        _rescheduled = null;
        this.TaskForm.Close();
    }

    private void Forget()
    {
        _generation++;
        _reader.Forget();
        this.Closed.Clear();
        _columnsWait.Stop();
        this.Closing.Close();
        this.Pipelines.Close();
        this.Record.Close();
        _buckets.Clear(keep: false);
        _buckets.ForgetPushed();
        _rescheduled = null;
        this.TaskForm.Close();
        this.DismissNotice();
        _names.Forget();
        this.Chooser.Forget();
        this.ShowChips();
        this.ShowState();
    }

    private void ChangeMine(bool keep = true)
    {
        _mine = _mineChosen ?? this.MineByDefault;
        _reader.Drop();
        this.OnPropertyChanged(nameof(this.IsMineOnly));
        this.StartOver(keep);
    }

    // Other filters: the rows of the old ones leave the state at once, and their answers never land. With keep they
    // stay on screen, only to be looked at, until the answer or the placeholder takes their place.
    private void StartOver(bool keep)
    {
        keep &= _open;
        _generation++;
        _buckets.Clear(keep);
        this.Closed.Clear(keep && this.IsBoard);
        this.Closing.Close();
        _rescheduled = null;
        this.TaskForm.Close();
        _buckets.ClearStale();
        // A pipeline that is no longer listed stays on the board until the member leaves it.
        if (!this.IsBoard)
        {
            this.Chooser.Release();
        }

        Guid scope = this.Chooser.Scope(this.IsBoard);
        if (scope != _scope)
        {
            _scope = scope;
            _reader.Drop();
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
        return SessionCallGuard.RunAsync(
            () => _client.LoadCustomersAsync(request, after),
            new CustomerListPage(OpStatus.Unavailable, [], null));
    }

    // One column for each step a new deal can stand on in the shown pipeline, or for the chosen one; then the closing ones.
    private void BuildColumns()
    {
        _buckets.List.StageId = _stageId;
        List<CustomerColumnViewModel> columns = [];
        if (this.IsBoard)
        {
            CustomerPipeline? pipeline = _stages.Pipeline(this.Chooser.BoardPipeline);
            foreach (CustomerDealStage stage in CustomerStageCatalog.StagesOf(pipeline).Where(s => _stageId == Guid.Empty || s.StageId == _stageId))
            {
                CustomerColumnViewModel column = this.Columns.FirstOrDefault(c => c.StageId == stage.StageId) ?? _buckets.NewColumn(stage.StageId);
                column.Name = stage.Name;
                column.ColorArgb = stage.ColorArgb;
                columns.Add(column);
            }

            if (_open)
            {
                this.Chooser.Hold();
            }
        }

        foreach (CustomerColumnViewModel gone in this.Columns.Except(columns).ToArray())
        {
            foreach (CustomerRowViewModel row in gone.Rows.ToArray())
            {
                _buckets.Remove(row);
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

    private void ShowColumns()
    {
        foreach (CustomerColumnViewModel column in this.Columns)
        {
            // The totals count without the chips; under one, the cards say what there is.
            int? total = _reader.Totals is null || _filter != CustomerListFilter.All
                ? null
                : _reader.Totals.Stages.FirstOrDefault(s => s.StageId == column.StageId)?.OpenDeals ?? 0;
            column.CountText = total is { } n
                ? n.ToString(CultureInfo.CurrentCulture)
                : column.IsLoaded
                    ? column.Rows.Count.ToString(CultureInfo.CurrentCulture) + (column.Next is null ? string.Empty : "+")
                    : string.Empty;
            column.AccessibleName = column.CountText.Length == 0
                ? column.Name
                : _loc.Format(nameof(LocalizationService.CustomerChipNameFormat), column.Name, column.CountText);
        }

        foreach (ClosedDealsColumnViewModel column in this.Closed.Columns)
        {
            int? total = _reader.Totals is null ? null : column.Outcome == DealOutcome.Won ? _reader.Totals.Won : _reader.Totals.Lost;
            column.CountText = total?.ToString(CultureInfo.CurrentCulture) ?? string.Empty;
            column.AccessibleName = total is { } n
                ? _loc.Format(nameof(LocalizationService.CustomerChipNameFormat), column.Name, n) + ", " + column.PeriodText
                : column.Name + ", " + column.PeriodText;
        }

        this.ShowNoStep();
    }

    // Customers of other pipelines, or with a task and no deal, have no place on screen: the quiet line counts them.
    private void ShowNoStep()
    {
        int? count = null;
        CustomerTotals? totals = _reader.Totals;
        bool everywhere = _scope != Guid.Empty;
        if (_stageId == Guid.Empty && totals is not null)
        {
            if (everywhere)
            {
                count = _reader.EveryPipeline is { } all
                    ? _filter switch
                    {
                        CustomerListFilter.Overdue => all.Overdue - totals.Overdue,
                        CustomerListFilter.Today => all.Today - totals.Today,
                        CustomerListFilter.WithoutFollowUp => all.WithoutTask - totals.WithoutTask,
                        CustomerListFilter.All or _ => all.All - totals.All,
                    }
                    : null;
            }
            else if (this.IsBoard && _filter == CustomerListFilter.All)
            {
                count = totals.All - totals.Stages.Sum(static s => s.OpenDeals);
            }
            else if (this.IsBoard && _filter != CustomerListFilter.WithoutFollowUp
                && this.Columns.Count > 0 && this.Columns.All(static c => c.IsLoaded && c.Next is null))
            {
                count = (_filter == CustomerListFilter.Overdue ? totals.Overdue : totals.Today)
                    - this.Columns.Sum(static c => c.Rows.Count);
            }
        }

        this.OffersEveryPipeline = everywhere && count is > 0;
        this.NoStepText = count is > 0
            ? _loc.Format(everywhere ? nameof(LocalizationService.CustomerElsewhereFormat) : nameof(LocalizationService.CustomerNoStepFormat), count)
            : string.Empty;
    }

    // Reads the first page of each bucket and the totals. With keepTail the rows below that page stay, so the list does
    // not jump; with asMany, as many rows are read as the bucket held.
    private async Task RefreshAsync(bool keepTail, bool asMany = false)
    {
        int generation = ++_generation;
        long since = _buckets.Sequence;
        CustomerColumnViewModel[] buckets = [.. _buckets.Shown];
        foreach (CustomerColumnViewModel bucket in buckets)
        {
            bucket.IsReading = true;
            bucket.IsLoadingMore = false;
            if (!bucket.IsLoaded)
            {
                bucket.Screen.Begin();
            }
        }

        this.ShowState();
        _buckets.ClearStale();
        _reader.ReadNow();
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

        bucket.IsReading = false;
        if (page.Status != OpStatus.Ok)
        {
            bucket.Failure = page.Status;
            bucket.Screen.Stop();
            this.ShowState();
            return;
        }

        _buckets.Land(bucket, page with { Customers = read }, since, keepTail);

        // Without a push, after a reconnect, only this read says that the task under the form changed.
        foreach (CustomerListEntry entry in read)
        {
            if (_buckets.Find(entry.Key.ContactId) is { } row)
            {
                this.CloseStaleForm(row.ContactId, row.NextTask);
            }
        }

        this.AfterRowsChanged();
        _reader.AskNextDue();
        bucket.Screen.End();
    }

    // A row a page read: what it says, whether its record is open, and its picture.
    private void OnRowTaken(CustomerRowViewModel row)
    {
        row.IsRecordOpen = row.ContactId == this.Record.ContactId;
        this.Show(row);
        if (_room(row.ConversationId) is { AvatarObjectId: var picture } && picture != Guid.Empty)
        {
            _requestAvatar(picture, bytes => row.AvatarBytes = bytes);
        }
    }

    private void AfterRowsChanged()
    {
        this.ShowState();
        this.ShowColumns();
        _reader.ArmClock();
        this.AskNames();

        // Rows that left can leave too few to scroll, and then nothing else would ask for more.
        foreach (CustomerColumnViewModel bucket in _buckets.Shown.Where(static b => b.Rows.Count < 20 && b.Next is not null).ToArray())
        {
            _ = this.LoadMoreOfAsync(bucket);
        }
    }

    private void Show(CustomerRowViewModel row)
    {
        CustomerDeal? deal = row.Deal;
        CustomerDealStage? stage = deal is null ? null : _stages.Find(deal.StageId);
        row.HasStage = stage is not null;
        // Two pipelines may name a step alike.
        row.StageName = stage?.Name ?? string.Empty;
        row.PipelineName = stage is not null && this.IsList && _scope == Guid.Empty && this.Chooser.IsMulti
            ? _stages.Pipeline(_stages.PipelineOf(stage.StageId))?.Name ?? string.Empty
            : string.Empty;
        row.StageCaption = row.PipelineName.Length > 0 ? row.PipelineName + " · " + row.StageName : row.StageName;
        row.StageColorArgb = stage?.ColorArgb ?? 0;

        CustomerTask? task = row.NextTask;
        row.IsOverdue = task is not null && task.DueAtUtc <= _time.GetUtcNow();
        row.TaskText = task is null
            ? _loc.CustomerNoTask
            : CustomerCareText.Kind(task.Kind, _loc) + " · " + CustomerListText.Due(task.DueAtUtc, _time, _loc);
        row.HasActions = task is not null && _permissions().CanHandle;

        Guid other = row.IsAssignedTo(this.Me) || row.AssigneeIds.Count == 0 ? Guid.Empty : row.AssigneeIds[0];
        string name = _names.NameOf(other);
        row.HasAssignee = name.Length > 0;
        row.AssigneeInitials = row.HasAssignee ? VietnameseTextFolder.ExtractInitials(name) : string.Empty;
        row.AssigneeColorIndex = AvatarPalette.FromId(other);

        string channelKey = ChannelPresentationTable.For(row.ConversationId == Guid.Empty ? null : row.Channel).NameKey;
        row.AccessibleName = string.Join(", ", new[]
        {
            row.Name,
            channelKey.Length == 0 ? string.Empty : _loc.Get(channelKey),
            row.StageCaption,
            row.TaskText,
            row.HasAssignee ? _loc.Format(nameof(LocalizationService.CustomerAssignedFormat), name) : string.Empty,
        }.Where(static t => t.Length > 0));
    }

    private void ShowAll()
    {
        foreach (CustomerRowViewModel row in _buckets.Rows)
        {
            this.Show(row);
        }
    }

    private void AskNames()
    {
        if (_open)
        {
            _names.Ask(_buckets.Rows.SelectMany(static r => r.AssigneeIds).Where(id => id != this.Me));
        }
    }

    private void OnNamesRead()
    {
        if (!_disposed)
        {
            this.ShowAll();
            this.ShowChooser();
        }
    }

    private void OnTotalsRead()
    {
        // A step nobody knows stands in the totals: the pipelines are read again.
        foreach (CustomerStageTotal total in _reader.EveryPipeline!.Stages)
        {
            _ = _stages.Find(total.StageId);
        }

        this.ShowChooser();
        this.ShowChips();
        this.ShowSteps();
        this.ShowColumns();
        this.ShowState();
    }

    // The rows say when the next task of today passes only when they are ordered by time and hold one, or hold everybody.
    private bool RowsGiveNextDue()
        => !this.IsBoard && _stageId == Guid.Empty && _filter is CustomerListFilter.All or CustomerListFilter.Today
            && (_buckets.List.Next is null || this.Rows.Any(r => r.NextTask is { } task && task.DueAtUtc > _time.GetUtcNow()));

    private void OnBoundaryPassed()
    {
        foreach (CustomerRowViewModel row in _buckets.Rows.ToArray())
        {
            _buckets.Refit(row);
        }

        _reader.ArmClock();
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
            bool retired = _buckets.Rows.Any(r => r.Deal is { } deal && _stages.Retired.Contains(deal.StageId));
            int columns = this.Columns.Count(static c => c.IsLoaded);
            this.BuildColumns();

            // Archiving a step or a pipeline moves its open deals, and no push says so for each of them. A new step is
            // read too.
            if (_open && (retired || this.Columns.Count(static c => c.IsLoaded) < this.Columns.Count))
            {
                _ = this.RefreshAsync(keepTail: true);
            }
            else if (_open)
            {
                _reader.Ask();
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
            _reader.EveryPipeline,
            this.Me,
            _names.NameOf);
    }

    private void AskName(Guid memberId)
    {
        if (_open)
        {
            _names.Ask([memberId]);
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
            this.RescheduleTitle = _loc.Format(nameof(LocalizationService.CustomerRescheduleTitleFormat), held.Name);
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
        foreach (CustomerFilterChipViewModel chip in this.Chips)
        {
            (string key, int? count) = chip.Filter switch
            {
                CustomerListFilter.Overdue => (nameof(LocalizationService.CustomerChipOverdue), _reader.Totals?.Overdue),
                CustomerListFilter.Today => (nameof(LocalizationService.CustomerChipToday), _reader.Totals?.Today),
                CustomerListFilter.WithoutFollowUp => (nameof(LocalizationService.CustomerChipNoTask), _reader.Totals?.WithoutTask),
                CustomerListFilter.All or _ => (nameof(LocalizationService.CustomerChipAll), _reader.Totals?.All),
            };
            string text = _loc.Get(key);
            chip.IsSelected = chip.Filter == _filter;
            chip.Label = text;
            chip.CountText = count is { } n ? n.ToString(CultureInfo.CurrentCulture) : string.Empty;
            chip.AccessibleName = count is { } c ? _loc.Format(nameof(LocalizationService.CustomerChipNameFormat), text, c) : text;
        }
    }

    // The steps of the shown pipeline, or with all of them shown those of each under its name.
    private void ShowSteps()
    {
        List<CustomerStageOptionViewModel> steps = [new(Guid.Empty, _loc.CustomerAllSteps, 0, _stageId == Guid.Empty)];
        bool grouped = _scope == Guid.Empty && this.Chooser.IsMulti;
        IReadOnlyList<CustomerPipeline> pipelines = grouped
            ? _stages.Active
            : _stages.Pipeline(this.Chooser.BoardPipeline) is { } shown ? [shown] : [];
        foreach (CustomerPipeline pipeline in pipelines)
        {
            string group = grouped ? pipeline.Name : string.Empty;
            foreach (CustomerDealStage stage in CustomerStageCatalog.StagesOf(pipeline))
            {
                CustomerStageTotal? total = _reader.Totals?.Stages.FirstOrDefault(s => s.StageId == stage.StageId);
                // A sum of nothing is not written.
                string text = _reader.Totals is null
                    ? stage.Name
                    : total is { Amount: > 0 }
                        ? _loc.Format(nameof(LocalizationService.CustomerStepTotalFormat), stage.Name, total.OpenDeals, CustomerCareText.Money(total.Amount))
                        : _loc.Format(nameof(LocalizationService.CustomerStepCountFormat), stage.Name, total?.OpenDeals ?? 0);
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
            parts.Add(_loc.Get(_mine ? nameof(LocalizationService.CustomerMineOnly) : nameof(LocalizationService.CustomerEveryone)));
        }

        this.HasExtraFilter = parts.Count > 0;
        this.FilterText = parts.Count > 0 ? string.Join(" · ", parts) : _loc.CustomerFilterButton;
    }

    private void ShowState()
    {
        CustomerColumnViewModel[] buckets = [.. _buckets.Shown];
        bool none = buckets.All(static b => b.Rows.Count == 0);
        // Without any pipeline the board has no column to load, and no row its step: that is said, with the retry.
        OpStatus? failure = buckets.Select(static b => b.Failure).FirstOrDefault(static f => f is not null) ?? _stages.Failure;
        bool reading = buckets.Any(static b => b.IsReading || b.IsLoadingMore);
        bool loaded = buckets.Length > 0 && buckets.All(static b => b.IsLoaded);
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
        bool skeleton = !this.IsBoard ? _buckets.List.Screen.IsSkeleton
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

        foreach (CustomerRowViewModel row in _buckets.Rows)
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
        return name.Length == 0 ? text : _loc.Format(nameof(LocalizationService.CustomerNoticeFormat), name, text);
    }

    private bool IsReplyClosedAt(DateTimeOffset instant)
        => _rescheduled is { } held && (_room(held.Task.ConversationId)?.IsReplyWindowClosed(instant) ?? false);

}

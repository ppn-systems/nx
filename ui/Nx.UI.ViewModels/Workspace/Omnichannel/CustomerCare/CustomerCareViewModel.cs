// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Deals;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Common;
using Nx.UI.ViewModels.Workspace.Customers;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.Rooms.Details;

namespace Nx.UI.ViewModels.Workspace.Omnichannel.CustomerCare;

/// <summary>
/// The sales care card of the open customer: the step of the open deal, the next task, the need and the amount, the
/// outcome and the history. Every answer that arrives after another customer was opened is dropped.
/// </summary>
public sealed partial class CustomerCareViewModel : ObservableObject, IDisposable
{
    /// <summary>Longest need.</summary>
    public const int MaxNeedLength = 200;

    // The server answers with at most this many closed deals; a full answer may leave older ones out.
    private const int ClosedDealsPage = 20;

    private readonly ICustomerCareClient _client;
    private readonly IUIDispatcher _dispatcher;
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly ActiveRoomViewModel _room;
    private readonly Func<OmnichannelPermissionSet> _permissions;
    private readonly CustomerStageCatalog _stages;
    private readonly DeadlineTimer _clock;
    private readonly List<IDisposable> _subscriptions = [];
    private readonly List<CustomerDeal> _deals = [];
    private readonly List<CustomerTask> _finished = [];

    // Another customer on the card starts a new generation; an answer of an older one changes nothing.
    private int _generation;
    // Contacts with a write under way, here or in the customer list: neither lets a second one out.
    private readonly CustomerWrites _writes;

    // The deal an editor was opened on, with the version a save of it is checked against.
    private (Guid DealId, long Version)? _edited;

    // What was typed when a colleague took the editor away, for the next time it opens.
    private (string Need, string Amount)? _kept;

    // Raised by every task that arrives, so that a read asked for before it does not put an older one back.
    private int _taskChanges;
    private Guid _contactId;
    private Guid _conversationId;
    private Guid _pendingStageId;
    private string _noticeKey = string.Empty;
    private string _filledNeed = string.Empty;
    private string _filledAmount = string.Empty;
    private readonly CustomerAmountOffers _offers;

    // The pipeline chosen to open a deal in; empty = the preferred one.
    private Guid _openIn;
    private bool _isHistoryCut;
    private bool _disposed;

    internal CustomerCareViewModel(
        IWorkspaceSession session,
        IUIDispatcher dispatcher,
        LocalizationService localization,
        TimeProvider time,
        ActiveRoomViewModel room,
        CustomerStageCatalog stages,
        Func<OmnichannelPermissionSet> permissions,
        CustomerWrites writes)
    {
        _writes = writes;
        _client = session.CustomerCareClient;
        _dispatcher = dispatcher;
        _loc = localization;
        _time = time;
        _room = room;
        _stages = stages;
        _permissions = permissions;
        _offers = new CustomerAmountOffers(localization);
        _clock = new DeadlineTimer(time, dispatcher.Post, this.NextClockChange, this.Show, TimeSpan.FromHours(1));
        this.TaskForm = new CustomerTaskFormViewModel(
            session.MemberDirectory, localization, time, this.SaveTaskAsync, this.IsReplyClosedAt);
        _subscriptions.Add(_client.SubscribeDealChanged(deal => _dispatcher.Post(() => this.OnDealChanged(deal))));
        _subscriptions.Add(_client.SubscribeTaskChanged((contact, task) => _dispatcher.Post(() => this.OnTaskChanged(contact, task))));

        this.Waiting = new LoadingPlaceholder(time, dispatcher.Post);
        this.Waiting.PropertyChanged += (_, _) => this.OnPropertyChanged(nameof(this.IsHoldingLayout));
        _stages.Changed += this.OnStagesChanged;
        _loc.LocaleChanged += this.OnLocaleChanged;
        _room.PropertyChanged += this.OnRoomChanged;
        _room.DetailsDrawer.PropertyChanged += this.OnDrawerChanged;
    }

    /// <summary>The form of the next task.</summary>
    public CustomerTaskFormViewModel TaskForm { get; }

    /// <summary>The placeholder of the card while the customer is read.</summary>
    public LoadingPlaceholder Waiting { get; }

    /// <summary>True until the card can stand as it will: what is below it is not drawn yet, so it never jumps.</summary>
    public bool IsHoldingLayout => this.IsVisible && (this.Waiting.IsShown || (!this.IsLoaded && !this.HasLoadFailed));

    /// <summary>True when the card is there: one customer, and the member may read.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsHoldingLayout))]
    public partial bool IsVisible { get; private set; }

    /// <summary>True when the member may change things; otherwise the card only shows them.</summary>
    [ObservableProperty]
    public partial bool CanEdit { get; private set; }

    /// <summary>True once both reads of this customer answered.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsHoldingLayout))]
    public partial bool IsLoaded { get; private set; }

    /// <summary>True when a read got no usable answer.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsHoldingLayout))]
    public partial bool HasLoadFailed { get; private set; }

    /// <summary>The name of the step on the folded section's line; empty without an open deal.</summary>
    [ObservableProperty]
    public partial string FoldedStep { get; private set; } = string.Empty;

    /// <summary>The colour of that step.</summary>
    [ObservableProperty]
    public partial uint FoldedStepColor { get; private set; }

    /// <summary>The next task on that line while it is not overdue, with the separator after a step.</summary>
    [ObservableProperty]
    public partial string FoldedTask { get; private set; } = string.Empty;

    /// <summary>The next task on that line once it is overdue.</summary>
    [ObservableProperty]
    public partial string FoldedOverdueTask { get; private set; } = string.Empty;

    /// <summary>What a screen reader says for that line.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LineName))]
    public partial string FoldedName { get; private set; } = string.Empty;

    /// <summary>True when there is a step or a task to put on that line.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LineName))]
    public partial bool HasFoldedLine { get; private set; }

    /// <summary>What a screen reader says for the line beside a conversation.</summary>
    public string LineName => this.HasFoldedLine ? this.FoldedName : _loc.CustomerStartCare;

    /// <summary>Name of the pipeline of the open deal; empty while there is only one.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPipelineName))]
    public partial string PipelineName { get; private set; } = string.Empty;

    /// <summary>True when <see cref="PipelineName"/> is shown.</summary>
    public bool HasPipelineName => this.PipelineName.Length > 0;

    /// <summary>The other pipelines the open deal can be moved to.</summary>
    public ObservableRangeList<CustomerPipelineTarget> PipelineTargets { get; } = [];

    /// <summary>True when the open deal can change its pipeline.</summary>
    [ObservableProperty]
    public partial bool CanChangePipeline { get; private set; }

    /// <summary>Which pipeline "start care" will use; empty while there is only one.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOpenPipeline))]
    public partial string OpenPipelineText { get; private set; } = string.Empty;

    /// <summary>True when <see cref="OpenPipelineText"/> is shown.</summary>
    public bool HasOpenPipeline => this.OpenPipelineText.Length > 0;

    /// <summary>The pipelines a deal can be opened in, when there is a choice.</summary>
    public ObservableRangeList<CustomerPipelineTarget> OpenTargets { get; } = [];

    /// <summary>The pipeline the member looks at in the customers section; the workspace sets it.</summary>
    internal Func<Guid> PreferredPipeline { get; set; } = static () => Guid.Empty;

    /// <summary>The steps of the open deal.</summary>
    public ObservableRangeList<CustomerStageRow> Steps { get; } = [];

    /// <summary>True when the customer has an open deal.</summary>
    [ObservableProperty]
    public partial bool HasOpenDeal { get; private set; }

    /// <summary>True when a deal can be opened.</summary>
    [ObservableProperty]
    public partial bool OffersOpenDeal { get; private set; }

    /// <summary>The need of the open deal.</summary>
    [ObservableProperty]
    public partial string NeedText { get; private set; } = string.Empty;

    /// <summary>True when the need row is shown.</summary>
    [ObservableProperty]
    public partial bool ShowNeed { get; private set; }

    /// <summary>What the typed digits may mean, one tap each.</summary>
    public ObservableRangeList<CustomerAmountRow> AmountSuggestions => _offers.Rows;

    /// <summary>How often the customer bought; empty when not known or never.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBought))]
    public partial string BoughtText { get; private set; } = string.Empty;

    /// <summary>True when <see cref="BoughtText"/> is shown.</summary>
    public bool HasBought => this.BoughtText.Length > 0;

    /// <summary>True when the quiet "add need" row is shown.</summary>
    [ObservableProperty]
    public partial bool OffersNeed { get; private set; }

    /// <summary>True while the need and the amount are edited.</summary>
    [ObservableProperty]
    public partial bool IsEditingNeed { get; private set; }

    /// <summary>The need being typed.</summary>
    [ObservableProperty]
    public partial string NeedInput { get; set; } = string.Empty;

    /// <summary>The amount being typed, for the need editor and for an order.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmWonCommand))]
    public partial string AmountInput { get; set; } = string.Empty;

    /// <summary>True when the two outcome buttons are shown.</summary>
    [ObservableProperty]
    public partial bool OffersOutcome { get; private set; }

    /// <summary>True while the amount of an order is asked.</summary>
    [ObservableProperty]
    public partial bool IsWinning { get; private set; }

    /// <summary>True while the reason is asked.</summary>
    [ObservableProperty]
    public partial bool IsLosing { get; private set; }

    /// <summary>The five reasons.</summary>
    public ObservableRangeList<CustomerChoice> Reasons { get; } = [];

    /// <summary>The open task.</summary>
    [ObservableProperty]
    public partial CustomerTask? OpenTask { get; private set; }

    /// <summary>True when there is an open task.</summary>
    [ObservableProperty]
    public partial bool HasTask { get; private set; }

    /// <summary>True when the quiet "add task" row is shown.</summary>
    [ObservableProperty]
    public partial bool OffersTask { get; private set; }

    /// <summary>Kind and time of the open task.</summary>
    [ObservableProperty]
    public partial string TaskText { get; private set; } = string.Empty;

    /// <summary>True when the open task is past its time.</summary>
    [ObservableProperty]
    public partial bool IsTaskOverdue { get; private set; }

    /// <summary>What a screen reader says for the task row.</summary>
    [ObservableProperty]
    public partial string TaskName { get; private set; } = string.Empty;

    /// <summary>True when the open task is due after the platform stops accepting replies.</summary>
    [ObservableProperty]
    public partial bool IsTaskAfterReplyWindow { get; private set; }

    /// <summary>True while the history is open.</summary>
    [ObservableProperty]
    public partial bool IsHistoryOpen { get; private set; }

    /// <summary>Closed deals, then finished tasks.</summary>
    public ObservableRangeList<CustomerHistoryRow> History { get; } = [];

    /// <summary>One short line about the last write.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotice))]
    public partial string Notice { get; private set; } = string.Empty;

    /// <summary>True when <see cref="Notice"/> is shown.</summary>
    public bool HasNotice => this.Notice.Length > 0;

    // Read from the conversation itself: the reply window view follows a change of room later than this card does.
    private bool IsReplyClosedAt(DateTimeOffset instant) => _room.CurrentRoom?.IsReplyWindowClosed(instant) ?? false;

    private CustomerDeal? OpenDeal => _deals.Find(static d => d.Outcome == DealOutcome.Open);

    /// <summary>
    /// The customer of an open record, with the conversation of the record if the member sees one; <see langword="null"/>
    /// while the card follows the open conversation. The workspace sets it.
    /// </summary>
    internal Func<(Guid ContactId, Guid ConversationId)?> RecordCustomer { get; set; } = static () => null;

    /// <summary>
    /// Follows the customer of the open record, or else the open conversation, and the member's rights; loads when the
    /// customer is another one.
    /// </summary>
    internal void Follow()
    {
        if (_disposed)
        {
            return;
        }

        OmnichannelPermissionSet permissions = _permissions();
        (Guid ContactId, Guid ConversationId)? record = this.RecordCustomer();
        ConversationRoomItem? room = _room.CurrentRoom is { Section: WorkspaceSection.Omnichannel, IsGroup: false } open
            && (record is null || open.RoomId == record.Value.ConversationId) ? open : null;
        Guid contact = permissions.CanRead ? room?.ChannelContactId ?? record?.ContactId ?? Guid.Empty : Guid.Empty;
        _conversationId = room?.RoomId ?? Guid.Empty;
        this.CanEdit = permissions.CanHandle;
        if (contact == _contactId)
        {
            this.Show();
            return;
        }

        this.Reset();
        _contactId = contact;
        this.IsVisible = contact != Guid.Empty;
        if (this.IsVisible)
        {
            this.Show();
            _ = this.LoadAsync();
        }
    }

    /// <summary>Reads again: after a reconnect, pushes may have been missed. What is being typed stays.</summary>
    internal void Reload()
    {
        if (this.IsVisible)
        {
            _ = this.LoadAsync();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _disposed = true;
        this.Waiting.Close();
        _clock.Dispose();
        foreach (IDisposable subscription in _subscriptions)
        {
            subscription.Dispose();
        }

        _stages.Changed -= this.OnStagesChanged;
        _loc.LocaleChanged -= this.OnLocaleChanged;
        _room.PropertyChanged -= this.OnRoomChanged;
        _room.DetailsDrawer.PropertyChanged -= this.OnDrawerChanged;
        this.TaskForm.Close();
    }

    private void OnRoomChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ActiveRoomViewModel.ActiveRoomId) or nameof(ActiveRoomViewModel.IsOmnichannelRoom))
        {
            if (e.PropertyName == nameof(ActiveRoomViewModel.ActiveRoomId) && _room.ActiveRoomId != _conversationId)
            {
                // The draft stays for another conversation of the same customer; a reset drops it for another one.
                this.TaskForm.IsOpen = false;
            }

            this.Follow();
        }
    }

    // Folding the section leaves an editor or the task form without saving.
    private void OnDrawerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DetailsDrawerViewModel.IsCareExpanded) && !_room.DetailsDrawer.IsCareExpanded)
        {
            this.TaskForm.Close();
            this.CancelEditor();
        }
    }

    private void OnLocaleChanged()
    {
        this.Notice = _noticeKey.Length == 0 ? string.Empty : _loc.Get(_noticeKey);
        if (this.TaskForm.IsOpen)
        {
            this.TaskForm.Refill();
        }

        this.Show();
    }

    private void Reset()
    {
        _generation++;
        _deals.Clear();
        _finished.Clear();
        _pendingStageId = Guid.Empty;
        _openIn = Guid.Empty;
        this.OpenTask = null;
        this.Waiting.Stop();
        _edited = null;
        _kept = null;
        this.IsLoaded = false;
        this.HasLoadFailed = false;
        this.CloseEditors();
        this.NeedInput = _filledNeed = string.Empty;
        this.AmountInput = _filledAmount = string.Empty;
        this.IsHistoryOpen = false;
        this.SetNotice(string.Empty);
        this.TaskForm.Close();
    }

    private async Task LoadAsync()
    {
        int generation = _generation;
        Guid contact = _contactId;
        int taskChanges = _taskChanges;
        Dictionary<Guid, long> before = _deals.ToDictionary(static d => d.DealId, static d => d.Version);
        _stages.EnsureLoaded();
        if (!this.IsLoaded && !this.HasLoadFailed)
        {
            this.Waiting.Begin();
        }

        // Both are asked at once: one does not wait for the other.
        Task<CustomerDeals> dealsRead = SessionCallGuard
            .RunAsync(() => _client.LoadDealsAsync(contact), new CustomerDeals(OpStatus.Unavailable, []));
        Task<CustomerTasks> tasksRead = SessionCallGuard
            .RunAsync(() => _client.LoadTasksAsync(contact), new CustomerTasks(OpStatus.Unavailable, null, []));
        CustomerDeals deals = await dealsRead.ConfigureAwait(true);
        CustomerTasks tasks = await tasksRead.ConfigureAwait(true);
        if (generation != _generation || _disposed)
        {
            return;
        }

        bool ok = deals.Status == OpStatus.Ok && tasks.Status == OpStatus.Ok;
        if (ok)
        {
            this.TakeRead(deals.Deals, before);
            _finished.Clear();
            _finished.AddRange(tasks.Finished);
            if (taskChanges == _taskChanges)
            {
                this.OpenTask = tasks.Open;
            }

            this.IsLoaded = true;
            this.FollowInputs();
        }

        this.HasLoadFailed = !ok;
        this.Show();
        if (ok)
        {
            this.Waiting.End();
        }
        else
        {
            this.Waiting.Stop();
        }
    }

    // A deal pushed while the read was under way is newer than what the read answers.
    private void TakeRead(IReadOnlyList<CustomerDeal> read, Dictionary<Guid, long> before)
    {
        _isHistoryCut = read.Count(static d => d.Outcome != DealOutcome.Open) >= ClosedDealsPage;
        List<CustomerDeal> held = [.. _deals];
        _deals.Clear();
        _deals.AddRange(held.Where(h => read.All(r => r.DealId != h.DealId)
            && (!before.TryGetValue(h.DealId, out long version) || h.Version > version)));
        _deals.AddRange(read.Select(r => held.Find(h => h.DealId == r.DealId && h.Version > r.Version) ?? r));
    }

    private void OnDealChanged(CustomerDeal deal)
    {
        if (!_disposed && deal.ContactId == _contactId && this.IsVisible)
        {
            this.Apply(deal);
        }
    }

    private void OnTaskChanged(Guid contactId, CustomerTask? task)
    {
        if (_disposed || contactId != _contactId || !this.IsVisible)
        {
            return;
        }

        bool finished = this.OpenTask is not null && task?.TaskId != this.OpenTask.TaskId;
        _taskChanges++;
        this.OpenTask = task;
        this.Show();
        if (finished)
        {
            _ = this.LoadAsync();
        }
    }

    // Archiving a step moves its open deals to another one, and no push says so for each deal: read them again.
    private void OnStagesChanged()
    {
        if (this.OpenDeal is { } deal && _stages.Retired.Contains(deal.StageId))
        {
            _ = this.LoadAsync();
        }

        this.Show();
    }

    private void Apply(CustomerDeal deal)
    {
        int index = _deals.FindIndex(d => d.DealId == deal.DealId);
        if (index < 0)
        {
            _deals.Insert(0, deal);
        }
        else if (deal.Version >= _deals[index].Version)
        {
            _deals[index] = deal;
        }

        this.FollowInputs();
        this.Show();
    }

    // A field the agent has not typed in takes the new value; a typed one keeps what was typed.
    private void FollowInputs()
    {
        CustomerDeal? deal = this.OpenDeal;
        string need = deal?.Need ?? string.Empty;
        string amount = CustomerCareText.Amount(deal?.Amount);
        if (this.NeedInput == _filledNeed)
        {
            this.NeedInput = need;
        }

        if (this.AmountInput == _filledAmount)
        {
            this.AmountInput = amount;
        }

        _filledNeed = need;
        _filledAmount = amount;
    }

    private void Show()
    {
        if (_disposed)
        {
            return;
        }

        CustomerDeal? deal = this.OpenDeal;
        bool loaded = this.IsLoaded;
        this.HasOpenDeal = deal is not null;
        this.OffersOpenDeal = loaded && deal is null && this.CanEdit;
        this.DropLostEditor(deal);

        Guid current = _pendingStageId != Guid.Empty ? _pendingStageId : deal?.StageId ?? Guid.Empty;
        CustomerDealStage? held = deal is null ? null : _stages.Find(current);
        CustomerPipeline? pipeline = held is null ? null : _stages.Pipeline(_stages.PipelineOf(current));
        List<CustomerDealStage> stages = [.. CustomerStageCatalog.StagesOf(pipeline)];
        if (held is not null && stages.TrueForAll(s => s.StageId != current))
        {
            stages.Insert(0, held);
        }

        this.ShowPipelines(deal, pipeline);

        List<CustomerStageRow> rows = [.. stages.Select(s => new CustomerStageRow(
            s.StageId,
            s.Name,
            s.ColorArgb,
            s.StageId == current,
            _loc.Format(s.StageId == current ? nameof(LocalizationService.CareStepCurrentFormat) : nameof(LocalizationService.CareStepNameFormat), s.Name)))];

        // Unchanged steps keep their buttons, and with them the keyboard focus.
        if (!rows.SequenceEqual(this.Steps))
        {
            this.Steps.ReplaceAll(rows);
        }

        this.NeedText = deal?.Need ?? string.Empty;
        this.ShowNeed = this.NeedText.Length > 0 && !this.IsEditingNeed;
        this.OffersNeed = deal is not null && this.NeedText.Length == 0 && this.CanEdit && !this.IsEditingNeed;
        this.OffersOutcome = deal is not null && this.CanEdit && !this.IsEditingNeed && !this.IsWinning && !this.IsLosing;

        CustomerTask? task = this.OpenTask;
        DateTimeOffset now = _time.GetUtcNow();
        this.HasTask = task is not null;
        this.OffersTask = loaded && task is null && this.CanEdit;
        this.IsTaskOverdue = task is not null && task.DueAtUtc <= now;
        this.TaskText = task is null
            ? string.Empty
            : CustomerCareText.Kind(task.Kind, _loc) + " · " + CustomerCareText.Due(task.DueAtUtc, _time, _loc);
        this.TaskName = this.IsTaskOverdue ? _loc.CareTaskOverdueName + ", " + this.TaskText : this.TaskText;
        this.IsTaskAfterReplyWindow = task is not null && this.IsReplyClosedAt(task.DueAtUtc);
        this.ShowFoldedLine(rows.Find(static r => r.IsCurrent));
        this.ShowHistory();
        this.ShowBought();
        this.ShowSuggestions();
        _clock.Rearm();
    }

    // The name of the deal's pipeline, where else it can go, and where a new one would be opened.
    private void ShowPipelines(CustomerDeal? deal, CustomerPipeline? pipeline)
    {
        bool several = _stages.Active.Count > 1;
        this.PipelineName = several && pipeline is not null ? pipeline.Name : string.Empty;

        List<CustomerPipelineTarget> targets = deal is not null && this.CanEdit ? [.. CustomerPipelineTarget.For(_stages, deal.StageId)] : [];
        if (!targets.SequenceEqual(this.PipelineTargets))
        {
            this.PipelineTargets.ReplaceAll(targets);
        }

        this.CanChangePipeline = targets.Count > 0;

        CustomerPipeline? into = several && this.OffersOpenDeal ? this.OpeningPipeline() : null;
        this.OpenPipelineText = into is null ? string.Empty : _loc.Format(nameof(LocalizationService.CareOpenInFormat), into.Name);
        List<CustomerPipelineTarget> choices = into is null
            ? []
            : [.. CustomerPipelineTarget.For(_stages, Guid.Empty).Where(t => t.PipelineId != into.PipelineId)];
        if (!choices.SequenceEqual(this.OpenTargets))
        {
            this.OpenTargets.ReplaceAll(choices);
        }
    }

    // The chosen one, else the one looked at in the customers section, else the default, while each may be used.
    private CustomerPipeline? OpeningPipeline()
    {
        CustomerPipeline? Usable(Guid id) => _stages.IsListed(id) && _stages.Pipeline(id) is { CanUse: true, IsArchived: false } p ? p : null;
        return Usable(_openIn) ?? Usable(this.PreferredPipeline()) ?? Usable(_stages.Default?.PipelineId ?? Guid.Empty)
            ?? _stages.Active.FirstOrDefault(static p => p.CanUse);
    }

    [RelayCommand]
    private void ChooseOpenPipeline(CustomerPipelineTarget? target)
    {
        if (target is not null)
        {
            _openIn = target.PipelineId;
            this.Show();
        }
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task ChangePipelineAsync(CustomerPipelineTarget? target)
    {
        if (target is null || this.OpenDeal is not { } deal || !this.MayWrite())
        {
            return;
        }

        // The deal goes to the first step of the other pipeline with the move there is.
        _ = await this.WriteDealAsync(client => client.MoveDealAsync(deal.DealId, deal.Version, target.StageId), deal.Version)
            .ConfigureAwait(true);
    }

    // A colleague closed the deal under an editor, or the right to edit went: what was typed is kept, and said.
    private void DropLostEditor(CustomerDeal? deal)
    {
        bool editing = this.IsEditingNeed || this.IsWinning || this.IsLosing;
        bool lost = !this.CanEdit || deal is null || (_edited is { } edited && edited.DealId != deal.DealId);

        // While a write of this member is under way the deal may close because of it: its answer decides.
        if (!editing || !lost || _writes.IsBusy(_contactId))
        {
            return;
        }

        if (this.NeedInput != _filledNeed || this.AmountInput != _filledAmount)
        {
            _kept = (this.NeedInput, this.AmountInput);
        }

        this.CloseEditors();
        this.SetNotice(this.CanEdit ? nameof(LocalizationService.CareStale) : nameof(LocalizationService.CareForbidden));
    }

    private void ShowFoldedLine(CustomerStageRow? step)
    {
        string name = step?.Name ?? string.Empty;
        string separator = name.Length > 0 && this.HasTask ? " · " : string.Empty;
        this.FoldedStep = name;
        this.FoldedStepColor = step?.ColorArgb ?? 0;
        this.FoldedTask = this.HasTask && !this.IsTaskOverdue ? separator + this.TaskText : string.Empty;
        this.FoldedOverdueTask = this.IsTaskOverdue ? separator + this.TaskText : string.Empty;
        this.FoldedName = string.Join(", ", new[] { name, this.HasTask ? this.TaskName : string.Empty }.Where(static t => t.Length > 0));
        this.HasFoldedLine = this.FoldedName.Length > 0;
    }

    private void ShowBought()
    {
        int won = _deals.Count(static d => d.Outcome == DealOutcome.Won);
        bool cut = _isHistoryCut || _deals.Count(static d => d.Outcome != DealOutcome.Open) >= ClosedDealsPage;
        this.BoughtText = !this.IsLoaded || won == 0 || cut
            ? string.Empty
            : _loc.Format(nameof(LocalizationService.CareBoughtFormat), won);
    }

    private void ShowSuggestions() => _offers.Show(this.AmountInput, _filledAmount);

    partial void OnAmountInputChanged(string value) => this.ShowSuggestions();

    private void ShowHistory()
    {
        bool reopens = this.CanEdit && !this.HasOpenDeal;
        List<CustomerHistoryRow> rows = [];
        foreach (CustomerDeal deal in _deals.Where(static d => d.Outcome != DealOutcome.Open))
        {
            bool won = deal.Outcome == DealOutcome.Won;
            DateTime closed = TimeZoneInfo.ConvertTime(deal.ClosedAtUtc ?? default, _time.LocalTimeZone).DateTime;
            string amount = deal.Amount is { } value ? CustomerCareText.Money(value) : string.Empty;
            string[] detail =
            [
                won ? string.Empty : CustomerCareText.Reason(deal.LostReason, _loc),
                deal.Need,
                won ? string.Empty : amount,
            ];
            rows.Add(new CustomerHistoryRow(
                _loc.Format(won ? nameof(LocalizationService.CareHistoryWonFormat) : nameof(LocalizationService.CareHistoryLostFormat), closed),
                string.Join(" · ", detail.Where(static t => t.Length > 0)),
                reopens && deal.LostReason != DealLostReason.Merged ? deal : null,
                won ? amount : string.Empty,
                won && deal.Amount is { } bought ? _offers.Spoken(bought) : string.Empty));
        }

        foreach (CustomerTask task in _finished)
        {
            DateTime done = TimeZoneInfo.ConvertTime(task.DoneAtUtc ?? default, _time.LocalTimeZone).DateTime;
            rows.Add(new CustomerHistoryRow(
                _loc.Format(nameof(LocalizationService.CareHistoryTaskFormat), CustomerCareText.Kind(task.Kind, _loc), done), task.Note, null));
        }

        if (!rows.SequenceEqual(this.History))
        {
            this.History.ReplaceAll(rows);
        }
    }

    private DateTimeOffset? NextClockChange()
    {
        if (this.OpenTask is not { } task)
        {
            return null;
        }

        // Its time turns the row red; midnight turns "tomorrow" into "today".
        DateTimeOffset now = _time.GetUtcNow();
        DateTime midnight = DateTime.SpecifyKind(
            TimeZoneInfo.ConvertTime(now, _time.LocalTimeZone).Date.AddDays(1), DateTimeKind.Unspecified);
        DateTimeOffset tomorrow = _time.LocalTimeZone.IsInvalidTime(midnight)
            ? now.AddDays(1)
            : new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(midnight, _time.LocalTimeZone), TimeSpan.Zero);
        return task.DueAtUtc > now && task.DueAtUtc < tomorrow ? task.DueAtUtc : tomorrow;
    }

    private void SetNotice(string key)
    {
        _noticeKey = key;
        this.Notice = key.Length == 0 ? string.Empty : _loc.Get(key);
    }

    private void CloseEditors()
    {
        this.IsEditingNeed = false;
        this.IsWinning = false;
        this.IsLosing = false;
        _offers.Forget();
    }

    // Says why nothing happens while an earlier write for this customer is under way.
    private bool MayWrite()
    {
        if (!this.CanEdit)
        {
            return false;
        }

        if (_writes.IsBusy(_contactId))
        {
            this.SetNotice(nameof(LocalizationService.CareBusy));
            return false;
        }

        return true;
    }

    // One write at a time for a customer. A refusal keeps what was typed and takes the deal the server answered with.
    private async Task<bool> WriteDealAsync(
        Func<ICustomerCareClient, Task<CustomerDealWriteOutcome>> write, long sent = 0, Action? saved = null, string? conflict = null)
    {
        int generation = _generation;
        Guid contact = _contactId;
        if (!this.CanEdit)
        {
            return false;
        }

        CustomerDealWriteOutcome? answer = await _writes
            .TryDealAsync(contact, () => write(_client), () => this.SetNotice(string.Empty))
            .ConfigureAwait(true);
        if (answer is null)
        {
            this.SetNotice(nameof(LocalizationService.CareBusy));
            return false;
        }

        if (generation != _generation || _disposed)
        {
            this.ReadAgainIfBack(contact);
            return false;
        }

        _pendingStageId = Guid.Empty;
        bool ok = answer.Status == OpStatus.Ok;
        if (ok)
        {
            saved?.Invoke();
        }

        if (answer.Deal is { } deal)
        {
            // Our own write moves the editor's version on; a colleague's change does so only once it was said.
            if (_edited is { } edited && edited.DealId == deal.DealId && (!ok || edited.Version == sent))
            {
                _edited = (deal.DealId, deal.Version);
            }

            this.Apply(deal);
        }

        if (!ok)
        {
            this.SetNotice(answer.Status == OpStatus.Conflict && conflict is not null ? conflict : CustomerWrites.RefusalKey(answer.Status));
        }
        else if (_noticeKey == nameof(LocalizationService.CareBusy))
        {
            this.SetNotice(string.Empty);
        }

        this.Show();
        return ok;
    }

    private async Task<bool> WriteTaskAsync(Func<ICustomerCareClient, Task<CustomerTaskWriteOutcome>> write)
    {
        int generation = _generation;
        Guid contact = _contactId;
        if (!this.CanEdit)
        {
            return false;
        }

        CustomerTaskWriteOutcome? answer = await _writes
            .TryTaskAsync(contact, () => write(_client), () => this.SetNotice(string.Empty))
            .ConfigureAwait(true);
        if (answer is null)
        {
            this.SetNotice(nameof(LocalizationService.CareBusy));
            return false;
        }

        if (generation != _generation || _disposed)
        {
            this.ReadAgainIfBack(contact);
            return false;
        }

        if (answer.Status == OpStatus.Ok)
        {
            _taskChanges++;
            this.OpenTask = answer.Open;
            if (_noticeKey == nameof(LocalizationService.CareBusy))
            {
                this.SetNotice(string.Empty);
            }

            this.Show();
            return true;
        }

        this.SetNotice(CustomerWrites.RefusalKey(answer.Status));
        _ = this.LoadAsync();
        return false;
    }

    // The card left this customer and came back while the write ran: what it read may be from before.
    private void ReadAgainIfBack(Guid contact)
    {
        if (!_disposed && contact == _contactId && this.IsVisible)
        {
            _ = this.LoadAsync();
        }
    }

    /// <summary>A pasted amount that could not be taken as it is left the field alone.</summary>
    public void RefuseAmount() => this.SetNotice(nameof(LocalizationService.CareAmountRefused));

    [RelayCommand]
    private void UseAmount(CustomerAmountRow? row)
    {
        if (row is not null)
        {
            this.AmountInput = _offers.Pick(row);
        }
    }

    private async Task SaveTaskAsync(CustomerTaskDraft draft)
    {
        Guid contact = _contactId;
        Guid conversation = _conversationId;
        if (await this.WriteTaskAsync(client => conversation == Guid.Empty
                ? client.SetContactTaskAsync(contact, draft)
                : client.SetTaskAsync(conversation, draft)).ConfigureAwait(true))
        {
            this.TaskForm.Close();
        }
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task RetryAsync()
    {
        this.HasLoadFailed = false;
        return this.LoadAsync();
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task OpenNewDealAsync()
    {
        Guid contact = _contactId;
        Guid conversation = _conversationId;
        // With one pipeline the server's default is it.
        Guid pipeline = _stages.Active.Count > 1 ? this.OpeningPipeline()?.PipelineId ?? Guid.Empty : Guid.Empty;
        OpStatus status = OpStatus.Ok;
        _ = await this.WriteDealAsync(async client =>
        {
            CustomerDealWriteOutcome answer = await client.OpenDealAsync(contact, conversation, pipeline).ConfigureAwait(true);
            status = answer.Status;
            return answer;
        }).ConfigureAwait(true);
        if (pipeline == Guid.Empty || status is not (OpStatus.Forbidden or OpStatus.NotFound))
        {
            return;
        }

        // Archived or withdrawn meanwhile answers like a customer who is gone: the pipelines say which it was.
        await _stages.ReadAsync().ConfigureAwait(true);
        if (contact == _contactId && (!_stages.IsListed(pipeline) || _stages.Pipeline(pipeline) is not { CanUse: true, IsArchived: false }))
        {
            _openIn = Guid.Empty;
            this.SetNotice(nameof(LocalizationService.CarePipelineGone));
            this.Show();
        }
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task MoveAsync(CustomerStageRow? step)
    {
        if (step is null || step.IsCurrent || this.OpenDeal is not { } deal || !this.MayWrite())
        {
            return Task.CompletedTask;
        }

        // The tapped step fills at once; a refusal gives the old one back.
        _pendingStageId = step.StageId;
        this.Show();
        return this.WriteDealAsync(client => client.MoveDealAsync(deal.DealId, deal.Version, step.StageId), deal.Version);
    }

    [RelayCommand]
    private void EditNeed()
    {
        if (this.OpenDeal is null || !this.CanEdit)
        {
            return;
        }

        this.CloseEditors();
        _edited = (this.OpenDeal.DealId, this.OpenDeal.Version);
        _filledNeed = this.OpenDeal.Need;
        _filledAmount = CustomerCareText.Amount(this.OpenDeal.Amount);
        (this.NeedInput, this.AmountInput) = _kept ?? (_filledNeed, _filledAmount);
        _kept = null;
        this.IsEditingNeed = true;
        this.Show();
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task SaveNeedAsync()
    {
        if (this.OpenDeal is not { } deal || !this.IsEditingNeed || _edited is not { } edited)
        {
            return;
        }

        string need = this.NeedInput.Trim();
        long? amount = CustomerCareText.ParseAmount(this.AmountInput);
        _ = await this.WriteDealAsync(
            client => client.UpdateDealAsync(deal.DealId, edited.Version, need, amount),
            edited.Version,
            () =>
            {
                this.IsEditingNeed = false;
                _filledNeed = this.NeedInput;
                _filledAmount = this.AmountInput;
            }).ConfigureAwait(true);
    }

    [RelayCommand]
    private void CancelEditor()
    {
        _kept = null;
        this.CloseEditors();
        this.NeedInput = _filledNeed;
        this.AmountInput = _filledAmount;
        this.SetNotice(string.Empty);
        this.Show();
    }

    [RelayCommand]
    private void AskWon()
    {
        if (this.OpenDeal is not { } deal || !this.CanEdit)
        {
            return;
        }

        this.CloseEditors();
        _edited = (deal.DealId, deal.Version);
        _filledAmount = CustomerCareText.Amount(deal.Amount);
        this.AmountInput = _kept is { } kept && kept.Amount.Length > 0 ? kept.Amount : _filledAmount;
        this.IsWinning = true;
        this.Show();
    }

    private bool CanConfirmWon => CustomerCareText.ParseAmount(this.AmountInput) is not null;

    [RelayCommand(AllowConcurrentExecutions = true, CanExecute = nameof(CanConfirmWon))]
    private async Task ConfirmWonAsync()
    {
        if (this.OpenDeal is not { } deal || !this.IsWinning || _edited is not { } edited
            || CustomerCareText.ParseAmount(this.AmountInput) is not { } amount)
        {
            return;
        }

        _ = await this.WriteDealAsync(
            client => client.WinDealAsync(deal.DealId, edited.Version, amount),
            edited.Version,
            () =>
            {
                this.IsWinning = false;
                _filledAmount = this.AmountInput;
                _kept = null;
            }).ConfigureAwait(true);
    }

    [RelayCommand]
    private void AskLost()
    {
        if (this.OpenDeal is null || !this.CanEdit)
        {
            return;
        }

        this.CloseEditors();
        this.Reasons.ReplaceAll(_offers.Reasons());
        _edited = (this.OpenDeal.DealId, this.OpenDeal.Version);
        this.IsLosing = true;
        this.Show();
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task LoseAsync(CustomerChoice? reason)
    {
        if (reason?.Value is not DealLostReason why || this.OpenDeal is not { } deal || !this.IsLosing || _edited is not { } edited)
        {
            return;
        }

        if (await this.WriteDealAsync(
            client => client.LoseDealAsync(deal.DealId, edited.Version, why), edited.Version, () => this.IsLosing = false).ConfigureAwait(true))
        {
            if (why == DealLostReason.NotNow && _room.DetailsDrawer.IsCareExpanded)
            {
                this.TaskForm.Open(this.CanChooseMember, preset: this.TaskForm.MorningIn(CustomerAmountOffers.NotNowFollowUpDays));
            }
        }
    }

    private bool CanChooseMember => _permissions().CanAssign;

    [RelayCommand]
    private void AddTask()
    {
        if (this.CanEdit)
        {
            this.TaskForm.Open(this.CanChooseMember);
        }
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task FinishTaskAsync()
    {
        if (this.OpenTask is not { } task)
        {
            return;
        }

        if (await this.WriteTaskAsync(client => client.FinishTaskAsync(task)).ConfigureAwait(true))
        {
            if (_room.DetailsDrawer.IsCareExpanded)
            {
                this.TaskForm.Open(this.CanChooseMember, offeringNext: true);
            }

            await this.LoadAsync().ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private void ToggleHistory()
    {
        this.IsHistoryOpen = !this.IsHistoryOpen;
        this.Show();
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task ReopenAsync(CustomerHistoryRow? row)
        => row?.Deal is { } deal
            ? this.WriteDealAsync(client => client.ReopenDealAsync(deal.DealId, deal.Version), conflict: nameof(LocalizationService.CustomerAlreadyInCare))
            : Task.CompletedTask;
}

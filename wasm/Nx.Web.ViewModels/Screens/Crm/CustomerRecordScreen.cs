// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Contacts;
using Nx.Socket.Omnichannel.Conversations;
using Nx.Socket.Omnichannel.Customers;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.ViewModels.Screens.Crm;

/// <summary>The clients the record of a customer reads and writes with; null while not connected.</summary>
public sealed record CustomerRecordClients(
    IChannelContactSocketClient Contacts,
    ICustomerSocketClient Customers,
    IDealSocketClient Deals,
    IFollowUpSocketClient FollowUps,
    IConversationSocketClient Conversations,
    ITagSocketClient Tags);

/// <summary>
/// The record of one customer: name, phone, channel, who is in charge, tags, the open deal, the task and the history.
/// It reads no message and keeps no preview of one. Everything it holds is in memory and is dropped when the record is
/// left or the right to read it is lost. A write names the version it was made from, so a change by somebody else is
/// refused and shown.
/// </summary>
public sealed class CustomerRecordScreen : IDisposable
{
    /// <summary>Most pages of the list searched for the conversation of a customer.</summary>
    public const int PagesSearched = 20;

    /// <summary>Days ahead a task is offered after a deal lost for "not now".</summary>
    public const int NotNowDays = 30;

    private readonly Func<CustomerRecordClients?> _clients;
    private readonly Func<string, bool> _can;
    private readonly TimeProvider _time;
    private readonly Func<Guid, Guid>? _knownConversation;
    private readonly LoadSequence _sequence = new();
    private readonly ScreenCommand _command = new();
    private readonly ClientSubscription<IDealSocketClient> _dealPush;
    private readonly ClientSubscription<IDealSocketClient> _stagePush;
    private readonly ClientSubscription<IFollowUpSocketClient> _followUpPush;
    private readonly ClientSubscription<IChannelContactSocketClient> _contactPush;
    private List<DealSnapshot> _deals = [];
    private readonly ITimer _gather;
    private bool _gathering;
    private IReadOnlyList<TagSnapshot> _tags = [];
    private IReadOnlyList<Guid> _tagIds = [];
    private IReadOnlyList<FollowUpSnapshot> _finished = [];
    private DealSnapshot? _edited;
    private Guid _conversationId;
    private long _pushes;
    private int _generation;
    private bool _disposed;

    /// <summary>Initializes the screen.</summary>
    public CustomerRecordScreen(
        Func<CustomerRecordClients?> clients,
        MemberNames names,
        DealPipelineCatalog pipelines,
        Func<string, bool> can,
        TimeProvider time,
        Func<Guid, Guid>? knownConversation = null)
    {
        ArgumentNullException.ThrowIfNull(clients);
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(pipelines);
        ArgumentNullException.ThrowIfNull(can);
        ArgumentNullException.ThrowIfNull(time);
        _clients = clients;
        this.Names = names;
        this.Pipelines = pipelines;
        _can = can;
        _time = time;
        _knownConversation = knownConversation;
        _dealPush = new(client => client.SubscribeDealChanged(this.OnDealChanged));
        _stagePush = new(client => client.SubscribeDealStagesChanged(this.OnStagesChanged));
        _followUpPush = new(client => client.SubscribeFollowUpChanged(this.OnFollowUpChanged));
        _contactPush = new(client => client.SubscribeChannelContactChanged(this.OnContactChanged));
        _gather = time.CreateTimer(_ => _ = this.FlushAsync(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    /// <summary>Raised after a change that did not come from a call of the page.</summary>
    public event Action? Changed;

    /// <summary>Gets the names of the members in charge.</summary>
    public MemberNames Names { get; }

    /// <summary>Gets the pipelines and their steps.</summary>
    public DealPipelineCatalog Pipelines { get; }

    /// <summary>Gets the customer shown.</summary>
    public Guid ContactId { get; private set; }

    /// <summary>Gets a value indicating whether the record arrived.</summary>
    public bool IsLoaded { get; private set; }

    /// <summary>Gets a value indicating whether the record is being read.</summary>
    public bool IsLoading { get; private set; }

    /// <summary>Gets the localization key of why the record could not be read, or null.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>Gets the localization key of why the last write was refused, or null.</summary>
    public string? ActionErrorKey
    {
        get;
        private set
        {
            field = value;
            this.FieldInError = FormField.None;
        }
    }

    /// <summary>Gets the field <see cref="ActionErrorKey"/> is about.</summary>
    public FormField FieldInError { get; private set; }

    /// <summary>Gets the name of the customer.</summary>
    public string Name { get; private set; } = string.Empty;

    /// <summary>Gets the phone number as shown: masked until <see cref="ShowPhone"/>.</summary>
    public string Phone => this.IsPhoneShown ? _phone : CrmText.MaskPhone(_phone);

    private string _phone = string.Empty;

    /// <summary>Gets a value indicating whether the customer has a phone number.</summary>
    public bool HasPhone => _phone.Length > 0;

    /// <summary>Gets a value indicating whether the phone number was asked for.</summary>
    public bool IsPhoneShown { get; private set; }

    /// <summary>Gets the channel of the conversation, or null while no conversation is known.</summary>
    public ChannelKind? Channel { get; private set; }

    /// <summary>Gets who is in charge of the conversation.</summary>
    public IReadOnlyList<Guid> AssigneeMemberIds { get; private set; } = [];

    /// <summary>Gets the tags of the conversation.</summary>
    public IReadOnlyList<TagSnapshot> Tags => [.. _tags.Where(t => _tagIds.Contains(t.TagId))];

    /// <summary>Gets the open deal, or null.</summary>
    public DealSnapshot? Deal => _deals.Find(static d => d.Outcome == DealOutcome.Open);

    /// <summary>Gets the closed deals, the latest first.</summary>
    public IReadOnlyList<DealSnapshot> Closed => [.. _deals.Where(static d => d.Outcome != DealOutcome.Open).OrderByDescending(static d => d.ClosedAtUnixMs)];

    /// <summary>Gets the finished tasks.</summary>
    public IReadOnlyList<FollowUpSnapshot> Finished => _finished;

    /// <summary>Gets the open task, or null.</summary>
    public FollowUpSnapshot? OpenTask { get; private set; }

    /// <summary>Gets the pipeline the open deal is in, or null.</summary>
    public DealPipelineSnapshot? DealPipeline => this.Deal is { } deal ? this.Pipelines.FindByStage(deal.StageId) : null;

    /// <summary>
    /// Gets the steps the open deal can stand on: those in use of its pipeline, and its own when that is archived.
    /// </summary>
    public IReadOnlyList<DealStageSnapshot> Stages
        => this.DealPipeline is { } pipeline
            ? [.. pipeline.Stages.Where(s => !s.IsArchived || s.StageId == this.Deal?.StageId).OrderBy(static s => s.SortOrder)]
            : [];

    /// <summary>Gets the pipelines a new deal can be started in.</summary>
    public IReadOnlyList<DealPipelineSnapshot> StartChoices
        => [.. this.Pipelines.Active.Where(static p => p.CanUse)];

    /// <summary>Gets the pipeline chosen for a new deal while it is being asked for; null while not asked.</summary>
    public Guid? Starting { get; private set; }

    /// <summary>Gets the move to another pipeline being asked for, or null.</summary>
    public DealMoveDraft? Moving { get; private set; }

    /// <summary>Gets the deal being closed, asked for in the same dialog as on the board, or null.</summary>
    public DealCloseDraft? Closing { get; private set; }

    /// <summary>Gets the localization key of why a dialog of this record was refused, or null.</summary>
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

    /// <summary>Gets a value indicating whether the deal can move to another pipeline.</summary>
    public bool CanMoveAway => this.CanHandle && this.Deal is { } deal && this.Pipelines.Targets(deal.StageId).Count > 0;

    /// <summary>Gets a value indicating whether a write is in flight.</summary>
    public bool IsBusy => _command.IsBusy;

    /// <summary>Gets a value indicating whether the member may change deals and tasks.</summary>
    public bool CanHandle => _can(AdminPermissions.ConversationHandle);

    /// <summary>Gets a value indicating whether the member may give a task to somebody else.</summary>
    public bool CanChooseMember => this.CanHandle && _can(AdminPermissions.ConversationAssign) && _can(AdminPermissions.MemberRead);

    /// <summary>Gets a value indicating whether a deal or a task can be started: both are written to a conversation.</summary>
    public bool CanStart => this.CanHandle && _conversationId != Guid.Empty;

    /// <summary>Gets a value indicating whether a closed deal can be opened again.</summary>
    public bool CanReopen(DealSnapshot deal)
    {
        ArgumentNullException.ThrowIfNull(deal);
        return this.CanHandle && this.Deal is null && deal.LostReason != DealLostReason.Merged;
    }

    /// <summary>Gets what is open for editing.</summary>
    public CustomerRecordEditor Editor { get; private set; }

    /// <summary>Gets or sets the need as typed.</summary>
    public string NeedInput { get; set; } = string.Empty;

    /// <summary>Gets or sets the amount as typed.</summary>
    public string AmountInput { get; set; } = string.Empty;

    /// <summary>Gets the task form, or null.</summary>
    public CrmTaskDraft? TaskDraft { get; private set; }

    /// <summary>Returns the name of a step, or a dash.</summary>
    public string StageName(Guid stageId) => this.Pipelines.FindStage(stageId)?.Name ?? "—";

    /// <summary>Shows the whole phone number.</summary>
    public void ShowPhone() => this.IsPhoneShown = true;

    /// <summary>Reads the record of <paramref name="contactId"/>.</summary>
    public async Task LoadAsync(Guid contactId, CancellationToken ct = default)
    {
        CustomerRecordClients? clients = _clients();
        if (_disposed || clients is null || !_can(AdminPermissions.ConversationRead))
        {
            return;
        }

        if (contactId != this.ContactId)
        {
            this.Clear();
            this.ContactId = contactId;
        }

        _dealPush.Attach(clients.Deals);
        _stagePush.Attach(clients.Deals);
        _followUpPush.Attach(clients.FollowUps);
        _contactPush.Attach(clients.Contacts);

        await _sequence.RunAsync(
            v => this.IsLoading = v,
            k => this.ErrorKey = k,
            async ticket =>
            {
                // Read again while a change arrives during the read: what was read is older than the change.
                long seen;
                int tries = 0;
                do
                {
                    seen = _pushes;
                    await this.ReadAsync(clients, contactId, ticket, ct).ConfigureAwait(false);
                }
                while (seen != _pushes && ++tries < 3 && _sequence.IsCurrent(ticket));
            },
            ct).ConfigureAwait(false);
    }

    /// <summary>Reads the present record again.</summary>
    public Task ReloadAsync(CancellationToken ct = default)
        => this.ContactId == Guid.Empty ? Task.CompletedTask : this.LoadAsync(this.ContactId, ct);

    /// <summary>
    /// Starts a deal at the first step. With several pipelines to use it only asks which one, offering
    /// <paramref name="lastSeen"/> first when that is usable and the default otherwise.
    /// </summary>
    public Task<bool> OpenDealAsync(Guid lastSeen = default, CancellationToken ct = default)
    {
        if (this.Deal is not null || _conversationId == Guid.Empty)
        {
            return Task.FromResult(false);
        }

        IReadOnlyList<DealPipelineSnapshot> usable = this.StartChoices;
        if (usable.Count > 1)
        {
            this.Starting = (usable.FirstOrDefault(p => p.PipelineId == lastSeen)
                ?? usable.FirstOrDefault(static p => p.IsDefault) ?? usable[0]).PipelineId;
            this.DialogErrorKey = null;
            return Task.FromResult(false);
        }

        return this.OpenInAsync(usable.Count == 1 && this.Pipelines.HasSeveral ? usable[0].PipelineId : Guid.Empty, ct);
    }

    /// <summary>Takes the pipeline chosen in the dialog.</summary>
    public void ChooseStart(Guid pipelineId) => this.Starting = pipelineId;

    /// <summary>Starts the deal in the chosen pipeline.</summary>
    public Task<bool> ConfirmStartAsync(CancellationToken ct = default)
        => this.Starting is { } chosen && this.StartChoices.Any(p => p.PipelineId == chosen)
            ? this.OpenInAsync(chosen, ct)
            : Task.FromResult(false);

    /// <summary>Asks for the pipeline and step the deal is to move to.</summary>
    public void AskMoveAway()
    {
        if (this.CanMoveAway && this.Deal is { } deal)
        {
            this.Moving = new DealMoveDraft(this.Name, deal);
            this.DialogErrorKey = null;
        }
    }

    /// <summary>Closes the open dialog; nothing is sent.</summary>
    public void CancelDialog()
    {
        this.Closing = null;
        this.Moving = null;
        this.Starting = null;
        this.DialogErrorKey = null;
    }

    /// <summary>Moves the deal to the chosen pipeline.</summary>
    public async Task<bool> ConfirmMoveAsync(CancellationToken ct = default)
    {
        if (this.Moving is not { } draft || this.Pipelines.Choice(draft) is not { } chosen)
        {
            return false;
        }

        DealSnapshot deal = draft.Deal;
        bool moved = await this.WriteDealAsync(
            client => client.MoveDealStageAsync(deal.DealId, deal.Version, chosen.Stage.StageId, ct),
            ct,
            intoPipeline: true,
            k => this.DialogErrorKey = k).ConfigureAwait(false);
        if (moved)
        {
            this.CancelDialog();
        }

        return moved;
    }

    /// <summary>Moves the open deal to another step.</summary>
    public Task<bool> MoveAsync(Guid stageId, CancellationToken ct = default)
        => this.Deal is not { } deal || deal.StageId == stageId
            ? Task.FromResult(false)
            : this.WriteDealAsync(client => client.MoveDealStageAsync(deal.DealId, deal.Version, stageId, ct), ct);

    /// <summary>Opens the form of the need and the amount.</summary>
    public void Edit(CustomerRecordEditor editor)
    {
        if (!this.CanHandle || this.Deal is not { } deal)
        {
            return;
        }

        // The write names the version the form was opened on, so that a change made since is not written over.
        _edited = deal;
        this.Editor = editor;
        this.NeedInput = deal.Need;
        this.AmountInput = CrmText.Amount(deal.Amount);
        this.ActionErrorKey = null;
    }

    /// <summary>Closes the form.</summary>
    public void CancelEditor()
    {
        this.Editor = CustomerRecordEditor.None;
        _edited = null;
        this.ActionErrorKey = null;
    }

    /// <summary>Saves the need and the amount.</summary>
    public async Task<bool> SaveNeedAsync(CancellationToken ct = default)
    {
        if (this.Editor != CustomerRecordEditor.Need || _edited is not { } deal)
        {
            return false;
        }

        string need = this.NeedInput.Trim();
        if (need.Length > CrmText.MaxNeedLength)
        {
            this.ActionErrorKey = "Crm_Error_Need";
            this.FieldInError = FormField.Need;
            return false;
        }

        if (!CrmText.TryReadAmount(this.AmountInput, out long? amount))
        {
            this.ActionErrorKey = "Crm_Error_Amount";
            this.FieldInError = FormField.Amount;
            return false;
        }

        bool saved = await this.WriteDealAsync(client => client.UpdateDealAsync(deal.DealId, deal.Version, need, amount, ct), ct).ConfigureAwait(false);
        if (saved)
        {
            this.Editor = CustomerRecordEditor.None;
            _edited = null;
        }

        return saved;
    }

    /// <summary>Asks for the order value or the reason that closes the open deal.</summary>
    public void AskClose(DealOutcome outcome)
    {
        if (this.CanHandle && !this.IsBusy && this.Deal is { } deal)
        {
            this.Closing = new DealCloseDraft(this.Name, deal, outcome);
            this.DialogErrorKey = null;
        }
    }

    /// <summary>
    /// Closes the deal as the dialog says: won needs the amount, lost needs the reason, and "not now" then offers a task a
    /// month ahead.
    /// </summary>
    public async Task<bool> ConfirmCloseAsync(CancellationToken ct = default)
    {
        if (this.Closing is not { } draft)
        {
            return false;
        }

        DealSnapshot deal = draft.Deal;
        DealLostReason reason = draft.Reason;
        bool written;
        if (draft.Outcome == DealOutcome.Won)
        {
            if (!CrmText.TryReadAmount(draft.AmountInput, out long? amount) || amount is not { } won)
            {
                this.DialogErrorKey = "Crm_Error_Amount";
                this.DialogFieldInError = FormField.Amount;
                return false;
            }

            written = await this.WriteDealAsync(
                client => client.CloseDealAsWonAsync(deal.DealId, deal.Version, won, ct), ct, error: k => this.DialogErrorKey = k).ConfigureAwait(false);
        }
        else
        {
            if (reason == DealLostReason.None)
            {
                this.DialogErrorKey = "Crm_Error_Reason";
                this.DialogFieldInError = FormField.Reason;
                return false;
            }

            written = await this.WriteDealAsync(
                client => client.CloseDealAsLostAsync(deal.DealId, deal.Version, reason, ct), ct, error: k => this.DialogErrorKey = k).ConfigureAwait(false);
        }

        if (!written)
        {
            return false;
        }

        this.CancelDialog();
        if (draft.Outcome == DealOutcome.Lost && reason == DealLostReason.NotNow && this.OpenTask is null && this.CanStart)
        {
            this.TaskDraft = new CrmTaskDraft { Due = CrmText.InputTime(_time, NotNowDays, 9) };
        }

        return true;
    }

    /// <summary>Opens a closed deal again.</summary>
    public Task<bool> ReopenAsync(DealSnapshot deal, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(deal);
        return this.CanReopen(deal)
            ? this.WriteDealAsync(client => client.ReopenDealAsync(deal.DealId, deal.Version, ct), ct)
            : Task.FromResult(false);
    }

    /// <summary>Opens the form of a new task, due tomorrow morning.</summary>
    public void NewTask()
    {
        if (this.CanStart && this.OpenTask is null)
        {
            this.TaskDraft = new CrmTaskDraft { Due = CrmText.InputTime(_time, 1, 9) };
            this.ActionErrorKey = null;
        }
    }

    /// <summary>Opens the form that gives the open task another time.</summary>
    public void RescheduleTask()
    {
        if (this.CanHandle && this.OpenTask is { } task)
        {
            this.TaskDraft = new CrmTaskDraft
            {
                IsMove = true,
                TaskId = task.FollowUpId,
                Version = task.Version,
                Kind = task.Kind,
                Note = task.Note,
                MemberId = task.MemberId,
                Due = CrmText.InputTime(_time, 1, 9),
            };
            this.ActionErrorKey = null;
        }
    }

    /// <summary>Closes the task form.</summary>
    public void CancelTaskForm()
    {
        this.TaskDraft = null;
        this.ActionErrorKey = null;
    }

    /// <summary>Saves the task form.</summary>
    public async Task<bool> SaveTaskAsync(CancellationToken ct = default)
    {
        if (this.TaskDraft is not { } draft)
        {
            return false;
        }

        string note = draft.Note.Trim();
        if (note.Length > CrmText.MaxNoteLength)
        {
            this.ActionErrorKey = "Crm_Error_Note";
            this.FieldInError = FormField.Note;
            return false;
        }

        if (!CrmText.TryReadDue(draft.Due, _time, out long due))
        {
            this.ActionErrorKey = "Crm_Error_Due";
            this.FieldInError = FormField.Due;
            return false;
        }

        // The write names no task: saved over one that was finished or changed meanwhile, it would put it back.
        if (draft.IsMove && (this.OpenTask is not { } held || held.FollowUpId != draft.TaskId || held.Version != draft.Version))
        {
            this.ActionErrorKey = "Crm_Error_Stale";
            return false;
        }

        Guid conversation = draft.IsMove && this.OpenTask is { } open ? open.ConversationId : _conversationId;
        Guid contact = this.ContactId;
        FollowUpDraft written = new(draft.Kind, note, due, draft.MemberId);
        // A task of a customer without a conversation is moved by naming the customer.
        if (!await this.WriteTaskAsync(
            client => conversation == Guid.Empty
                ? client.SetContactFollowUpAsync(contact, written, ct)
                : client.SetFollowUpAsync(conversation, written, ct),
            ct).ConfigureAwait(false))
        {
            return false;
        }

        this.TaskDraft = null;
        return true;
    }

    /// <summary>Finishes the open task.</summary>
    public async Task<bool> FinishTaskAsync(CancellationToken ct = default)
    {
        if (this.OpenTask is not { } task
            || !await this.WriteTaskAsync(client => client.FinishFollowUpAsync(task.FollowUpId, task.Version, null, ct), ct).ConfigureAwait(false))
        {
            return false;
        }

        // The finished one belongs in the history now.
        await this.ReloadAsync(ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>Cancels the open task.</summary>
    public async Task<bool> CancelTaskAsync(CancellationToken ct = default)
    {
        CustomerRecordClients? clients = _clients();
        if (!this.CanHandle || clients is null || this.OpenTask is not { } task)
        {
            return false;
        }

        int generation = _generation;
        bool cancelled = await _command.RunAsync(
            () => clients.FollowUps.CancelFollowUpAsync(task.FollowUpId, task.Version, ct),
            k => this.ActionErrorKey = k,
            ct,
            CrmText.RefusalKey,
            this.RaiseChanged).ConfigureAwait(false);
        if (generation != _generation)
        {
            return false;
        }

        if (cancelled)
        {
            this.OpenTask = null;
        }
        else
        {
            await this.ReloadAsync(ct).ConfigureAwait(false);
        }

        return cancelled;
    }

    /// <summary>Drops the customer from memory.</summary>
    public void Clear()
    {
        _generation++;
        _ = _sequence.Begin();
        this.ContactId = Guid.Empty;
        this.IsLoaded = false;
        this.IsLoading = false;
        this.ErrorKey = null;
        this.ActionErrorKey = null;
        this.Name = string.Empty;
        _phone = string.Empty;
        this.IsPhoneShown = false;
        this.Channel = null;
        this.AssigneeMemberIds = [];
        this.OpenTask = null;
        this.TaskDraft = null;
        this.Editor = CustomerRecordEditor.None;
        this.NeedInput = string.Empty;
        this.AmountInput = string.Empty;
        _edited = null;
        _conversationId = Guid.Empty;
        _deals = [];
        this.Pipelines.Clear();
        this.CancelDialog();
        _tags = [];
        _tagIds = [];
        _finished = [];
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
        _contactPush.Dispose();
        this.Changed = null;
        this.Clear();
    }

    private async Task ReadAsync(CustomerRecordClients clients, Guid contactId, long ticket, CancellationToken ct)
    {
        GetChannelContactOutcome contact = await clients.Contacts.GetChannelContactAsync(contactId, ct).ConfigureAwait(false);
        if (contact.Status != OpStatus.Ok || contact.Contact is null)
        {
            if (_sequence.IsCurrent(ticket))
            {
                // A customer the member no longer sees is not kept on screen.
                this.Clear();
                this.ContactId = contactId;
                this.ErrorKey = ScreenErrors.ForStatus(contact.Status);
            }

            return;
        }

        ContactDealsOutcome deals = await clients.Deals.GetContactDealsAsync(contactId, ct).ConfigureAwait(false);
        GetFollowUpsOutcome tasks = await clients.FollowUps.GetFollowUpsAsync(contactId, ct).ConfigureAwait(false);
        ListDealPipelinesOutcome pipelines = await clients.Deals.ListDealPipelinesAsync(true, ct).ConfigureAwait(false);
        OpStatus refused = deals.Status != OpStatus.Ok ? deals.Status : tasks.Status != OpStatus.Ok ? tasks.Status : pipelines.Status;
        if (refused != OpStatus.Ok)
        {
            if (_sequence.IsCurrent(ticket))
            {
                this.ErrorKey = ScreenErrors.ForStatus(refused);
            }

            return;
        }

        bool inCare = tasks.Open is not null || deals.Deals.Any(static d => d.Outcome == DealOutcome.Open);
        Guid known = _knownConversation?.Invoke(contactId) ?? Guid.Empty;
        Guid conversation = tasks.Open?.ConversationId
            ?? (inCare && known == Guid.Empty ? await this.FindConversationAsync(clients.Customers, contactId, ticket, ct).ConfigureAwait(false) : Guid.Empty);
        if (conversation == Guid.Empty)
        {
            conversation = known;
        }

        if (conversation == Guid.Empty)
        {
            conversation = _conversationId != Guid.Empty ? _conversationId : tasks.Finished.Count > 0 ? tasks.Finished[0].ConversationId : Guid.Empty;
        }

        // Only the channel, the people and the tags are taken: the preview of the last message is not.
        ChannelKind? channel = null;
        IReadOnlyList<Guid> assignees = [];
        IReadOnlyList<Guid> tagIds = [];
        IReadOnlyList<TagSnapshot> tags = [];
        if (conversation != Guid.Empty)
        {
            GetConversationOutcome read = await clients.Conversations.GetConversationAsync(conversation, ct).ConfigureAwait(false);
            if (read.Conversation is { } found)
            {
                channel = found.Channel;
                assignees = found.AssigneeMemberIds;
                tagIds = found.TagIds;
            }

            if (tagIds.Count > 0)
            {
                tags = (await clients.Tags.ListTagsAsync(true, ct).ConfigureAwait(false)).Tags;
            }
        }

        IEnumerable<Guid> people = tasks.Open is { } open ? assignees.Append(open.MemberId) : assignees;
        await this.Names.ReadAsync(
            people.Concat(pipelines.Pipelines.Select(static p => p.OwnerMemberId).Where(id => id != this.Pipelines.Me)), ct)
            .ConfigureAwait(false);
        if (!_sequence.IsCurrent(ticket))
        {
            return;
        }

        this.Name = contact.Contact.DisplayName;
        _phone = contact.Contact.Phone;
        _deals = [.. deals.Deals];
        _finished = tasks.Finished;
        this.OpenTask = tasks.Open;
        this.Pipelines.Apply(pipelines.Pipelines);
        this.KeepStartUsable();
        _conversationId = conversation;
        this.Channel = channel;
        this.AssigneeMemberIds = assignees;
        _tags = tags;
        _tagIds = tagIds;
        this.IsLoaded = true;
    }

    private async Task<Guid> FindConversationAsync(ICustomerSocketClient customers, Guid contactId, long ticket, CancellationToken ct)
    {
        CustomerListQuery query = new(CrmText.EndOfDayUnixMs(_time));
        CustomerPageKey? after = null;
        for (int page = 0; page < PagesSearched && _sequence.IsCurrent(ticket); page++)
        {
            CustomerListOutcome read = await customers.ListCustomersAsync(query, after, ct).ConfigureAwait(false);
            if (read.Customers.FirstOrDefault(r => r.ContactId == contactId) is { } row)
            {
                return row.ConversationId;
            }

            after = read.Next;
            if (read.Status != OpStatus.Ok || after is null)
            {
                break;
            }
        }

        return Guid.Empty;
    }

    // The pipeline chosen in the start dialog can leave use while the dialog is open: it says so and stands on another,
    // and with none left it closes and the page says so.
    private void KeepStartUsable()
    {
        IReadOnlyList<DealPipelineSnapshot> usable = this.StartChoices;
        if (this.Starting is not { } chosen || usable.Any(p => p.PipelineId == chosen))
        {
            return;
        }

        this.Starting = usable.Count == 0 ? null : (usable.FirstOrDefault(static p => p.IsDefault) ?? usable[0]).PipelineId;
        this.DialogErrorKey = usable.Count == 0 ? null : CrmText.TargetError;
        if (usable.Count == 0)
        {
            this.ActionErrorKey = CrmText.TargetError;
        }
    }

    private async Task<bool> OpenInAsync(Guid pipelineId, CancellationToken ct)
    {
        Guid contact = this.ContactId;
        Guid conversation = _conversationId;
        bool asked = this.Starting is not null;
        bool opened = await this.WriteDealAsync(
            client => client.OpenDealAsync(contact, conversation, pipelineId, ct),
            ct,
            intoPipeline: true,
            asked ? k => this.DialogErrorKey = k : null).ConfigureAwait(false);
        if (opened)
        {
            this.CancelDialog();
        }

        return opened;
    }

    private async Task<bool> WriteDealAsync(
        Func<IDealSocketClient, Task<DealWriteOutcome>> send,
        CancellationToken ct,
        bool intoPipeline = false,
        Action<string?>? error = null)
    {
        void report(string? k)
        {
            if (error is null)
            {
                this.ActionErrorKey = k;
            }
            else
            {
                error(k);
            }
        }

        CustomerRecordClients? clients = _clients();
        if (!this.CanHandle || clients is null || this.IsBusy)
        {
            return false;
        }

        int generation = _generation;
        DealSnapshot? answered = null;
        bool written = await _command.RunAsync(
            async () =>
            {
                DealWriteOutcome outcome = await send(clients.Deals).ConfigureAwait(false);
                answered = outcome.Deal;
                return outcome.Status;
            },
            report,
            ct,
            intoPipeline ? CrmText.TargetRefusalKey : CrmText.RefusalKey,
            this.RaiseChanged).ConfigureAwait(false);
        if (generation != _generation)
        {
            return false;
        }

        OpStatus? refused = written ? null : _command.LastStatus;
        if (answered is not null)
        {
            this.Apply(answered);
        }

        if (answered is not null && this.Pipelines.IsNewStage(answered.StageId))
        {
            this.Gathered();
        }

        // A target that was archived or taken away: the pipelines are read again.
        if (intoPipeline && CrmText.IsTargetGone(refused))
        {
            await this.ReloadAsync(ct).ConfigureAwait(false);
        }

        // A refused write was made from something that is no longer so.
        if (CrmText.IsStale(refused))
        {
            await this.ReloadAsync(ct).ConfigureAwait(false);
            if (this.Deal is null)
            {
                // Closed elsewhere: the form has nothing left to save.
                this.CancelEditor();
            }
            else if (_edited is not null)
            {
                _edited = this.Deal;
            }

            if (this.Closing is { } closing)
            {
                if (this.Deal is { } present)
                {
                    closing.Deal = present;
                }
                else
                {
                    this.ActionErrorKey = CrmText.RefusalKey(OpStatus.Stale);
                    this.CancelDialog();
                }
            }

            if (this.Moving is { } moving)
            {
                if (this.Deal is { } present)
                {
                    moving.Deal = present;
                }
                else
                {
                    this.ActionErrorKey = CrmText.RefusalKey(OpStatus.Stale);
                    this.CancelDialog();
                }
            }
        }

        return written;
    }

    private async Task<bool> WriteTaskAsync(Func<IFollowUpSocketClient, Task<FollowUpOutcome>> send, CancellationToken ct)
    {
        CustomerRecordClients? clients = _clients();
        if (!this.CanHandle || clients is null || this.IsBusy)
        {
            return false;
        }

        int generation = _generation;
        FollowUpSnapshot? open = null;
        bool written = await _command.RunAsync(
            async () =>
            {
                FollowUpOutcome outcome = await send(clients.FollowUps).ConfigureAwait(false);
                open = outcome.Open;
                return outcome.Status;
            },
            k => this.ActionErrorKey = k,
            ct,
            CrmText.RefusalKey,
            this.RaiseChanged).ConfigureAwait(false);
        if (generation != _generation)
        {
            return false;
        }

        if (written)
        {
            this.OpenTask = open;
            if (open is not null)
            {
                await this.Names.ReadAsync([open.MemberId], ct).ConfigureAwait(false);
            }
        }
        else
        {
            await this.ReloadAsync(ct).ConfigureAwait(false);
        }

        return written;
    }

    private void Apply(DealSnapshot deal)
    {
        int held = _deals.FindIndex(d => d.DealId == deal.DealId);
        if (held < 0)
        {
            _deals = [deal, .. _deals];
        }
        else if (deal.Version >= _deals[held].Version)
        {
            _deals[held] = deal;
        }
    }

    private void OnDealChanged(DealSnapshot deal)
    {
        if (deal.ContactId == this.ContactId)
        {
            _pushes++;
            this.Apply(deal);
            this.RaiseChanged();
            if (this.Pipelines.IsNewStage(deal.StageId))
            {
                this.Gathered();
            }
        }
    }

    private void OnFollowUpChanged(FollowUpChange change)
    {
        if (change.ContactId != this.ContactId)
        {
            return;
        }

        _pushes++;
        bool gone = this.OpenTask is { } open && change.Open?.FollowUpId != open.FollowUpId;
        this.OpenTask = change.Open;
        this.RaiseChanged();
        if (gone && !this.IsBusy && !this.IsLoading)
        {
            _ = this.ReadOnAsync();
        }
    }

    // The event is only a signal. Archiving moves open deals with no push for each, so the record is read again.
    private void OnStagesChanged(IReadOnlyList<DealStageSnapshot> stages)
    {
        _pushes++;
        this.Gathered();
    }

    // A read under way reads once more by itself.
    private void Gathered()
    {
        if (!_gathering && !_disposed && !this.IsLoading)
        {
            _gathering = true;
            _ = _gather.Change(CustomerListScreen.Gather, Timeout.InfiniteTimeSpan);
        }
    }

    private async Task FlushAsync()
    {
        _gathering = false;
        if (!_disposed && this.ContactId != Guid.Empty)
        {
            await this.ReadOnAsync().ConfigureAwait(false);
        }
    }

    private void OnContactChanged(ChannelContactSnapshot contact)
    {
        if (contact.ContactId == this.ContactId && this.IsLoaded)
        {
            _pushes++;
            this.Name = contact.DisplayName;
            _phone = contact.Phone;
            this.RaiseChanged();
        }
    }

    private async Task ReadOnAsync()
    {
        await this.ReloadAsync().ConfigureAwait(false);
        this.RaiseChanged();
    }

    private void RaiseChanged() => this.Changed?.Invoke();
}

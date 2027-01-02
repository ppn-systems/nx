// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Customers;
using Nx.Web.ViewModels.Session;
using Nx.Web.ViewModels.Text;

namespace Nx.Web.ViewModels.Screens.Crm;

/// <summary>
/// State of the <c>/deal-stages</c> page: the pipelines, and the steps of the chosen one, with their editors, order and
/// archive confirmations. It holds names of pipelines, steps and members only, never a deal or a customer. A change push
/// is only a signal to read again; it never touches the text being typed.
/// </summary>
public sealed partial class DealStagesScreen : IDisposable
{
    /// <summary>Most active steps the server accepts.</summary>
    public const int MaxActive = 8;

    /// <summary>Longest accepted name.</summary>
    public const int MaxNameLength = 40;

    private readonly ListLoad _list = new();
    private readonly ScreenCommand _command = new();
    private readonly Func<IDealSocketClient?> _client;
    private readonly Func<string, bool> _can;
    private readonly ClientSubscription<IDealSocketClient> _push;
    private readonly Func<IMemberSocketClient?> _members;
    private readonly TimeProvider _time;
    private readonly ITimer _gather;
    private bool _gathering;
    private readonly Func<ICustomerSocketClient?>? _customers;
    private bool _disposed;

    /// <summary>Initializes the screen.</summary>
    /// <param name="client">Accessor of the live deal client.</param>
    /// <param name="can">Permission check used to hide command buttons.</param>
    /// <param name="members">Accessor of the live member client, for the picker.</param>
    /// <param name="names">The names of members.</param>
    /// <param name="me">The signed-in member.</param>
    /// <param name="time">The clock that gathers pushes and paces name lookups.</param>
    /// <param name="customers">Accessor of the live customer client, which counts who stands on a step.</param>
    public DealStagesScreen(
        Func<IDealSocketClient?> client,
        Func<string, bool> can,
        Func<IMemberSocketClient?> members,
        MemberNames names,
        Func<Guid> me,
        TimeProvider time,
        Func<ICustomerSocketClient?>? customers = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(can);
        ArgumentNullException.ThrowIfNull(members);
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(me);
        ArgumentNullException.ThrowIfNull(time);
        _client = client;
        _can = can;
        _members = members;
        _time = time;
        _customers = customers;
        this.Names = names;
        this.Pipelines = new DealPipelineCatalog(me);
        _gather = time.CreateTimer(_ => _ = this.FlushAsync(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _push = new(pushing => pushing.SubscribeDealStagesChanged(this.OnStagesChanged));
    }

    /// <summary>Raised after a change push was read, and when names arrived.</summary>
    public event Action? Changed;

    /// <summary>Gets the pipelines listed.</summary>
    public DealPipelineCatalog Pipelines { get; }

    /// <summary>Gets the names of members.</summary>
    public MemberNames Names { get; }

    /// <summary>Gets or sets the pipeline named in the address; empty chooses the default.</summary>
    public Guid SelectedId { get; set; }

    /// <summary>Gets the pipeline whose steps are shown, or null.</summary>
    public DealPipelineSnapshot? Selected => this.Pipelines.Find(this.SelectedId) ?? this.Pipelines.Default;

    /// <summary>Gets a value indicating whether the steps of the shown pipeline may be changed.</summary>
    public bool CanChangeSteps => this.Selected is { IsArchived: false, CanChange: true };

    /// <summary>Gets the steps in use of the shown pipeline, in the server's order.</summary>
    public IReadOnlyList<DealStageSnapshot> Active => [.. (this.Selected?.Stages ?? []).Where(static s => !s.IsArchived)];

    /// <summary>Gets the archived steps of the shown pipeline.</summary>
    public IReadOnlyList<DealStageSnapshot> Archived => [.. (this.Selected?.Stages ?? []).Where(static s => s.IsArchived)];

    /// <summary>Gets a value indicating whether the steps arrived at least once.</summary>
    public bool IsLoaded => _list.IsLoaded;

    /// <summary>Gets a value indicating whether the list is loading.</summary>
    public bool IsLoading => _list.IsLoading;

    /// <summary>Gets the localization key of the last list error, or null.</summary>
    public string? ListErrorKey => _list.ErrorKey;

    /// <summary>Gets a value indicating whether the member may create, order and archive steps.</summary>
    public bool CanManage => _can(AdminPermissions.ConversationAssign);

    /// <summary>Gets the open editor, or null.</summary>
    public DealStageDraft? Draft { get; private set; }

    /// <summary>Gets the localization key of the last editor error, or null.</summary>
    public string? EditorErrorKey
    {
        get;
        private set
        {
            field = value;
            this.FieldInError = FormField.None;
        }
    }

    /// <summary>Gets the field <see cref="EditorErrorKey"/> is about.</summary>
    public FormField FieldInError { get; private set; }

    /// <summary>Gets a value indicating whether somebody else changed the step being edited since the editor opened.</summary>
    public bool ChangedElsewhere
        => !this.IsBusy && this.Draft?.Original is { } original && this.Find(original.StageId) is { } current && !Same(original, current);

    /// <summary>Gets the localization key of the warning shown while <see cref="ChangedElsewhere"/>.</summary>
    public string ChangedElsewhereKey
        => this.Draft?.Original is { IsArchived: false } original && this.Find(original.StageId) is { IsArchived: true }
            ? "DealStages_ArchivedElsewhere"
            : "DealStages_ChangedElsewhere";

    /// <summary>Gets the localization key of the message for the last successful save.</summary>
    public string SavedToastKey { get; private set; } = "Toast_DealStageSaved";

    /// <summary>Gets the step awaiting the archive confirmation, or null.</summary>
    public DealStageSnapshot? PendingArchive { get; private set; }

    /// <summary>
    /// Gets how many customers the member sees standing on the step awaiting the confirmation, or null while that is not
    /// known.
    /// </summary>
    public int? Standing { get; private set; }

    /// <summary>
    /// Gets a value indicating whether the server refused to archive the step asked about because this member may not move
    /// everyone on it: an open deal there is of a customer they do not see. Nothing says so before the server is asked.
    /// </summary>
    public bool ArchiveBlocked { get; private set; }

    /// <summary>Gets a value indicating whether the step awaiting the archive confirmation was changed since it was asked about.</summary>
    public bool PendingArchiveChanged
        => !this.IsBusy && this.PendingArchive is { } pending && this.Find(pending.StageId) is { } current && !Same(pending, current);

    /// <summary>
    /// Gets a value indicating whether the server refused the archive because open deals stand on the step, so the dialog
    /// asks for the step to move them to.
    /// </summary>
    public bool NeedsMoveTarget { get; private set; }

    /// <summary>Gets the steps the open deals can move to: every other step in use.</summary>
    public IReadOnlyList<DealStageSnapshot> MoveTargets
        => this.PendingArchive is { } pending
            ? [.. this.StepsOf(pending.PipelineId).Where(s => s.StageId != pending.StageId)]
            : [];

    /// <summary>Gets the chosen step to move to; empty while none is chosen or the chosen one left use.</summary>
    public Guid MoveToStageId
    {
        get => this.MoveTargets.Any(s => s.StageId == field) ? field : Guid.Empty;
        set;
    }

    /// <summary>Gets the localization key of the last archive error, or null.</summary>
    public string? ArchiveErrorKey { get; private set; }

    /// <summary>Gets the localization key of the last failed move or restore, or null.</summary>
    public string? ListActionErrorKey { get; private set; }

    /// <summary>Gets a value indicating whether a request is in flight.</summary>
    public bool IsBusy => _command.IsBusy;

    /// <summary>Returns whether <paramref name="stage"/> may be archived: the last step in use may not.</summary>
    public bool CanArchive(DealStageSnapshot stage)
    {
        ArgumentNullException.ThrowIfNull(stage);
        return this.StepsOf(stage.PipelineId).Any(s => s.StageId != stage.StageId);
    }

    /// <summary>Subscribes to changes and loads the pipelines with one request, archived ones included.</summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        IDealSocketClient? client = _client();
        if (_disposed || client is null)
        {
            return;
        }

        _push.Attach(client);
        await _list.RunAsync(
            () => client.ListDealPipelinesAsync(true, ct),
            static outcome => outcome.Status,
            outcome => this.Pipelines.Apply(outcome.Pipelines),
            ct).ConfigureAwait(false);

        // A page that waits for this draws itself afterwards; only names that came later are announced.
        Guid[] owners = [.. this.Pipelines.Owners];
        if (owners.Any(id => this.Names.NameOf(id) is null))
        {
            await this.Names.ReadAsync(owners, ct).ConfigureAwait(false);
            this.Changed?.Invoke();
        }
    }

    /// <summary>Opens the editor for a new step.</summary>
    public void OpenCreate()
    {
        this.Draft = new DealStageDraft { PipelineId = this.Selected?.PipelineId ?? Guid.Empty };
        this.EditorErrorKey = null;
    }

    /// <summary>Opens the editor for an existing step.</summary>
    public void OpenEdit(DealStageSnapshot stage)
    {
        ArgumentNullException.ThrowIfNull(stage);
        this.Draft = new DealStageDraft
        {
            Original = stage,
            PipelineId = stage.PipelineId,
            Name = stage.Name,
            ColorArgb = stage.ColorArgb,
        };
        this.EditorErrorKey = null;
    }

    /// <summary>Closes the editor.</summary>
    public void CloseEditor() => this.Draft = null;

    /// <summary>Replaces what was typed with the other person's version.</summary>
    public void TakeTheirs()
    {
        if (this.Draft?.Original is { } original && this.Find(original.StageId) is { } current)
        {
            this.OpenEdit(current);
        }
    }

    /// <summary>Keeps what was typed; the next save replaces the other person's version.</summary>
    public void KeepMine()
    {
        if (this.Draft?.Original is { } original && this.Find(original.StageId) is { } current)
        {
            this.Draft.Original = current;
        }
    }

    /// <summary>Saves the editor; on failure it stays open with what was typed.</summary>
    public async Task<bool> SaveAsync(CancellationToken ct = default)
    {
        IDealSocketClient? client = _client();
        DealStageDraft? draft = this.Draft;
        if (draft is null || this.IsBusy || this.ChangedElsewhere)
        {
            return false;
        }

        if (client is null)
        {
            this.EditorErrorKey = ScreenErrors.Network;
            return false;
        }

        string name = draft.Name.Trim();
        if (name.Length is < 1 or > MaxNameLength)
        {
            this.EditorErrorKey = "DealStages_Error_Name";
            this.FieldInError = FormField.Name;
            return false;
        }

        if (draft.StageId == Guid.Empty && this.StepsOf(draft.PipelineId).Count >= MaxActive)
        {
            this.EditorErrorKey = "DealStages_Error_Limit";
            return false;
        }

        // An archived step keeps its name free for the steps in use.
        if (this.Find(draft.StageId) is not { IsArchived: true } && this.NameInUse(name, draft.PipelineId, draft.StageId))
        {
            this.EditorErrorKey = "DealStages_Error_Duplicate";
            this.FieldInError = FormField.Name;
            return false;
        }

        if (!await _command.RunAsync(
            async () => (await client.UpsertDealStageAsync(draft.StageId, name, draft.ColorArgb, draft.PipelineId, ct).ConfigureAwait(false)).Status,
            k => this.EditorErrorKey = k,
            ct,
            static status => Explain(status, "DealStages_Error_Duplicate", "DealStages_Error_Invalid")).ConfigureAwait(false))
        {
            this.FieldInError = _command.LastStatus == OpStatus.Conflict ? FormField.Name : FormField.None;
            return false;
        }

        this.Draft = null;
        await this.LoadAsync(ct).ConfigureAwait(false);

        // Saving an archived step does not bring it back; say so.
        this.SavedToastKey = this.Find(draft.StageId) is { IsArchived: true } ? "Toast_DealStageSavedArchived" : "Toast_DealStageSaved";
        return true;
    }

    /// <summary>Moves a step in use one place up (<paramref name="offset"/> -1) or down (1).</summary>
    public async Task<bool> MoveAsync(DealStageSnapshot stage, int offset, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stage);
        Guid[] ids = [.. this.StepsOf(stage.PipelineId).Select(static s => s.StageId)];
        int from = Array.IndexOf(ids, stage.StageId);
        int to = from + offset;
        if (this.IsBusy || from < 0 || to < 0 || to >= ids.Length)
        {
            return false;
        }

        IDealSocketClient? client = _client();
        if (client is null)
        {
            this.ListActionErrorKey = ScreenErrors.Network;
            return false;
        }

        (ids[from], ids[to]) = (ids[to], ids[from]);
        bool moved = await _command.RunAsync(
            () => client.ReorderDealStagesAsync(ids, ct),
            k => this.ListActionErrorKey = k,
            ct,
            static status => Explain(status, "DealStages_Error_Order", "DealStages_Error_Order")).ConfigureAwait(false);

        // After a refusal too: the steps are not the ones this order was made from.
        await this.LoadAsync(ct).ConfigureAwait(false);
        return moved;
    }

    /// <summary>
    /// Asks to confirm archiving, and counts who stands on the step: with customers on it the dialog asks where they go at
    /// once. A count that cannot be read leaves that to the server's refusal.
    /// </summary>
    public async Task RequestArchiveAsync(DealStageSnapshot stage, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stage);
        this.PendingArchive = stage;
        this.NeedsMoveTarget = false;
        this.MoveToStageId = Guid.Empty;
        this.ArchiveErrorKey = null;
        this.ListActionErrorKey = null;
        this.Standing = null;
        this.ArchiveBlocked = false;
        if (_customers?.Invoke() is not { } customers || !_can(AdminPermissions.ConversationRead))
        {
            return;
        }

        try
        {
            CustomerTotalsOutcome totals = await customers
                .GetCustomerTotalsAsync(false, CrmText.EndOfDayUnixMs(_time), stage.PipelineId, ct).ConfigureAwait(false);

            // The answer of a question since closed, or of another step, says nothing about this one.
            if (totals.Status != OpStatus.Ok || this.PendingArchive?.StageId != stage.StageId)
            {
                return;
            }

            this.Standing = totals.Stages.FirstOrDefault(s => s.StageId == stage.StageId)?.OpenDeals ?? 0;
            this.NeedsMoveTarget |= this.Standing > 0;
            this.Changed?.Invoke();
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, ct))
        {
            // The question stays without a number.
        }
    }

    /// <summary>Closes the archive confirmation.</summary>
    public void CancelArchive() => this.PendingArchive = null;

    /// <summary>
    /// Archives the confirmed step. When open deals stand on it the server refuses; the dialog then asks where they go
    /// and the next confirmation names that step.
    /// </summary>
    public async Task<bool> ConfirmArchiveAsync(CancellationToken ct = default)
    {
        DealStageSnapshot? stage = this.PendingArchive;
        if (stage is null || this.IsBusy)
        {
            return false;
        }

        IDealSocketClient? client = _client();
        if (client is null)
        {
            this.ArchiveErrorKey = ScreenErrors.Network;
            return false;
        }

        if (!this.CanArchive(stage))
        {
            this.ArchiveErrorKey = "DealStages_Error_Last";
            return false;
        }

        Guid target = this.NeedsMoveTarget ? this.MoveToStageId : Guid.Empty;
        if (this.NeedsMoveTarget && target == Guid.Empty)
        {
            this.ArchiveErrorKey = "DealStages_Error_Target";
            return false;
        }

        OpStatus answered = OpStatus.Ok;
        if (!await _command.RunAsync(
            async () => answered = await client.ArchiveDealStageAsync(stage.StageId, true, target, ct).ConfigureAwait(false),
            k => this.ArchiveErrorKey = k,
            ct).ConfigureAwait(false))
        {
            if (answered == OpStatus.Conflict && target == Guid.Empty)
            {
                // Not a failure to report: the dialog now asks its second question.
                this.NeedsMoveTarget = true;
                this.ArchiveErrorKey = null;
            }
            else if (answered == OpStatus.Forbidden && !this.CanManage)
            {
                // The store moves nobody's unseen customer, whatever target is named: no move is offered any more.
                this.ArchiveBlocked = true;
                this.NeedsMoveTarget = false;
                this.ArchiveErrorKey = "Crm_ArchiveBlocked";
            }

            return false;
        }

        this.PendingArchive = null;
        await this.LoadAsync(ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>Puts an archived step back into use.</summary>
    public async Task<bool> RestoreAsync(DealStageSnapshot stage, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stage);
        if (this.IsBusy)
        {
            return false;
        }

        IDealSocketClient? client = _client();
        if (client is null)
        {
            this.ListActionErrorKey = ScreenErrors.Network;
            return false;
        }

        if (this.StepsOf(stage.PipelineId).Count >= MaxActive)
        {
            this.ListActionErrorKey = "DealStages_Error_Limit";
            return false;
        }

        if (this.NameInUse(stage.Name, stage.PipelineId, stage.StageId))
        {
            this.ListActionErrorKey = "DealStages_Error_RestoreDuplicate";
            return false;
        }

        if (!await _command.RunAsync(
            () => client.ArchiveDealStageAsync(stage.StageId, false, Guid.Empty, ct),
            k => this.ListActionErrorKey = k,
            ct,
            static status => Explain(status, "DealStages_Error_RestoreDuplicate", "DealStages_Error_Limit")).ConfigureAwait(false))
        {
            return false;
        }

        await this.LoadAsync(ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>Closes every editor and confirmation, and forgets what belongs to the one shown before.</summary>
    public void CloseAll()
    {
        this.Draft = null;
        this.PendingArchive = null;
        this.ListActionErrorKey = null;
        this.CancelPipeline();
        this.CancelPipelineArchive();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _disposed = true;
        _push.Dispose();
        _gather.Dispose();
        this.CancelPipeline();
    }

    private static string Explain(OpStatus status, string conflict, string invalid)
        => status == OpStatus.Conflict ? conflict : status == OpStatus.Invalid ? invalid : ScreenErrors.ForStatus(status);

    private static bool Same(DealStageSnapshot a, DealStageSnapshot b)
        => a.Name == b.Name && a.ColorArgb == b.ColorArgb && a.IsArchived == b.IsArchived;

    private bool NameInUse(string name, Guid pipelineId, Guid except)
    {
        string folded = VietnameseText.Fold(name.Trim());
        return this.StepsOf(pipelineId).Any(s => s.StageId != except && VietnameseText.Fold(s.Name) == folded);
    }

    private IReadOnlyList<DealStageSnapshot> StepsOf(Guid pipelineId) => this.Pipelines.ActiveStagesOf(pipelineId);

    private DealStageSnapshot? Find(Guid stageId) => this.Pipelines.FindStage(stageId);

    // The event is only a signal: one read for a burst, and one more for a signal that comes during it.
    private void OnStagesChanged(IReadOnlyList<DealStageSnapshot> stages)
    {
        if (!_gathering && !_disposed)
        {
            _gathering = true;
            _ = _gather.Change(CustomerListScreen.Gather, Timeout.InfiniteTimeSpan);
        }
    }

    private async Task FlushAsync()
    {
        _gathering = false;
        if (!_disposed)
        {
            await this.LoadAsync().ConfigureAwait(false);
            this.Changed?.Invoke();
        }
    }
}

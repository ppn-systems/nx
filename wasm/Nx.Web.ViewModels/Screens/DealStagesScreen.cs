// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Abstractions;
using Nx.Socket.Omnichannel;
using Nx.Web.ViewModels.Session;
using Nx.Web.ViewModels.Text;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// State of the <c>/deal-stages</c> page: the steps a deal goes through, the editor, the order and the archive
/// confirmation. It holds names and colours of steps only, never a deal or a customer. A change push carries every step;
/// it updates the list and never the text being typed.
/// </summary>
public sealed class DealStagesScreen : IDisposable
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
    private IReadOnlyList<DealStageSnapshot> _stages = [];
    private long _pushes;

    /// <summary>Initializes the screen.</summary>
    /// <param name="client">Accessor of the live deal client.</param>
    /// <param name="can">Permission check used to hide command buttons.</param>
    public DealStagesScreen(Func<IDealSocketClient?> client, Func<string, bool> can)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(can);
        _client = client;
        _can = can;
        _push = new(pushing => pushing.SubscribeDealStagesChanged(this.OnStagesChanged));
    }

    /// <summary>Raised after a change push.</summary>
    public event Action? Changed;

    /// <summary>Gets the steps in use, in the server's order.</summary>
    public IReadOnlyList<DealStageSnapshot> Active => [.. _stages.Where(static s => !s.IsArchived)];

    /// <summary>Gets the archived steps.</summary>
    public IReadOnlyList<DealStageSnapshot> Archived => [.. _stages.Where(static s => s.IsArchived)];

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
    public string? EditorErrorKey { get; private set; }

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

    /// <summary>Gets a value indicating whether the step awaiting the archive confirmation was changed since it was asked about.</summary>
    public bool PendingArchiveChanged
        => !this.IsBusy && this.PendingArchive is { } pending && this.Find(pending.StageId) is { } current && !Same(pending, current);

    /// <summary>
    /// Gets a value indicating whether the server refused the archive because open deals stand on the step, so the dialog
    /// asks for the step to move them to.
    /// </summary>
    public bool NeedsMoveTarget { get; private set; }

    /// <summary>Gets the steps the open deals can move to: every other step in use.</summary>
    public IReadOnlyList<DealStageSnapshot> MoveTargets => [.. this.Active.Where(s => s.StageId != this.PendingArchive?.StageId)];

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
        return this.Active.Any(s => s.StageId != stage.StageId);
    }

    /// <summary>Subscribes to changes and loads the steps with one request, archived ones included.</summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        IDealSocketClient? client = _client();
        if (client is null)
        {
            return;
        }

        _push.Attach(client);
        long pushes = _pushes;

        // A push that arrived while waiting is newer than the reply.
        await _list.RunAsync(
            () => client.ListDealStagesAsync(true, ct),
            static outcome => outcome.Status,
            outcome => _stages = outcome.Stages,
            ct,
            overtaken: () => pushes != _pushes).ConfigureAwait(false);
    }

    /// <summary>Opens the editor for a new step.</summary>
    public void OpenCreate()
    {
        this.Draft = new DealStageDraft();
        this.EditorErrorKey = null;
    }

    /// <summary>Opens the editor for an existing step.</summary>
    public void OpenEdit(DealStageSnapshot stage)
    {
        ArgumentNullException.ThrowIfNull(stage);
        this.Draft = new DealStageDraft { Original = stage, Name = stage.Name, ColorArgb = stage.ColorArgb };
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
            return false;
        }

        if (draft.StageId == Guid.Empty && this.Active.Count >= MaxActive)
        {
            this.EditorErrorKey = "DealStages_Error_Limit";
            return false;
        }

        // An archived step keeps its name free for the steps in use.
        if (this.Find(draft.StageId) is not { IsArchived: true } && this.NameInUse(name, draft.StageId))
        {
            this.EditorErrorKey = "DealStages_Error_Duplicate";
            return false;
        }

        if (!await _command.RunAsync(
            async () => (await client.UpsertDealStageAsync(draft.StageId, name, draft.ColorArgb, ct: ct).ConfigureAwait(false)).Status,
            k => this.EditorErrorKey = k,
            ct,
            static status => Explain(status, "DealStages_Error_Duplicate", "DealStages_Error_Invalid")).ConfigureAwait(false))
        {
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
        Guid[] ids = [.. this.Active.Select(static s => s.StageId)];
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

    /// <summary>Asks to confirm archiving.</summary>
    public void RequestArchive(DealStageSnapshot stage)
    {
        ArgumentNullException.ThrowIfNull(stage);
        this.PendingArchive = stage;
        this.NeedsMoveTarget = false;
        this.MoveToStageId = Guid.Empty;
        this.ArchiveErrorKey = null;
        this.ListActionErrorKey = null;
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

        if (this.Active.Count >= MaxActive)
        {
            this.ListActionErrorKey = "DealStages_Error_Limit";
            return false;
        }

        if (this.NameInUse(stage.Name, stage.StageId))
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

    /// <inheritdoc />
    public void Dispose() => _push.Dispose();

    private static string Explain(OpStatus status, string conflict, string invalid)
        => status == OpStatus.Conflict ? conflict : status == OpStatus.Invalid ? invalid : ScreenErrors.ForStatus(status);

    private static bool Same(DealStageSnapshot a, DealStageSnapshot b)
        => a.Name == b.Name && a.ColorArgb == b.ColorArgb && a.IsArchived == b.IsArchived;

    private bool NameInUse(string name, Guid except)
    {
        string folded = VietnameseText.Fold(name.Trim());
        return this.Active.Any(s => s.StageId != except && VietnameseText.Fold(s.Name) == folded);
    }

    private DealStageSnapshot? Find(Guid stageId) => _stages.FirstOrDefault(s => s.StageId == stageId);

    private void OnStagesChanged(IReadOnlyList<DealStageSnapshot> stages)
    {
        _pushes++;
        _stages = stages;
        _list.Arrived();
        this.Changed?.Invoke();
    }
}

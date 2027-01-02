// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Customers;
using Nx.Web.ViewModels.Screens.People;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.ViewModels.Screens.Crm;

/// <summary>The pipelines of the page: their editor, order, default and archive.</summary>
public sealed partial class DealStagesScreen
{
    /// <summary>Most pipelines in use the server accepts.</summary>
    public const int MaxPipelines = 50;

    /// <summary>Most pipelines in use one member may own.</summary>
    public const int MaxOwnPipelines = 5;

    /// <summary>Most members a shared pipeline may be given to.</summary>
    public const int MaxPipelineMembers = 200;

    /// <summary>How long between two rounds of name lookups: the server allows 30 profiles in 10 seconds, shared.</summary>
    public static readonly TimeSpan NameRound = TimeSpan.FromSeconds(5);

    // Rounds a name is asked for before it is left unread.
    private const int NameTries = 3;

    private CancellationTokenSource? _naming;
    // The save was refused as invalid for no reason the list shows: a member of the draft is gone.
    private bool _refusedForMembers;

    /// <summary>Gets the shared pipelines in use, in order.</summary>
    public IReadOnlyList<DealPipelineSnapshot> Shared => [.. this.Pipelines.Active.Where(static p => p.OwnerMemberId == Guid.Empty)];

    /// <summary>Gets the member's own pipelines in use, in order.</summary>
    public IReadOnlyList<DealPipelineSnapshot> Own => [.. this.Pipelines.Active.Where(p => p.OwnerMemberId == this.Pipelines.Me)];

    /// <summary>Gets a value indicating whether the member may make pipelines of their own.</summary>
    public bool CanCreateOwn => _can(AdminPermissions.PipelineOwn) && _can(AdminPermissions.ConversationHandle);

    /// <summary>Gets a value indicating whether members can be picked and named.</summary>
    public bool CanReadMembers => _can(AdminPermissions.MemberRead);

    /// <summary>Gets the open pipeline editor, or null.</summary>
    public DealPipelineForm? PipelineForm { get; private set; }

    /// <summary>Gets the localization key of the last pipeline editor error, or null.</summary>
    public string? PipelineErrorKey
    {
        get;
        private set
        {
            field = value;
            this.PipelineFieldInError = FormField.None;
            _refusedForMembers = false;
        }
    }

    /// <summary>Gets the field <see cref="PipelineErrorKey"/> is about.</summary>
    public FormField PipelineFieldInError { get; private set; }

    /// <summary>Gets a value indicating whether somebody else changed the pipeline since the editor opened.</summary>
    public bool PipelineChangedElsewhere
        => !this.IsBusy && this.PipelineForm?.Original is { } original
            && this.Pipelines.Find(original.PipelineId) is { } current && !SamePipeline(original, current);

    /// <summary>Gets the pipeline awaiting the archive confirmation, or null.</summary>
    public DealPipelineSnapshot? PendingPipeline { get; private set; }

    /// <summary>Gets a value indicating whether it was changed since it was asked about.</summary>
    public bool PendingPipelineChanged
        => !this.IsBusy && this.PendingPipeline is { } pending
            && this.Pipelines.Find(pending.PipelineId) is { } current && !SamePipeline(pending, current);

    /// <summary>Gets a value indicating whether the server asked where the open deals go.</summary>
    public bool NeedsPipelineTarget { get; private set; }

    /// <summary>Gets the pipelines open deals can move to: every other one in use with a step.</summary>
    public IReadOnlyList<DealPipelineSnapshot> PipelineTargets
        => [.. this.Pipelines.Active.Where(p => p.PipelineId != this.PendingPipeline?.PipelineId && this.StepsOf(p.PipelineId).Count > 0)];

    /// <summary>Gets or sets the chosen target pipeline; empty while none is chosen or the chosen one left use.</summary>
    public Guid TargetPipelineId
    {
        get => this.PipelineTargets.Any(p => p.PipelineId == field) ? field : Guid.Empty;
        set;
    }

    /// <summary>Gets the steps of the chosen target pipeline.</summary>
    public IReadOnlyList<DealStageSnapshot> TargetSteps => this.StepsOf(this.TargetPipelineId);

    /// <summary>Gets or sets the chosen target step; the first of the chosen pipeline while none is chosen.</summary>
    public Guid TargetStageId
    {
        get => this.TargetSteps.Any(s => s.StageId == field) ? field
            : this.TargetSteps.Count > 0 ? this.TargetSteps[0].StageId : Guid.Empty;
        set;
    }

    /// <summary>Gets the localization key of the last pipeline archive error, or null.</summary>
    public string? PipelineArchiveErrorKey { get; private set; }

    /// <summary>Returns whether <paramref name="pipeline"/> can move one place: only shared ones and the member's own.</summary>
    public bool CanOrder(DealPipelineSnapshot pipeline)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        return pipeline is { IsArchived: false, CanChange: true }
            && (pipeline.OwnerMemberId == Guid.Empty || pipeline.OwnerMemberId == this.Pipelines.Me);
    }

    /// <summary>Returns the pipelines <paramref name="pipeline"/> is ordered with.</summary>
    public IReadOnlyList<DealPipelineSnapshot> GroupOf(DealPipelineSnapshot pipeline)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        return pipeline.OwnerMemberId == Guid.Empty ? this.Shared : this.Own;
    }

    /// <summary>Returns whether <paramref name="pipeline"/> can be made the default.</summary>
    public static bool CanBeDefault(DealPipelineSnapshot pipeline)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        return pipeline is { IsArchived: false, IsDefault: false, ForEverybody: true, CanChange: true }
            && pipeline.OwnerMemberId == Guid.Empty;
    }

    /// <summary>Opens the editor for a new pipeline.</summary>
    public void OpenCreatePipeline()
    {
        this.CancelPipeline();
        this.PipelineForm = new DealPipelineForm();
        this.PipelineErrorKey = null;
    }

    /// <summary>Opens the editor for an existing pipeline.</summary>
    public void OpenEditPipeline(DealPipelineSnapshot pipeline)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        this.CancelPipeline();
        DealPipelineForm form = new() { Original = pipeline, Name = pipeline.Name, ForEverybody = pipeline.ForEverybody };
        form.MemberIds.AddRange(pipeline.MemberIds);
        this.PipelineForm = form;
        this.PipelineErrorKey = null;
        this.ReadMemberNames();
    }

    /// <summary>Closes the editor and stops reading names.</summary>
    public void CancelPipeline()
    {
        _naming?.Cancel();
        _naming?.Dispose();
        _naming = null;
        this.PipelineForm = null;
    }

    /// <summary>Adds a member picked in the search.</summary>
    public void AddMember(Guid memberId, string name)
    {
        if (this.PipelineForm is not { } form || form.MemberIds.Contains(memberId))
        {
            return;
        }

        if (form.MemberIds.Count >= MaxPipelineMembers)
        {
            this.PipelineErrorKey = "Pipelines_Error_Members";
            return;
        }

        this.Names.Remember(memberId, name);
        form.MemberIds.Add(memberId);
        this.PipelineErrorKey = null;
    }

    /// <summary>Takes a member out; one whose name is not read stays.</summary>
    public void RemoveMember(Guid memberId)
    {
        if (this.Names.NameOf(memberId) is not null)
        {
            _ = this.PipelineForm?.MemberIds.Remove(memberId);
        }
    }

    /// <summary>Replaces what was typed with the other person's version.</summary>
    public void TakeTheirPipeline()
    {
        if (this.PipelineForm?.Original is { } original && this.Pipelines.Find(original.PipelineId) is { } current)
        {
            this.OpenEditPipeline(current);
        }
    }

    /// <summary>
    /// Keeps what was typed. A member the server no longer has was erased and could never be saved, so those leave the
    /// draft after a save was refused for it.
    /// </summary>
    public void KeepMyPipeline()
    {
        if (this.PipelineForm is not { Original: { } original } form || this.Pipelines.Find(original.PipelineId) is not { } current)
        {
            return;
        }

        if (!this.CanReadMembers)
        {
            form.MemberIds.Clear();
            form.MemberIds.AddRange(current.MemberIds);
        }
        else if (_refusedForMembers)
        {
            _ = form.MemberIds.RemoveAll(id => original.MemberIds.Contains(id) && !current.MemberIds.Contains(id));
        }

        form.Original = current;
        this.PipelineErrorKey = null;
    }

    /// <summary>Saves the editor and returns the id of the pipeline, or empty when it was refused.</summary>
    public async Task<Guid> SavePipelineAsync(CancellationToken ct = default)
    {
        IDealSocketClient? client = _client();
        DealPipelineForm? form = this.PipelineForm;
        if (form is null || this.IsBusy || this.PipelineChangedElsewhere)
        {
            return Guid.Empty;
        }

        if (client is null)
        {
            this.PipelineErrorKey = ScreenErrors.Network;
            return Guid.Empty;
        }

        string name = form.Name.Trim();
        if (name.Length is < 1 or > MaxNameLength)
        {
            this.PipelineErrorKey = "Pipelines_Error_Name";
            this.PipelineFieldInError = FormField.Name;
            return Guid.Empty;
        }

        if (form.PipelineId == Guid.Empty && this.LimitReached(form.Personal) is { } limit)
        {
            this.PipelineErrorKey = limit;
            return Guid.Empty;
        }

        bool own = form.IsOwn;
        bool everybody = !own && form.ForEverybody;
        DealPipelineDraft draft = new(form.PipelineId, name, form.PipelineId == Guid.Empty && own, everybody, own || everybody ? [] : [.. form.MemberIds]);
        if (draft.MemberIds.Count > MaxPipelineMembers)
        {
            this.PipelineErrorKey = "Pipelines_Error_Members";
            return Guid.Empty;
        }

        Guid saved = Guid.Empty;
        OpStatus answered = OpStatus.Ok;
        if (!await _command.RunAsync(
            async () =>
            {
                UpsertDealPipelineOutcome outcome = await client.UpsertDealPipelineAsync(draft, ct).ConfigureAwait(false);
                saved = outcome.PipelineId;
                return answered = outcome.Status;
            },
            k => this.PipelineErrorKey = k,
            ct,
            static status => status == OpStatus.Conflict ? "Pipelines_Error_Duplicate"
                : status == OpStatus.NotFound ? "Pipelines_Error_Gone"
                : ScreenErrors.ForStatus(status)).ConfigureAwait(false))
        {
            this.PipelineFieldInError = answered == OpStatus.Conflict ? FormField.Name : FormField.None;
            if (answered is OpStatus.Invalid or OpStatus.NotFound or OpStatus.Forbidden)
            {
                // The text is chosen from what the list then shows.
                await this.LoadAsync(ct).ConfigureAwait(false);
                if (answered == OpStatus.Invalid)
                {
                    string? reached = form.PipelineId == Guid.Empty ? this.LimitReached(form.Personal) : null;
                    bool defaultNarrowed = this.Pipelines.Find(form.PipelineId) is { IsDefault: true } && !everybody;
                    this.PipelineErrorKey = reached ?? (defaultNarrowed ? "Pipelines_Error_Default" : "Pipelines_Error_Invalid");
                    _refusedForMembers = reached is null && !defaultNarrowed;
                }
            }

            return Guid.Empty;
        }

        this.CancelPipeline();
        await this.LoadAsync(ct).ConfigureAwait(false);
        return saved;
    }

    /// <summary>Moves a shared pipeline, or one of the member's own, one place up (-1) or down (1) in its group.</summary>
    public async Task<bool> MovePipelineAsync(DealPipelineSnapshot pipeline, int offset, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        if (!this.CanOrder(pipeline))
        {
            return false;
        }

        Guid[] ids = [.. this.GroupOf(pipeline).Select(static p => p.PipelineId)];
        int from = Array.IndexOf(ids, pipeline.PipelineId);
        int to = from + offset;
        if (this.IsBusy || from < 0 || to < 0 || to >= ids.Length)
        {
            return false;
        }

        (ids[from], ids[to]) = (ids[to], ids[from]);
        return await this.PipelineCommandAsync(
            client => client.ReorderDealPipelinesAsync(ids, ct),
            static status => status is OpStatus.Invalid ? "Pipelines_Error_Order" : ScreenErrors.ForStatus(status),
            ct).ConfigureAwait(false);
    }

    /// <summary>Makes a shared pipeline for everybody the default.</summary>
    public Task<bool> SetDefaultAsync(DealPipelineSnapshot pipeline, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        return this.IsBusy || !CanBeDefault(pipeline)
            ? Task.FromResult(false)
            : this.PipelineCommandAsync(
                client => client.SetDefaultDealPipelineAsync(pipeline.PipelineId, ct),
                static status => status == OpStatus.Invalid ? "Pipelines_Error_Default_Choose"
                    : status == OpStatus.NotFound ? "Pipelines_Error_Gone"
                    : ScreenErrors.ForStatus(status),
                ct);
    }

    /// <summary>Restores an archived pipeline.</summary>
    public Task<bool> RestorePipelineAsync(DealPipelineSnapshot pipeline, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        if (this.IsBusy || pipeline is not { IsArchived: true, CanChange: true })
        {
            return Task.FromResult(false);
        }

        if (this.LimitReached(pipeline.OwnerMemberId != Guid.Empty ? pipeline.OwnerMemberId : null) is { } limit)
        {
            this.ListActionErrorKey = limit;
            return Task.FromResult(false);
        }

        return this.PipelineCommandAsync(
            client => client.ArchiveDealPipelineAsync(pipeline.PipelineId, false, Guid.Empty, ct),
            static status => status == OpStatus.Conflict ? "Pipelines_Error_RestoreDuplicate"
                : status == OpStatus.Invalid ? "Pipelines_Error_Limit"
                : status == OpStatus.NotFound ? "Pipelines_Error_Gone"
                : ScreenErrors.ForStatus(status),
            ct);
    }

    /// <summary>Asks to confirm archiving.</summary>
    public void RequestPipelineArchive(DealPipelineSnapshot pipeline)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        this.PendingPipeline = pipeline;
        this.NeedsPipelineTarget = false;
        this.TargetPipelineId = Guid.Empty;
        this.TargetStageId = Guid.Empty;
        this.PipelineArchiveErrorKey = null;
        this.ListActionErrorKey = null;
    }

    /// <summary>Closes the confirmation.</summary>
    public void CancelPipelineArchive() => this.PendingPipeline = null;

    /// <summary>
    /// Archives the confirmed pipeline. When open deals stand in it the server refuses; the dialog then asks for a
    /// pipeline and step, and the next confirmation names that step.
    /// </summary>
    public async Task<bool> ConfirmPipelineArchiveAsync(CancellationToken ct = default)
    {
        DealPipelineSnapshot? pipeline = this.PendingPipeline;
        IDealSocketClient? client = _client();
        if (pipeline is null || this.IsBusy)
        {
            return false;
        }

        if (client is null)
        {
            this.PipelineArchiveErrorKey = ScreenErrors.Network;
            return false;
        }

        if (this.Pipelines.Find(pipeline.PipelineId) is { IsDefault: true })
        {
            this.PipelineArchiveErrorKey = "Pipelines_Error_DefaultArchive";
            return false;
        }

        Guid target = this.NeedsPipelineTarget ? this.TargetStageId : Guid.Empty;
        if (this.NeedsPipelineTarget && (this.TargetPipelineId == Guid.Empty || target == Guid.Empty))
        {
            this.PipelineArchiveErrorKey = "Pipelines_Error_Target";
            return false;
        }

        OpStatus answered = OpStatus.Ok;
        if (!await _command.RunAsync(
            async () => answered = await client.ArchiveDealPipelineAsync(pipeline.PipelineId, true, target, ct).ConfigureAwait(false),
            k => this.PipelineArchiveErrorKey = k,
            ct,
            static status => status == OpStatus.NotFound ? "Pipelines_Error_Gone" : ScreenErrors.ForStatus(status)).ConfigureAwait(false))
        {
            if (answered == OpStatus.Conflict && target == Guid.Empty)
            {
                this.NeedsPipelineTarget = true;
                this.PipelineArchiveErrorKey = null;
            }
            else if (answered is OpStatus.Invalid or OpStatus.NotFound or OpStatus.Forbidden)
            {
                Guid chosen = this.TargetPipelineId;
                await this.LoadAsync(ct).ConfigureAwait(false);
                if (answered == OpStatus.Invalid)
                {
                    this.PipelineArchiveErrorKey = this.Pipelines.Find(pipeline.PipelineId) is { IsDefault: true }
                        ? "Pipelines_Error_DefaultArchive"
                        : this.PipelineTargets.All(p => p.PipelineId != chosen) || this.Pipelines.FindStage(target) is not { IsArchived: false }
                            ? "Pipelines_Error_TargetGone"
                            : "Pipelines_Error_Archive";
                }
            }

            return false;
        }

        this.PendingPipeline = null;
        await this.LoadAsync(ct).ConfigureAwait(false);
        return true;
    }

    private static bool SamePipeline(DealPipelineSnapshot a, DealPipelineSnapshot b)
        => a.Name == b.Name && a.ForEverybody == b.ForEverybody && a.IsArchived == b.IsArchived
            && a.MemberIds.Order().SequenceEqual(b.MemberIds.Order());

    // The limit a new or restored pipeline would break, or null. A personal one counts for its owner too.
    private string? LimitReached(bool personal) => this.LimitReached(personal ? this.Pipelines.Me : null);

    private string? LimitReached(Guid? owner)
        => this.Pipelines.Active.Count >= MaxPipelines ? "Pipelines_Error_Limit"
            : owner is { } of && this.Pipelines.Active.Count(p => p.OwnerMemberId == of) >= MaxOwnPipelines ? "Pipelines_Error_OwnLimit"
            : null;

    private async Task<bool> PipelineCommandAsync(
        Func<IDealSocketClient, Task<OpStatus>> send, Func<OpStatus, string> explain, CancellationToken ct)
    {
        IDealSocketClient? client = _client();
        if (client is null)
        {
            this.ListActionErrorKey = ScreenErrors.Network;
            return false;
        }

        bool done = await _command.RunAsync(() => send(client), k => this.ListActionErrorKey = k, ct, explain).ConfigureAwait(false);

        // After a refusal too: the pipelines are not the ones this was made from.
        await this.LoadAsync(ct).ConfigureAwait(false);
        return done;
    }

    // Names beyond the first page come in further rounds while the dialog is open.
    private void ReadMemberNames()
    {
        if (!this.CanReadMembers || _members() is null)
        {
            return;
        }

        _naming = new CancellationTokenSource();
        _ = this.ReadNamesAsync(_naming.Token);
    }

    private async Task ReadNamesAsync(CancellationToken ct)
    {
        Dictionary<Guid, int> tried = [];
        try
        {
            while (!ct.IsCancellationRequested && this.PipelineForm is { } form)
            {
                // Every one is passed, so that those of the first page are named at once; the lookups go to the front,
                // and whoever stayed unnamed there goes to the back.
                List<Guid> missing =
                [
                    .. form.MemberIds.Where(id => this.Names.NameOf(id) is null && tried.GetValueOrDefault(id) < NameTries)
                        .OrderBy(id => tried.GetValueOrDefault(id)),
                ];
                if (missing.Count > 0)
                {
                    await this.Names.ReadAsync(missing, ct).ConfigureAwait(false);
                    foreach (Guid id in missing.Take(MemberReading.LookupBudget).Where(id => this.Names.NameOf(id) is null))
                    {
                        tried[id] = tried.GetValueOrDefault(id) + 1;
                    }

                    this.Changed?.Invoke();
                }

                await Task.Delay(NameRound, _time, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // The dialog closed.
        }
    }
}

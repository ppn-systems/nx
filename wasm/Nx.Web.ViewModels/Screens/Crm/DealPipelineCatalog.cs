// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.Socket.Omnichannel.Customers;

namespace Nx.Web.ViewModels.Screens.Crm;

/// <summary>
/// The pipelines the server lists for the member, with their steps, as a CRM page holds them in memory: shared ones
/// first, then the member's own, then those of others.
/// </summary>
public sealed class DealPipelineCatalog
{
    private readonly Func<Guid> _me;
    private readonly HashSet<Guid> _asked = [];
    private IReadOnlyList<DealPipelineSnapshot> _all = [];

    /// <summary>Initializes an empty set for the member <paramref name="me"/> names.</summary>
    public DealPipelineCatalog(Func<Guid> me)
    {
        ArgumentNullException.ThrowIfNull(me);
        _me = me;
    }

    /// <summary>Gets every pipeline listed, archived ones last.</summary>
    public IReadOnlyList<DealPipelineSnapshot> All => _all;

    /// <summary>Gets the pipelines in use.</summary>
    public IReadOnlyList<DealPipelineSnapshot> Active => [.. _all.Where(static p => !p.IsArchived)];

    /// <summary>Gets a value indicating whether more than one pipeline is in use.</summary>
    public bool HasSeveral => _all.Count(static p => !p.IsArchived) > 1;

    /// <summary>Gets the pipeline deals start in, or the first one in use.</summary>
    public DealPipelineSnapshot? Default
        => _all.FirstOrDefault(static p => p is { IsDefault: true, IsArchived: false }) ?? _all.FirstOrDefault(static p => !p.IsArchived);

    /// <summary>Gets the member the set is for.</summary>
    public Guid Me => _me();

    /// <summary>Gets the owners of pipelines who are not the member, for their names to be read.</summary>
    public IEnumerable<Guid> Owners => _all.Select(static p => p.OwnerMemberId).Where(id => id != Guid.Empty && id != this.Me);

    /// <summary>Takes over a list of the server.</summary>
    public void Apply(IReadOnlyList<DealPipelineSnapshot> pipelines)
    {
        ArgumentNullException.ThrowIfNull(pipelines);
        Guid me = this.Me;
        _all =
        [
            .. pipelines
                .OrderBy(static p => p.IsArchived)
                .ThenBy(p => p.OwnerMemberId == Guid.Empty ? 0 : p.OwnerMemberId == me ? 1 : 2)
                .ThenBy(static p => p.SortOrder),
        ];
    }

    /// <summary>Forgets every pipeline.</summary>
    public void Clear()
    {
        _all = [];
        _asked.Clear();
    }

    /// <summary>Returns a pipeline, or null.</summary>
    public DealPipelineSnapshot? Find(Guid pipelineId) => _all.FirstOrDefault(p => p.PipelineId == pipelineId);

    /// <summary>Returns the pipeline a step belongs to, or null for a step not listed.</summary>
    public DealPipelineSnapshot? FindByStage(Guid stageId) => _all.FirstOrDefault(p => p.Stages.Any(s => s.StageId == stageId));

    /// <summary>Returns a step, or null.</summary>
    public DealStageSnapshot? FindStage(Guid stageId) => _all.SelectMany(static p => p.Stages).FirstOrDefault(s => s.StageId == stageId);

    /// <summary>Returns the steps in use of a pipeline, in order.</summary>
    public IReadOnlyList<DealStageSnapshot> ActiveStagesOf(Guid pipelineId)
        => this.Find(pipelineId) is { } pipeline
            ? [.. pipeline.Stages.Where(static s => !s.IsArchived).OrderBy(static s => s.SortOrder)]
            : [];

    /// <summary>
    /// Returns whether a step is listed nowhere and was not asked about before: a colleague's pipeline appears without
    /// an event when its first customer is moved there, so the pipelines are read once more for it.
    /// </summary>
    public bool IsNewStage(Guid stageId) => stageId != Guid.Empty && this.FindStage(stageId) is null && _asked.Add(stageId);

    /// <summary>Returns the pipelines a deal can move to: in use, the member's to use, and not the one it is in.</summary>
    public IReadOnlyList<DealPipelineSnapshot> Targets(Guid stageId)
    {
        Guid present = this.FindByStage(stageId)?.PipelineId ?? Guid.Empty;
        return [.. _all.Where(p => p is { IsArchived: false, CanUse: true } && p.PipelineId != present && this.ActiveStagesOf(p.PipelineId).Count > 0)];
    }

    /// <summary>Returns the pipeline and step the move dialog stands on, or null when nothing is offered.</summary>
    public (DealPipelineSnapshot Pipeline, DealStageSnapshot Stage)? Choice(DealMoveDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        IReadOnlyList<DealPipelineSnapshot> targets = this.Targets(draft.Deal.StageId);
        DealPipelineSnapshot? pipeline = targets.FirstOrDefault(p => p.PipelineId == draft.PipelineId) ?? (targets.Count > 0 ? targets[0] : null);
        if (pipeline is null)
        {
            return null;
        }

        IReadOnlyList<DealStageSnapshot> steps = this.ActiveStagesOf(pipeline.PipelineId);
        return (pipeline, steps.FirstOrDefault(s => s.StageId == draft.StageId) ?? steps[0]);
    }

    /// <summary>
    /// Returns what <paramref name="wanted"/>, the filters of an address, asks the server on <paramref name="surface"/>.
    /// With one pipeline no pipeline is named, so that customers with a task only stay in the list. With several, an
    /// unknown or archived one counts as none; a step of another pipeline is ignored; a board without a pipeline shows
    /// that of the step, or the default.
    /// </summary>
    public CrmQuery Resolve(CrmQuery wanted, CrmSurface surface)
    {
        ArgumentNullException.ThrowIfNull(wanted);
        if (surface == CrmSurface.Tasks)
        {
            return wanted;
        }

        IReadOnlyList<DealPipelineSnapshot> active = this.Active;
        if (active.Count <= 1)
        {
            bool elsewhere = this.FindByStage(wanted.StageId) is { } other && (active.Count == 0 || other.PipelineId != active[0].PipelineId);
            return wanted with { PipelineId = Guid.Empty, StageId = elsewhere ? Guid.Empty : wanted.StageId };
        }

        DealPipelineSnapshot? chosen = active.FirstOrDefault(p => p.PipelineId == wanted.PipelineId);
        DealPipelineSnapshot? ofStep = active.FirstOrDefault(p => this.ActiveStagesOf(p.PipelineId).Any(s => s.StageId == wanted.StageId));
        Guid step = ofStep is null || (chosen is not null && chosen != ofStep) ? Guid.Empty : wanted.StageId;
        if (surface == CrmSurface.Board)
        {
            chosen ??= ofStep ?? this.Default;
        }

        return wanted with { PipelineId = chosen?.PipelineId ?? Guid.Empty, StageId = step };
    }
}

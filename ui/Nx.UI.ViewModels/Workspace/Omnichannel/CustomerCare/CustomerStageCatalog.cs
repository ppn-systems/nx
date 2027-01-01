// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Platform.Abstractions;

namespace Nx.UI.ViewModels.Workspace.Omnichannel.CustomerCare;

/// <summary>
/// The pipelines of deals and their steps, read once when something first shows a step and read again on their pushes, on
/// a reconnect and on a step nobody knows. Many reasons at once make one read under way and at most one after it.
/// </summary>
internal sealed class CustomerStageCatalog : IDisposable
{
    private readonly ICustomerCareClient? _client;
    private readonly IUIDispatcher _dispatcher;
    private readonly IDisposable? _subscription;

    // The pipelines of the last read, and those of earlier reads the server no longer lists: their steps keep their names.
    private readonly Dictionary<Guid, CustomerPipeline> _gone = [];
    private List<CustomerPipeline> _listed = [];
    private Dictionary<Guid, (CustomerDealStage Stage, Guid PipelineId)> _stages = [];
    private HashSet<Guid> _retired = [];
    private HashSet<Guid> _dead = [];

    // Steps asked about that the last read did not know: none asks twice before a push, a reconnect or a retry.
    private readonly HashSet<Guid> _missed = [];

    private Task _reading = Task.CompletedTask;
    private bool _again;
    private bool _asked;
    private bool _everAsked;
    private bool _disposed;

    public CustomerStageCatalog(ICustomerCareClient? client, IUIDispatcher dispatcher)
    {
        _client = client;
        _dispatcher = dispatcher;
        _subscription = client?.SubscribePipelinesChanged(() => _dispatcher.Post(this.OnPush));
    }

    /// <summary>Raised on the UI thread when the pipelines or their steps were read.</summary>
    public event Action? Changed;

    /// <summary>Raised on the UI thread when a read got no list and nothing is known.</summary>
    public event Action? ReadFailed;

    /// <summary>True once a read answered.</summary>
    public bool IsKnown { get; private set; }

    /// <summary>The refusal of the last read while nothing is known.</summary>
    public OpStatus? Failure { get; private set; }

    /// <summary>The steps the last read retired: archived, or of a pipeline that was archived or is no longer listed.</summary>
    public IReadOnlySet<Guid> Retired => _retired;

    /// <summary>The listed pipelines that are not archived: the shared ones, then by owner, each in its owner's order.</summary>
    public IReadOnlyList<CustomerPipeline> Active
        => [.. _listed.Where(static p => !p.IsArchived).OrderBy(static p => p.OwnerMemberId != Guid.Empty)
            .ThenBy(static p => p.OwnerMemberId).ThenBy(static p => p.SortOrder)];

    /// <summary>Every listed pipeline, archived ones too.</summary>
    public IReadOnlyList<CustomerPipeline> Listed => _listed;

    /// <summary>The pipeline deals start in.</summary>
    public CustomerPipeline? Default
        => _listed.Find(static p => p.IsDefault && !p.IsArchived) ?? (this.Active is [CustomerPipeline first, ..] ? first : null);

    /// <summary>A pipeline by id, also one that is no longer listed.</summary>
    public CustomerPipeline? Pipeline(Guid pipelineId)
        => _listed.Find(p => p.PipelineId == pipelineId) ?? _gone.GetValueOrDefault(pipelineId);

    /// <summary>True while the server lists the pipeline.</summary>
    public bool IsListed(Guid pipelineId) => _listed.Exists(p => p.PipelineId == pipelineId);

    /// <summary>The steps a deal of a pipeline can stand on, in its order.</summary>
    public static IReadOnlyList<CustomerDealStage> StagesOf(CustomerPipeline? pipeline)
        => pipeline is null ? [] : [.. pipeline.Stages.Where(static s => !s.IsArchived).OrderBy(static s => s.SortOrder)];

    /// <summary>
    /// A step by id; archived when it takes no deal any more. A step nobody knows asks for another read.
    /// </summary>
    public CustomerDealStage? Find(Guid stageId)
    {
        if (stageId == Guid.Empty)
        {
            return null;
        }

        if (_stages.TryGetValue(stageId, out (CustomerDealStage Stage, Guid PipelineId) held))
        {
            return _dead.Contains(stageId) ? held.Stage with { IsArchived = true } : held.Stage;
        }

        if (!this.IsKnown)
        {
            this.EnsureLoaded();
        }
        else if (_missed.Add(stageId))
        {
            _ = this.ReadAsync();
        }

        return null;
    }

    /// <summary>The pipeline of a step; empty when the step is not known.</summary>
    public Guid PipelineOf(Guid stageId) => this.Find(stageId) is null ? Guid.Empty : _stages[stageId].PipelineId;

    /// <summary>Asks for the pipelines unless they were asked for already.</summary>
    public void EnsureLoaded()
    {
        if (!_asked)
        {
            _ = this.ReadAsync();
        }
    }

    /// <summary>Asks again: after a reconnect, a change of rights or a retry, pushes may have been missed.</summary>
    public void Reload()
    {
        if (_everAsked)
        {
            _missed.Clear();
            _ = this.ReadAsync();
        }
    }

    /// <summary>
    /// Reads now, or once more after the read under way; ends when a read sent after this call has been taken.
    /// </summary>
    public Task ReadAsync()
    {
        if (_disposed || _client is null)
        {
            return Task.CompletedTask;
        }

        _asked = true;
        _everAsked = true;
        if (!_reading.IsCompleted)
        {
            _again = true;
            return _reading;
        }

        TaskCompletionSource done = new();
        _reading = done.Task;
        _ = this.ReadLoopAsync(done);
        return done.Task;
    }

    public void Dispose()
    {
        _disposed = true;
        _subscription?.Dispose();
    }

    private void OnPush()
    {
        // A push is only a signal: what it carries are the steps of the default pipeline alone.
        if (_asked)
        {
            _missed.Clear();
            _ = this.ReadAsync();
        }
    }

    private async Task ReadLoopAsync(TaskCompletionSource done)
    {
        do
        {
            _again = false;
            (OpStatus status, IReadOnlyList<CustomerPipeline> pipelines) = await SessionCallGuard
                .RunAsync(() => _client!.LoadPipelinesAsync(), (OpStatus.Unavailable, []))
                .ConfigureAwait(true);
            if (_disposed)
            {
                break;
            }

            if (status == OpStatus.Ok)
            {
                this.Apply(pipelines);
            }
            else if (!_again && !this.IsKnown)
            {
                // Nothing is known: the next thing that asks reads again.
                _asked = false;
                this.Failure = status;
                this.ReadFailed?.Invoke();
            }
        }
        while (_again);

        done.SetResult();
    }

    private void Apply(IReadOnlyList<CustomerPipeline> pipelines)
    {
        foreach (CustomerPipeline pipeline in _listed)
        {
            _gone[pipeline.PipelineId] = pipeline;
        }

        _listed = [.. pipelines];
        foreach (CustomerPipeline pipeline in _listed)
        {
            _ = _gone.Remove(pipeline.PipelineId);
        }

        Dictionary<Guid, (CustomerDealStage, Guid)> stages = [];
        HashSet<Guid> dead = [];
        foreach ((CustomerPipeline pipeline, bool gone) in _listed.Select(static p => (p, false))
                     .Concat(_gone.Values.Select(static p => (p, true))))
        {
            foreach (CustomerDealStage stage in pipeline.Stages)
            {
                stages[stage.StageId] = (stage, pipeline.PipelineId);
                if (stage.IsArchived || pipeline.IsArchived || gone)
                {
                    _ = dead.Add(stage.StageId);
                }
            }
        }

        _stages = stages;
        _retired = [.. dead.Where(id => !_dead.Contains(id))];
        _dead = dead;
        this.IsKnown = true;
        this.Failure = null;
        this.Changed?.Invoke();
    }
}

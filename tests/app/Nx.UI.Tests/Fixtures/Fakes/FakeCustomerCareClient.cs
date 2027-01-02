// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Deals;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;

namespace Nx.UI.Tests.Fixtures.Fakes;

/// <summary>Deals and tasks in memory, with every call recorded and every answer in the test's hands.</summary>
internal sealed class FakeCustomerCareClient : ICustomerCareClient
{
    public static readonly Guid New = Guid.Parse("01930000-0000-7000-8000-00000000d001");
    public static readonly Guid Quoting = Guid.Parse("01930000-0000-7000-8000-00000000d002");
    public static readonly Guid Sales = Guid.Parse("01930000-0000-7000-8000-00000000d101");

    private Action<CustomerDeal>? _deal;
    private Action<Guid, CustomerTask?>? _task;
    private Action<CustomerTask>? _due;
    private Action? _pipelines;

    public List<CustomerDealStage> Stages { get; } =
    [
        new(New, "Mới", 0xFF3B82F6, 0, false),
        new(Quoting, "Báo giá", 0xFF22C55E, 1, false),
    ];

    /// <summary>
    /// The pipelines besides the default one, which holds <see cref="Stages"/> and is there unless a test names it here.
    /// </summary>
    public List<CustomerPipeline> Others { get; } = [];

    /// <summary>The answer a read of the pipelines gets.</summary>
    public OpStatus PipelinesStatus { get; set; } = OpStatus.Ok;

    /// <summary>Holds the next read of the pipelines; it answers with what was set when it was asked.</summary>
    public TaskCompletionSource? HoldPipelines { get; set; }

    public int PipelineReads { get; private set; }

    /// <summary>Every write of pipelines and steps, in order.</summary>
    public List<string> Shapes { get; } = [];

    /// <summary>The answer the next writes of pipelines and steps get, one each; then <see cref="OpStatus.Ok"/>.</summary>
    public Queue<OpStatus> ShapeAnswers { get; } = new();

    /// <summary>Changes what the fake lists when a write of pipelines is answered.</summary>
    public Action? OnShape { get; set; }

    public List<CustomerListEntry> Won { get; } = [];

    public List<CustomerListEntry> Lost { get; } = [];

    public Func<ClosedDealRequest, ClosedDealKey?, ClosedDealPage>? ClosedPage { get; set; }

    public List<(ClosedDealRequest Request, ClosedDealKey? After)> ClosedRequests { get; } = [];

    /// <summary>The totals of one pipeline, where they differ from <see cref="Totals"/>.</summary>
    public Dictionary<Guid, CustomerTotals> PipelineTotals { get; } = [];

    /// <summary>The answers of the next writes of deals, one each; then <see cref="Refusal"/>.</summary>
    public Queue<OpStatus> Refusals { get; } = new();

    public List<CustomerDeal> Deals { get; } = [];

    public List<CustomerTask> Tasks { get; } = [];

    public List<string> Calls { get; } = [];

    public CustomerTaskDraft? Draft { get; private set; }

    /// <summary>The answer the next write gets instead of doing anything.</summary>
    public OpStatus Refusal { get; set; } = OpStatus.Ok;

    /// <summary>The deal a refused write answers with.</summary>
    public CustomerDeal? Current { get; set; }

    /// <summary>Holds the next write until the test lets it go.</summary>
    public TaskCompletionSource? Hold { get; set; }

    /// <summary>Holds the next finishing of a task.</summary>
    public TaskCompletionSource? HoldFinish { get; set; }

    /// <summary>Holds the next read of deals.</summary>
    public TaskCompletionSource? HoldLoad { get; set; }

    public OpStatus LoadStatus { get; set; } = OpStatus.Ok;

    /// <summary>What the list answers, in order, as one page unless <see cref="Page"/> says otherwise.</summary>
    public List<CustomerListEntry> Customers { get; } = [];

    public Func<CustomerListRequest, CustomerListKey?, CustomerListPage>? Page { get; set; }

    public OpStatus ListStatus { get; set; } = OpStatus.Ok;

    public CustomerTotals Totals { get; set; } = new(OpStatus.Ok, 3, 1, 1, 1, [new(New, 2, 7_000_000)]);

    public List<(CustomerListRequest Request, CustomerListKey? After)> Requests { get; } = [];

    public List<(bool Mine, DateTimeOffset EndOfDayUtc, Guid PipelineId)> TotalsRequests { get; } = [];

    public Dictionary<Guid, string> Names { get; } = [];

    /// <summary>Holds the next read of the list.</summary>
    public TaskCompletionSource? HoldList { get; set; }

    /// <summary>Holds the next read of the tasks.</summary>
    public TaskCompletionSource? HoldTasks { get; set; }

    public int TaskReads { get; private set; }

    /// <summary>Holds the next read of names.</summary>
    public TaskCompletionSource? HoldNames { get; set; }

    /// <summary>Holds the next setting of a task.</summary>
    public TaskCompletionSource? HoldSet { get; set; }

    /// <summary>Holds the next read of the totals; it answers with what was set when it was asked.</summary>
    public TaskCompletionSource? HoldTotals { get; set; }

    public int DealListeners => _deal?.GetInvocationList().Length ?? 0;

    public int TaskListeners => _task?.GetInvocationList().Length ?? 0;

    public bool HearsPipelines => _pipelines is not null;

    public async Task<CustomerListPage> LoadCustomersAsync(CustomerListRequest request, CustomerListKey? after, CancellationToken ct = default)
    {
        this.Requests.Add((request, after));
        CustomerListPage answer = this.Page?.Invoke(request, after)
            ?? new(this.ListStatus, this.ListStatus == OpStatus.Ok ? [.. this.Customers] : [], null);
        if (this.HoldList is { } hold)
        {
            this.HoldList = null;
            await hold.Task.ConfigureAwait(true);
        }

        return answer;
    }

    public Task<CustomerTotals> LoadCustomerTotalsAsync(bool mine, DateTimeOffset endOfDayUtc, Guid pipelineId, CancellationToken ct = default)
    {
        this.TotalsRequests.Add((mine, endOfDayUtc, pipelineId));
        CustomerTotals answer = this.PipelineTotals.GetValueOrDefault(pipelineId) ?? this.Totals;
        if (this.HoldTotals is not { } hold)
        {
            return Task.FromResult(answer);
        }

        this.HoldTotals = null;
        return HeldAsync();

        async Task<CustomerTotals> HeldAsync()
        {
            await hold.Task.ConfigureAwait(true);
            return answer;
        }
    }

    public async Task<IReadOnlyDictionary<Guid, string>> LoadMemberNamesAsync(IReadOnlyList<Guid> memberIds, CancellationToken ct = default)
    {
        this.Calls.Add($"names {memberIds.Count}");
        Dictionary<Guid, string> answer = memberIds.Where(this.Names.ContainsKey).ToDictionary(static id => id, id => this.Names[id]);
        if (this.HoldNames is { } hold)
        {
            this.HoldNames = null;
            await hold.Task.ConfigureAwait(true);
        }

        return answer;
    }

    public void PushDeal(CustomerDeal deal) => _deal?.Invoke(deal);

    public void PushTask(Guid contactId, CustomerTask? task) => _task?.Invoke(contactId, task);

    public void PushDue(CustomerTask task) => _due!(task);

    /// <summary>The default pipeline now holds these steps, and the push says that something changed.</summary>
    public void PushStages(params CustomerDealStage[] stages)
    {
        this.Stages.Clear();
        this.Stages.AddRange(stages);
        this.PushPipelines();
    }

    public void PushPipelines() => _pipelines?.Invoke();

    public CustomerPipeline Default => new(Sales, "Bán hàng", 0, false, Guid.Empty, true, true, [.. this.Stages]);

    public async Task<(OpStatus Status, IReadOnlyList<CustomerPipeline> Pipelines)> LoadPipelinesAsync(CancellationToken ct = default)
    {
        this.PipelineReads++;
        (OpStatus, IReadOnlyList<CustomerPipeline>) answer = this.PipelinesStatus == OpStatus.Ok
            ? (OpStatus.Ok, this.Others.Exists(static p => p.PipelineId == Sales) ? [.. this.Others] : [this.Default, .. this.Others])
            : (this.PipelinesStatus, []);
        if (this.HoldPipelines is { } hold)
        {
            this.HoldPipelines = null;
            await hold.Task.ConfigureAwait(true);
        }

        return answer;
    }

    public Task<OpStatus> SavePipelineAsync(Guid pipelineId, string name, CancellationToken ct = default)
        => Task.FromResult(this.Shape($"pipeline {pipelineId} {name}"));

    public Task<OpStatus> ArchivePipelineAsync(Guid pipelineId, bool archived, Guid moveToStageId, CancellationToken ct = default)
        => Task.FromResult(this.Shape($"archive pipeline {pipelineId} {archived} {moveToStageId}"));

    public Task<OpStatus> ReorderPipelinesAsync(IReadOnlyList<Guid> pipelineIds, CancellationToken ct = default)
        => Task.FromResult(this.Shape($"order pipelines {string.Join(' ', pipelineIds)}"));

    public Task<OpStatus> SaveStageAsync(Guid pipelineId, Guid stageId, string name, uint colorArgb, CancellationToken ct = default)
        => throw new NotSupportedException();

    public Task<OpStatus> ArchiveStageAsync(Guid stageId, bool archived, Guid moveToStageId, CancellationToken ct = default)
        => Task.FromResult(this.Shape($"archive stage {stageId} {archived} {moveToStageId}"));

    public Task<OpStatus> ReorderStagesAsync(IReadOnlyList<Guid> stageIds, CancellationToken ct = default)
        => Task.FromResult(this.Shape($"order stages {string.Join(' ', stageIds)}"));

    public Task<ClosedDealPage> LoadClosedDealsAsync(ClosedDealRequest request, ClosedDealKey? after, CancellationToken ct = default)
    {
        this.ClosedRequests.Add((request, after));
        return Task.FromResult(this.ClosedPage?.Invoke(request, after)
            ?? new(OpStatus.Ok, [.. request.Outcome == DealOutcome.Won ? this.Won : this.Lost], null));
    }

    private OpStatus Shape(string call)
    {
        this.Shapes.Add(call);
        OpStatus status = this.ShapeAnswers.Count > 0 ? this.ShapeAnswers.Dequeue() : OpStatus.Ok;
        this.OnShape?.Invoke();
        return status;
    }

    public async Task<CustomerDeals> LoadDealsAsync(Guid contactId, CancellationToken ct = default)
    {
        this.Calls.Add($"deals {contactId}");
        CustomerDeals answer = new(this.LoadStatus, [.. this.Deals.Where(d => d.ContactId == contactId)]);
        if (this.HoldLoad is { } hold)
        {
            this.HoldLoad = null;
            await hold.Task.ConfigureAwait(true);
        }

        return answer;
    }

    public async Task<CustomerTasks> LoadTasksAsync(Guid contactId, CancellationToken ct = default)
    {
        this.TaskReads++;
        CustomerTasks answer = new(
            this.LoadStatus,
            this.Tasks.FirstOrDefault(t => t.ContactId == contactId && t.DoneAtUtc is null),
            [.. this.Tasks.Where(t => t.ContactId == contactId && t.DoneAtUtc is not null)]);
        if (this.HoldTasks is { } hold)
        {
            this.HoldTasks = null;
            await hold.Task.ConfigureAwait(true);
        }

        return answer;
    }

    public Task<CustomerDealWriteOutcome> OpenDealAsync(Guid contactId, Guid conversationId, Guid pipelineId, CancellationToken ct = default)
        => this.WriteAsync(
            pipelineId == Guid.Empty ? $"open {contactId} {conversationId}" : $"open {contactId} {conversationId} in {pipelineId}",
            () => new(
                Guid.CreateVersion7(), contactId, this.Others.Find(p => p.PipelineId == pipelineId)?.Stages[0].StageId ?? New,
                string.Empty, null, DealOutcome.Open, DealLostReason.None, null, 1));

    public Task<CustomerDealWriteOutcome> UpdateDealAsync(Guid dealId, long version, string need, long? amount, CancellationToken ct = default)
        => this.WriteAsync($"update {version} {need} {amount}", () => this.Find(dealId) with { Need = need, Amount = amount, Version = version + 1 });

    public Task<CustomerDealWriteOutcome> MoveDealAsync(Guid dealId, long version, Guid stageId, CancellationToken ct = default)
        => this.WriteAsync($"move {version} {stageId}", () => this.Find(dealId) with { StageId = stageId, Version = version + 1 });

    public Task<CustomerDealWriteOutcome> WinDealAsync(Guid dealId, long version, long amount, CancellationToken ct = default)
        => this.WriteAsync($"win {version} {amount}", () => this.Find(dealId) with { Outcome = DealOutcome.Won, Amount = amount, ClosedAtUtc = new DateTimeOffset(2026, 12, 18, 13, 0, 0, TimeSpan.Zero), Version = version + 1 });

    public Task<CustomerDealWriteOutcome> LoseDealAsync(Guid dealId, long version, DealLostReason reason, CancellationToken ct = default)
        => this.WriteAsync($"lose {version} {reason}", () => this.Find(dealId) with { Outcome = DealOutcome.Lost, LostReason = reason, ClosedAtUtc = new DateTimeOffset(2026, 12, 18, 13, 0, 0, TimeSpan.Zero), Version = version + 1 });

    public Task<CustomerDealWriteOutcome> ReopenDealAsync(Guid dealId, long version, CancellationToken ct = default)
        => this.WriteAsync($"reopen {version}", () => this.Find(dealId) with { Outcome = DealOutcome.Open, LostReason = DealLostReason.None, ClosedAtUtc = null, Version = version + 1 });

    public async Task<CustomerTaskWriteOutcome> SetTaskAsync(Guid conversationId, CustomerTaskDraft draft, CancellationToken ct = default)
    {
        this.Calls.Add($"set {conversationId}");
        this.Draft = draft;
        if (this.HoldSet is { } hold)
        {
            this.HoldSet = null;
            await hold.Task.ConfigureAwait(true);
        }

        if (this.Refusal != OpStatus.Ok)
        {
            return new CustomerTaskWriteOutcome(this.Refusal, null);
        }

        CustomerTask task = new(Guid.CreateVersion7(), ChannelVmContact, conversationId, draft.Kind, draft.Note, draft.DueAtUtc, 1, null);
        this.Tasks.Add(task);
        return new CustomerTaskWriteOutcome(OpStatus.Ok, task);
    }

    public Task<CustomerTaskWriteOutcome> SetContactTaskAsync(Guid contactId, CustomerTaskDraft draft, CancellationToken ct = default)
    {
        this.Calls.Add($"set contact {contactId}");
        this.Draft = draft;
        if (this.Refusal != OpStatus.Ok)
        {
            return Task.FromResult(new CustomerTaskWriteOutcome(this.Refusal, null));
        }

        CustomerTask task = new(Guid.CreateVersion7(), contactId, Guid.Empty, draft.Kind, draft.Note, draft.DueAtUtc, 1, null);
        _ = this.Tasks.RemoveAll(t => t.ContactId == contactId && t.DoneAtUtc is null);
        this.Tasks.Add(task);
        return Task.FromResult(new CustomerTaskWriteOutcome(OpStatus.Ok, task));
    }

    public Task<(OpStatus Status, string Name)> LoadCustomerNameAsync(Guid contactId, CancellationToken ct = default)
        => Task.FromResult((this.LoadStatus, this.LoadStatus == OpStatus.Ok ? this.Names.GetValueOrDefault(contactId, string.Empty) : string.Empty));

    public async Task<CustomerTaskWriteOutcome> FinishTaskAsync(CustomerTask task, CancellationToken ct = default)
    {
        this.Calls.Add($"finish {task.Version}");
        if (this.Refusal != OpStatus.Ok)
        {
            return new CustomerTaskWriteOutcome(this.Refusal, null);
        }

        _ = this.Tasks.RemoveAll(t => t.TaskId == task.TaskId);
        this.Tasks.Add(task with { DoneAtUtc = new DateTimeOffset(2026, 12, 18, 13, 0, 0, TimeSpan.Zero) });
        if (this.HoldFinish is { } hold)
        {
            this.HoldFinish = null;
            await hold.Task.ConfigureAwait(true);
        }

        return new CustomerTaskWriteOutcome(OpStatus.Ok, null);
    }

    public IDisposable SubscribeDealChanged(Action<CustomerDeal> onChanged)
    {
        _deal += onChanged;
        return new Subscription(() => _deal -= onChanged);
    }

    public IDisposable SubscribePipelinesChanged(Action onChanged)
    {
        _pipelines = onChanged;
        return new Subscription(() => _pipelines = null);
    }

    public IDisposable SubscribeTaskChanged(Action<Guid, CustomerTask?> onChanged)
    {
        _task += onChanged;
        return new Subscription(() => _task -= onChanged);
    }

    public IDisposable SubscribeTaskDue(Action<CustomerTask> onDue)
    {
        _due += onDue;
        return new Subscription(() => _due -= onDue);
    }

    private static Guid ChannelVmContact => Omnichannel.ChannelVmFixture.Contact;

    private sealed class Subscription(Action dispose) : IDisposable
    {
        public void Dispose() => dispose();
    }

    private CustomerDeal Find(Guid dealId) => this.Deals.First(d => d.DealId == dealId);

    private async Task<CustomerDealWriteOutcome> WriteAsync(string call, Func<CustomerDeal> apply)
    {
        this.Calls.Add(call);
        if (this.Hold is { } hold)
        {
            this.Hold = null;
            await hold.Task.ConfigureAwait(true);
        }

        OpStatus refusal = this.Refusals.Count > 0 ? this.Refusals.Dequeue() : this.Refusal;
        if (refusal != OpStatus.Ok)
        {
            return new CustomerDealWriteOutcome(refusal, this.Current);
        }

        CustomerDeal deal = apply();
        _ = this.Deals.RemoveAll(d => d.DealId == deal.DealId);
        this.Deals.Insert(0, deal);
        return new CustomerDealWriteOutcome(OpStatus.Ok, deal);
    }
}

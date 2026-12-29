// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Deals;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;

namespace Nx.UI.Tests.Fixtures;

/// <summary>Deals and tasks in memory, with every call recorded and every answer in the test's hands.</summary>
internal sealed class FakeCustomerCareClient : ICustomerCareClient
{
    public static readonly Guid New = Guid.Parse("01930000-0000-7000-8000-00000000d001");
    public static readonly Guid Quoting = Guid.Parse("01930000-0000-7000-8000-00000000d002");

    private Action<CustomerDeal>? _deal;
    private Action<Guid, CustomerTask?>? _task;
    private Action<CustomerTask>? _due;
    private Action<IReadOnlyList<CustomerDealStage>>? _stages;

    public List<CustomerDealStage> Stages { get; } =
    [
        new(New, "Mới", 0xFF3B82F6, 0, false),
        new(Quoting, "Báo giá", 0xFF22C55E, 1, false),
    ];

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

    public List<(bool Mine, DateTimeOffset EndOfDayUtc)> TotalsRequests { get; } = [];

    public Dictionary<Guid, string> Names { get; } = [];

    /// <summary>Holds the next read of the list.</summary>
    public TaskCompletionSource? HoldList { get; set; }

    /// <summary>Holds the next setting of a task.</summary>
    public TaskCompletionSource? HoldSet { get; set; }

    /// <summary>Holds the next read of the totals; it answers with what was set when it was asked.</summary>
    public TaskCompletionSource? HoldTotals { get; set; }

    public int DealListeners => _deal?.GetInvocationList().Length ?? 0;

    public int TaskListeners => _task?.GetInvocationList().Length ?? 0;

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

    public Task<CustomerTotals> LoadCustomerTotalsAsync(bool mine, DateTimeOffset endOfDayUtc, CancellationToken ct = default)
    {
        this.TotalsRequests.Add((mine, endOfDayUtc));
        CustomerTotals answer = this.Totals;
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

    public Task<IReadOnlyDictionary<Guid, string>> LoadMemberNamesAsync(IReadOnlyList<Guid> memberIds, CancellationToken ct = default)
    {
        this.Calls.Add($"names {memberIds.Count}");
        return Task.FromResult<IReadOnlyDictionary<Guid, string>>(
            memberIds.Where(this.Names.ContainsKey).ToDictionary(static id => id, id => this.Names[id]));
    }

    public void PushDeal(CustomerDeal deal) => _deal?.Invoke(deal);

    public void PushTask(Guid contactId, CustomerTask? task) => _task?.Invoke(contactId, task);

    public void PushDue(CustomerTask task) => _due!(task);

    public void PushStages(params CustomerDealStage[] stages) => _stages!(stages);

    public Task<(OpStatus Status, IReadOnlyList<CustomerDealStage> Stages)> LoadStagesAsync(CancellationToken ct = default)
        => Task.FromResult<(OpStatus, IReadOnlyList<CustomerDealStage>)>((OpStatus.Ok, [.. this.Stages]));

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

    public Task<CustomerTasks> LoadTasksAsync(Guid contactId, CancellationToken ct = default)
        => Task.FromResult(new CustomerTasks(
            this.LoadStatus,
            this.Tasks.FirstOrDefault(t => t.ContactId == contactId && t.DoneAtUtc is null),
            [.. this.Tasks.Where(t => t.ContactId == contactId && t.DoneAtUtc is not null)]));

    public Task<CustomerDealWrite> OpenDealAsync(Guid contactId, Guid conversationId, CancellationToken ct = default)
        => this.WriteAsync($"open {contactId} {conversationId}", () => new(Guid.CreateVersion7(), contactId, New, string.Empty, null, DealOutcome.Open, DealLostReason.None, null, 1));

    public Task<CustomerDealWrite> UpdateDealAsync(Guid dealId, long version, string need, long? amount, CancellationToken ct = default)
        => this.WriteAsync($"update {version} {need} {amount}", () => this.Find(dealId) with { Need = need, Amount = amount, Version = version + 1 });

    public Task<CustomerDealWrite> MoveDealAsync(Guid dealId, long version, Guid stageId, CancellationToken ct = default)
        => this.WriteAsync($"move {version} {stageId}", () => this.Find(dealId) with { StageId = stageId, Version = version + 1 });

    public Task<CustomerDealWrite> WinDealAsync(Guid dealId, long version, long amount, CancellationToken ct = default)
        => this.WriteAsync($"win {version} {amount}", () => this.Find(dealId) with { Outcome = DealOutcome.Won, Amount = amount, ClosedAtUtc = new DateTimeOffset(2026, 12, 18, 13, 0, 0, TimeSpan.Zero), Version = version + 1 });

    public Task<CustomerDealWrite> LoseDealAsync(Guid dealId, long version, DealLostReason reason, CancellationToken ct = default)
        => this.WriteAsync($"lose {version} {reason}", () => this.Find(dealId) with { Outcome = DealOutcome.Lost, LostReason = reason, ClosedAtUtc = new DateTimeOffset(2026, 12, 18, 13, 0, 0, TimeSpan.Zero), Version = version + 1 });

    public Task<CustomerDealWrite> ReopenDealAsync(Guid dealId, long version, CancellationToken ct = default)
        => this.WriteAsync($"reopen {version}", () => this.Find(dealId) with { Outcome = DealOutcome.Open, LostReason = DealLostReason.None, ClosedAtUtc = null, Version = version + 1 });

    public async Task<CustomerTaskWrite> SetTaskAsync(Guid conversationId, CustomerTaskDraft draft, CancellationToken ct = default)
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
            return new CustomerTaskWrite(this.Refusal, null);
        }

        CustomerTask task = new(Guid.CreateVersion7(), ChannelVmContact, conversationId, draft.Kind, draft.Note, draft.DueAtUtc, 1, null);
        this.Tasks.Add(task);
        return new CustomerTaskWrite(OpStatus.Ok, task);
    }

    public Task<CustomerTaskWrite> SetContactTaskAsync(Guid contactId, CustomerTaskDraft draft, CancellationToken ct = default)
    {
        this.Calls.Add($"set contact {contactId}");
        this.Draft = draft;
        if (this.Refusal != OpStatus.Ok)
        {
            return Task.FromResult(new CustomerTaskWrite(this.Refusal, null));
        }

        CustomerTask task = new(Guid.CreateVersion7(), contactId, Guid.Empty, draft.Kind, draft.Note, draft.DueAtUtc, 1, null);
        _ = this.Tasks.RemoveAll(t => t.ContactId == contactId && t.DoneAtUtc is null);
        this.Tasks.Add(task);
        return Task.FromResult(new CustomerTaskWrite(OpStatus.Ok, task));
    }

    public Task<(OpStatus Status, string Name)> LoadCustomerNameAsync(Guid contactId, CancellationToken ct = default)
        => Task.FromResult((this.LoadStatus, this.LoadStatus == OpStatus.Ok ? this.Names.GetValueOrDefault(contactId, string.Empty) : string.Empty));

    public async Task<CustomerTaskWrite> FinishTaskAsync(CustomerTask task, CancellationToken ct = default)
    {
        this.Calls.Add($"finish {task.Version}");
        if (this.Refusal != OpStatus.Ok)
        {
            return new CustomerTaskWrite(this.Refusal, null);
        }

        _ = this.Tasks.RemoveAll(t => t.TaskId == task.TaskId);
        this.Tasks.Add(task with { DoneAtUtc = new DateTimeOffset(2026, 12, 18, 13, 0, 0, TimeSpan.Zero) });
        if (this.HoldFinish is { } hold)
        {
            this.HoldFinish = null;
            await hold.Task.ConfigureAwait(true);
        }

        return new CustomerTaskWrite(OpStatus.Ok, null);
    }

    public IDisposable SubscribeDealChanged(Action<CustomerDeal> onChanged)
    {
        _deal += onChanged;
        return new Subscription(() => _deal -= onChanged);
    }

    public IDisposable SubscribeStagesChanged(Action<IReadOnlyList<CustomerDealStage>> onChanged)
    {
        _stages = onChanged;
        return new Subscription(static () => { });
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

    private async Task<CustomerDealWrite> WriteAsync(string call, Func<CustomerDeal> apply)
    {
        this.Calls.Add(call);
        if (this.Hold is { } hold)
        {
            this.Hold = null;
            await hold.Task.ConfigureAwait(true);
        }

        if (this.Refusal != OpStatus.Ok)
        {
            return new CustomerDealWrite(this.Refusal, this.Current);
        }

        CustomerDeal deal = apply();
        _ = this.Deals.RemoveAll(d => d.DealId == deal.DealId);
        this.Deals.Insert(0, deal);
        return new CustomerDealWrite(OpStatus.Ok, deal);
    }
}

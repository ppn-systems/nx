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

    public void PushDeal(CustomerDeal deal) => _deal!(deal);

    public void PushTask(Guid contactId, CustomerTask? task) => _task!(contactId, task);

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
        if (this.Refusal != OpStatus.Ok)
        {
            return new CustomerTaskWrite(this.Refusal, null);
        }

        CustomerTask task = new(Guid.CreateVersion7(), ChannelVmContact, conversationId, draft.Kind, draft.Note, draft.DueAtUtc, 1, null);
        this.Tasks.Add(task);
        await Task.CompletedTask.ConfigureAwait(true);
        return new CustomerTaskWrite(OpStatus.Ok, task);
    }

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
        _deal = onChanged;
        return new Subscription();
    }

    public IDisposable SubscribeStagesChanged(Action<IReadOnlyList<CustomerDealStage>> onChanged)
    {
        _stages = onChanged;
        return new Subscription();
    }

    public IDisposable SubscribeTaskChanged(Action<Guid, CustomerTask?> onChanged)
    {
        _task = onChanged;
        return new Subscription();
    }

    public IDisposable SubscribeTaskDue(Action<CustomerTask> onDue)
    {
        _due = onDue;
        return new Subscription();
    }

    private static Guid ChannelVmContact => Omnichannel.ChannelVmFixture.Contact;

    private sealed class Subscription : IDisposable
    {
        public void Dispose()
        {
        }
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

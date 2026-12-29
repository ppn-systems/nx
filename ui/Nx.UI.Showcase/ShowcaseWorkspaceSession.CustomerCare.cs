// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Contracts.Omnichannel.FollowUps;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;

namespace Nx.UI.Showcase;

public sealed partial class ShowcaseWorkspaceSession
{
    private ShowcaseCustomerCareClient? _customerCare;

    /// <inheritdoc />
    public ICustomerCareClient? CustomerCareClient => _customerCare;

    // One customer with an open deal and a task for today, one without a deal whose task is overdue.
    private void SeedCustomerCare(DateTimeOffset now)
    {
        _customerCare = new ShowcaseCustomerCareClient(_time, _rooms, room => this.OmnichannelConversationChanged?.Invoke(room));
        _customerCare.Seed(now);
    }

    private sealed class ShowcaseCustomerCareClient(
        TimeProvider time,
        Dictionary<Guid, ConversationRoomItem> rooms,
        Action<ConversationRoomItem> raise) : ICustomerCareClient
    {
        private readonly List<CustomerDealStage> _stages =
        [
            new(Guid.Parse("01930000-0000-7000-8000-00000000a001"), "Mới", 0xFF64748B, 0, false),
            new(Guid.Parse("01930000-0000-7000-8000-00000000a002"), "Tư vấn", 0xFF2563EB, 1, false),
            new(Guid.Parse("01930000-0000-7000-8000-00000000a003"), "Báo giá", 0xFFB45309, 2, false),
        ];

        private readonly List<CustomerDeal> _deals = [];
        private readonly List<CustomerTask> _tasks = [];

        private event Action<CustomerDeal>? DealChanged;

        private event Action<Guid, CustomerTask?>? TaskChanged;

        public void Seed(DateTimeOffset now)
        {
            Guid lanAnh = Guid.Parse("01930000-0000-7000-8000-000000009001");
            Guid tuanKiet = Guid.Parse("01930000-0000-7000-8000-000000009002");
            Guid lanAnhRoom = Guid.Parse("01930000-0000-7000-8000-000000002001");
            Guid tuanKietRoom = Guid.Parse("01930000-0000-7000-8000-000000002002");

            // The seeded conversations name no contact of their own; the card belongs to a contact.
            this.Link(lanAnhRoom, lanAnh);
            this.Link(tuanKietRoom, tuanKiet);

            _deals.Add(new(Guid.CreateVersion7(), lanAnh, _stages[2].StageId, "Gói 150 nhân sự", 45_000_000, DealOutcome.Open, DealLostReason.None, null, 1));
            _deals.Add(new(Guid.CreateVersion7(), lanAnh, _stages[2].StageId, "Gói dùng thử", 5_000_000, DealOutcome.Won, DealLostReason.None, now.AddDays(-40), 3));
            _deals.Add(new(Guid.CreateVersion7(), lanAnh, _stages[2].StageId, "Gói 80 nhân sự", 85_000_000, DealOutcome.Won, DealLostReason.None, now.AddDays(-200), 2));
            _deals.Add(new(Guid.CreateVersion7(), tuanKiet, _stages[1].StageId, "Ứng dụng điện thoại", null, DealOutcome.Lost, DealLostReason.NotNow, now.AddDays(-12), 2));
            _tasks.Add(new(Guid.CreateVersion7(), lanAnh, lanAnhRoom, FollowUpKind.Call, "Gửi báo giá", now.AddMinutes(90), 1, null));
            _tasks.Add(new(Guid.CreateVersion7(), tuanKiet, tuanKietRoom, FollowUpKind.Message, string.Empty, now.AddHours(-20), 1, null));
            this.Mirror(lanAnh);
            this.Mirror(tuanKiet);
        }

        public Task<(OpStatus Status, IReadOnlyList<CustomerDealStage> Stages)> LoadStagesAsync(CancellationToken ct = default)
            => Task.FromResult<(OpStatus, IReadOnlyList<CustomerDealStage>)>((OpStatus.Ok, [.. _stages]));

        public Task<CustomerDeals> LoadDealsAsync(Guid contactId, CancellationToken ct = default)
            => Task.FromResult(new CustomerDeals(
                OpStatus.Ok,
                [.. _deals.Where(d => d.ContactId == contactId).OrderBy(static d => d.Outcome != DealOutcome.Open).ThenByDescending(static d => d.ClosedAtUtc)]));

        public Task<CustomerDealWrite> OpenDealAsync(Guid contactId, Guid conversationId, CancellationToken ct = default)
        {
            if (_deals.Find(d => d.ContactId == contactId && d.Outcome == DealOutcome.Open) is { } open)
            {
                return Task.FromResult(new CustomerDealWrite(OpStatus.Conflict, open));
            }

            CustomerDeal deal = new(Guid.CreateVersion7(), contactId, _stages[0].StageId, string.Empty, null, DealOutcome.Open, DealLostReason.None, null, 1);
            _deals.Add(deal);
            return Task.FromResult(this.Changed(deal));
        }

        public Task<CustomerDealWrite> UpdateDealAsync(Guid dealId, long version, string need, long? amount, CancellationToken ct = default)
            => this.Write(dealId, version, d => d with { Need = need.Trim(), Amount = amount });

        public Task<CustomerDealWrite> MoveDealAsync(Guid dealId, long version, Guid stageId, CancellationToken ct = default)
            => this.Write(dealId, version, d => d with { StageId = stageId });

        public Task<CustomerDealWrite> WinDealAsync(Guid dealId, long version, long amount, CancellationToken ct = default)
            => this.Write(dealId, version, d => d with { Outcome = DealOutcome.Won, Amount = amount, ClosedAtUtc = time.GetUtcNow() });

        public Task<CustomerDealWrite> LoseDealAsync(Guid dealId, long version, DealLostReason reason, CancellationToken ct = default)
            => this.Write(dealId, version, d => d with { Outcome = DealOutcome.Lost, LostReason = reason, ClosedAtUtc = time.GetUtcNow() });

        public Task<CustomerDealWrite> ReopenDealAsync(Guid dealId, long version, CancellationToken ct = default)
            => this.Write(dealId, version, d => d with { Outcome = DealOutcome.Open, LostReason = DealLostReason.None, ClosedAtUtc = null });

        public Task<CustomerTasks> LoadTasksAsync(Guid contactId, CancellationToken ct = default)
            => Task.FromResult(new CustomerTasks(
                OpStatus.Ok,
                _tasks.Find(t => t.ContactId == contactId && t.DoneAtUtc is null),
                [.. _tasks.Where(t => t.ContactId == contactId && t.DoneAtUtc is not null).OrderByDescending(static t => t.DoneAtUtc)]));

        public Task<CustomerTaskWrite> SetTaskAsync(Guid conversationId, CustomerTaskDraft draft, CancellationToken ct = default)
        {
            if (!rooms.TryGetValue(conversationId, out ConversationRoomItem? room))
            {
                return Task.FromResult(new CustomerTaskWrite(OpStatus.NotFound, null));
            }

            Guid contactId = room.ChannelContactId;
            _ = _tasks.RemoveAll(t => t.ContactId == contactId && t.DoneAtUtc is null);
            CustomerTask task = new(
                Guid.CreateVersion7(), contactId, conversationId, draft.Kind, draft.Note.Trim(), draft.DueAtUtc, 1, null);
            _tasks.Add(task);
            this.Mirror(contactId);
            this.TaskChanged?.Invoke(contactId, task);
            return Task.FromResult(new CustomerTaskWrite(OpStatus.Ok, task));
        }

        public Task<CustomerTaskWrite> FinishTaskAsync(CustomerTask task, CancellationToken ct = default)
        {
            int index = _tasks.FindIndex(t => t.TaskId == task.TaskId && t.DoneAtUtc is null);
            if (index < 0 || _tasks[index].Version != task.Version)
            {
                return Task.FromResult(new CustomerTaskWrite(OpStatus.Stale, index < 0 ? null : _tasks[index]));
            }

            _tasks[index] = _tasks[index] with { DoneAtUtc = time.GetUtcNow(), Version = task.Version + 1 };
            this.Mirror(task.ContactId);
            this.TaskChanged?.Invoke(task.ContactId, null);
            return Task.FromResult(new CustomerTaskWrite(OpStatus.Ok, null));
        }

        public IDisposable SubscribeDealChanged(Action<CustomerDeal> onChanged)
        {
            this.DealChanged += onChanged;
            return new Subscription(() => this.DealChanged -= onChanged);
        }

        // Never raised: the showcase has one organization whose steps nobody changes.
        public IDisposable SubscribeStagesChanged(Action<IReadOnlyList<CustomerDealStage>> onChanged) => new Subscription(static () => { });

        public IDisposable SubscribeTaskChanged(Action<Guid, CustomerTask?> onChanged)
        {
            this.TaskChanged += onChanged;
            return new Subscription(() => this.TaskChanged -= onChanged);
        }

        // Never raised: a showcase has no server that watches the clock.
        public IDisposable SubscribeTaskDue(Action<CustomerTask> onDue) => new Subscription(static () => { });

        private Task<CustomerDealWrite> Write(Guid dealId, long version, Func<CustomerDeal, CustomerDeal> change)
        {
            int index = _deals.FindIndex(d => d.DealId == dealId);
            if (index < 0)
            {
                return Task.FromResult(new CustomerDealWrite(OpStatus.NotFound, null));
            }

            CustomerDeal held = _deals[index];
            if (held.Version != version)
            {
                return Task.FromResult(new CustomerDealWrite(OpStatus.Stale, held));
            }

            _deals[index] = change(held) with { Version = version + 1 };
            return Task.FromResult(this.Changed(_deals[index]));
        }

        private CustomerDealWrite Changed(CustomerDeal deal)
        {
            this.Mirror(deal.ContactId);
            this.DealChanged?.Invoke(deal);
            return new CustomerDealWrite(OpStatus.Ok, deal);
        }

        private void Link(Guid roomId, Guid contactId)
        {
            if (rooms.TryGetValue(roomId, out ConversationRoomItem? room) && room.ChannelContactId == Guid.Empty)
            {
                rooms[roomId] = room with { ChannelContactId = contactId };
            }
        }

        // What the server puts on a conversation: the step of the open deal and when the open task is due.
        private void Mirror(Guid contactId)
        {
            Guid stage = _deals.Find(d => d.ContactId == contactId && d.Outcome == DealOutcome.Open)?.StageId ?? Guid.Empty;
            DateTimeOffset? due = _tasks.Find(t => t.ContactId == contactId && t.DoneAtUtc is null)?.DueAtUtc;
            foreach (Guid roomId in rooms.Where(r => r.Value.ChannelContactId == contactId).Select(static r => r.Key).ToList())
            {
                rooms[roomId] = rooms[roomId] with { OpenDealStageId = stage, TaskDueUtc = due };
                raise(rooms[roomId]);
            }
        }

        private sealed class Subscription(Action dispose) : IDisposable
        {
            public void Dispose() => dispose();
        }
    }
}

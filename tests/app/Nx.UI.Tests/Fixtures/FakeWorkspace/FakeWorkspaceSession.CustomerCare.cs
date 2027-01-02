// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Contracts.Omnichannel.FollowUps;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Rooms;

namespace Nx.UI.Tests.Fixtures.FakeWorkspace;

public sealed partial class FakeWorkspaceSession
{
    private FakeWorkspaceCustomerCareClient _customerCare;

    /// <inheritdoc />
    public ICustomerCareClient CustomerCareClient => _customerCare;

    // Two customers with a conversation, and a few more so that every filter of the list has something.
    [MemberNotNull(nameof(_customerCare))]
    private void SeedCustomerCare(DateTimeOffset now)
    {
        _customerCare = new FakeWorkspaceCustomerCareClient(_time, _meId, _rooms, room => this.OmnichannelConversationChanged?.Invoke(room));
        _customerCare.Seed(now);
    }

    private sealed class FakeWorkspaceCustomerCareClient(
        TimeProvider time,
        Guid me,
        Dictionary<Guid, ConversationRoomItem> rooms,
        Action<ConversationRoomItem> raise) : ICustomerCareClient
    {
        private static readonly Guid s_sales = Guid.Parse("01930000-0000-7000-8000-00000000b001");
        private static readonly Guid s_warranty = Guid.Parse("01930000-0000-7000-8000-00000000b002");
        private static readonly Guid s_mine = Guid.Parse("01930000-0000-7000-8000-00000000b003");
        private static readonly Guid s_resellers = Guid.Parse("01930000-0000-7000-8000-00000000b004");

        // Two shared pipelines, one of the member's own, and one the member only looks at.
        private readonly List<CustomerPipeline> _pipelines =
        [
            new(s_sales, "Bán hàng", 0, false, Guid.Empty, true, true,
            [
                Step("a001", "Mới", 0xFF1E88E5, 0),
                Step("a002", "Tư vấn", 0xFF3949AB, 1),
                Step("a003", "Báo giá", 0xFFFB8C00, 2),
            ]),
            new(s_warranty, "Bảo hành", 1, false, Guid.Empty, false, true,
            [
                Step("a011", "Tiếp nhận", 0xFF00BFA5, 0),
                Step("a012", "Đang sửa", 0xFF8E24AA, 1),
            ]),
            new(s_mine, "Khách quen", 0, false, me, false, true,
            [
                Step("a021", "Hỏi thăm", 0xFF43A047, 0),
                Step("a022", "Mời mua lại", 0xFFD81B60, 1),
            ]),
            new(s_resellers, "Đại lý", 2, false, Guid.Empty, false, false,
            [
                Step("a031", "Đàm phán", 0xFFE53935, 0),
                Step("a032", "Ký kết", 0xFF3949AB, 1),
            ]),
        ];

        private static CustomerDealStage Step(string tail, string name, uint color, int order)
            => new(Guid.Parse("01930000-0000-7000-8000-00000000" + tail), name, color, order, false);

        private readonly List<CustomerDeal> _deals = [];
        private readonly List<CustomerTask> _tasks = [];

        // Customers without a conversation here: their name and who looks after them.
        private readonly Dictionary<Guid, (string Name, Guid AssigneeId)> _others = [];

        private static readonly Guid s_colleague = Guid.Parse("01930000-0000-7000-8000-000000000105");

        private event Action<Guid, CustomerTask?>? TaskChanged;

        private IReadOnlyList<CustomerDealStage> Stages(int pipeline) => _pipelines[pipeline].Stages;

        public void Seed(DateTimeOffset now)
        {
            Guid lanAnh = Guid.Parse("01930000-0000-7000-8000-000000009001");
            Guid tuanKiet = Guid.Parse("01930000-0000-7000-8000-000000009002");
            Guid lanAnhRoom = Guid.Parse("01930000-0000-7000-8000-000000002001");
            Guid tuanKietRoom = Guid.Parse("01930000-0000-7000-8000-000000002002");

            // The seeded conversations name no contact of their own; the card belongs to a contact.
            this.Link(lanAnhRoom, lanAnh);
            this.Link(tuanKietRoom, tuanKiet);

            _deals.Add(new(Guid.CreateVersion7(), lanAnh, this.Stages(0)[2].StageId, "Gói 150 nhân sự", 45_000_000, DealOutcome.Open, DealLostReason.None, null, 1));
            _deals.Add(new(Guid.CreateVersion7(), lanAnh, this.Stages(0)[2].StageId, "Gói dùng thử", 5_000_000, DealOutcome.Won, DealLostReason.None, now.AddDays(-40), 3));
            _deals.Add(new(Guid.CreateVersion7(), lanAnh, this.Stages(0)[2].StageId, "Gói 80 nhân sự", 85_000_000, DealOutcome.Won, DealLostReason.None, now.AddDays(-200), 2));
            _deals.Add(new(Guid.CreateVersion7(), tuanKiet, this.Stages(0)[1].StageId, "Ứng dụng điện thoại", null, DealOutcome.Lost, DealLostReason.NotNow, now.AddDays(-12), 2));
            _tasks.Add(new(Guid.CreateVersion7(), lanAnh, lanAnhRoom, FollowUpKind.Call, "Gửi báo giá", now.AddMinutes(90), 1, null) { MemberId = me });
            _tasks.Add(new(Guid.CreateVersion7(), tuanKiet, tuanKietRoom, FollowUpKind.Message, string.Empty, now.AddHours(-20), 1, null) { MemberId = me });
            _ = this.Seed("Cô Thu Hà", this.Stages(0)[0].StageId, null, now.AddDays(-2), me);
            _ = this.Seed("Anh Minh Đức", this.Stages(0)[1].StageId, 12_000_000, now.AddDays(3), s_colleague);
            _ = this.Seed("Chị Bích Ngọc", this.Stages(0)[2].StageId, 80_000_000, null, me);
            _ = this.Seed("Anh Hoàng Phúc", this.Stages(1)[0].StageId, null, now.AddHours(-3), s_colleague);
            _ = this.Seed("Cô Mai Lan", this.Stages(2)[0].StageId, 6_000_000, now.AddDays(1), me);
            _ = this.Seed("Đại lý Sao Mai", this.Stages(3)[0].StageId, 120_000_000, null, s_colleague);

            // A customer who bought twice and once did not, all within the last 30 days, and one more in care.
            Guid thanh = this.Seed("Chị Thanh Vân", this.Stages(1)[1].StageId, 1_500_000, null, me);
            _deals.Add(new(Guid.CreateVersion7(), thanh, this.Stages(0)[2].StageId, "Máy lọc nước", 7_500_000, DealOutcome.Won, DealLostReason.None, now.AddDays(-3), 2));
            _deals.Add(new(Guid.CreateVersion7(), thanh, this.Stages(0)[2].StageId, "Lõi lọc", 900_000, DealOutcome.Won, DealLostReason.None, now.AddDays(-21), 2));
            _deals.Add(new(Guid.CreateVersion7(), thanh, this.Stages(0)[1].StageId, "Gói bảo trì", null, DealOutcome.Lost, DealLostReason.Price, now.AddDays(-9), 2));
            this.Mirror(lanAnh);
            this.Mirror(tuanKiet);
        }

        private Guid Seed(string name, Guid stageId, long? amount, DateTimeOffset? due, Guid assignee)
        {
            Guid contactId = Guid.CreateVersion7();
            _others[contactId] = (name, assignee);
            _deals.Add(new(Guid.CreateVersion7(), contactId, stageId, string.Empty, amount, DealOutcome.Open, DealLostReason.None, null, 1));
            if (due is { } at)
            {
                _tasks.Add(new(Guid.CreateVersion7(), contactId, Guid.Empty, FollowUpKind.Call, string.Empty, at, 1, null) { MemberId = assignee });
            }

            return contactId;
        }

        public Task<CustomerListPage> LoadCustomersAsync(CustomerListRequest request, CustomerListKey? after, CancellationToken ct = default)
        {
            DateTimeOffset now = time.GetUtcNow();
            List<CustomerListEntry> all = [.. this.InCare(request.Mine)
                .Where(e => request.StageId == Guid.Empty || e.Deal?.StageId == request.StageId)
                .Where(e => request.PipelineId == Guid.Empty || (e.Deal is { } open && this.PipelineOf(open.StageId) == request.PipelineId))
                .Where(e => request.Filter switch
                {
                    CustomerListFilter.Overdue => e.Task is { } task && task.DueAtUtc < now,
                    CustomerListFilter.Today => e.Task is { } task && task.DueAtUtc >= now && task.DueAtUtc <= request.EndOfDayUtc,
                    CustomerListFilter.WithoutFollowUp => e.Task is null,
                    CustomerListFilter.All => true,
                    _ => true,
                })
                .OrderBy(static e => !e.Key.HasTask)
                .ThenBy(static e => e.Key.AtUnixMs)
                .ThenBy(static e => e.Key.ContactId)];

            // The whole list is one page: the fake holds a handful of customers.
            return Task.FromResult(new CustomerListPage(OpStatus.Ok, after is null ? all : [], null));
        }

        public Task<CustomerTotals> LoadCustomerTotalsAsync(bool mine, DateTimeOffset endOfDayUtc, Guid pipelineId, CancellationToken ct = default)
        {
            DateTimeOffset now = time.GetUtcNow();
            List<CustomerListEntry> all = [.. this.InCare(mine)
                .Where(e => pipelineId == Guid.Empty || (e.Deal is { } open && this.PipelineOf(open.StageId) == pipelineId))];
            return Task.FromResult(new CustomerTotals(
                OpStatus.Ok,
                all.Count,
                all.Count(e => e.Task is { } task && task.DueAtUtc < now),
                all.Count(e => e.Task is { } task && task.DueAtUtc >= now && task.DueAtUtc <= endOfDayUtc),
                all.Count(static e => e.Task is null),
                [.. all.Where(static e => e.Deal is not null)
                    .GroupBy(static e => e.Deal!.StageId)
                    .Select(static g => new CustomerStageTotal(g.Key, g.Count(), g.Sum(static e => e.Deal!.Amount ?? 0)))],
                this.Closed(DealOutcome.Won, pipelineId, mine).Count(),
                this.Closed(DealOutcome.Lost, pipelineId, mine).Count()));
        }

        public Task<ClosedDealPage> LoadClosedDealsAsync(ClosedDealRequest request, ClosedDealKey? after, CancellationToken ct = default)
        {
            List<CustomerListEntry> rows = [.. this.Closed(request.Outcome, request.PipelineId, request.Mine)
                .OrderByDescending(static d => d.ClosedAtUtc)
                .Select(d => this.Entry(d.ContactId, d, null))];
            return Task.FromResult(new ClosedDealPage(OpStatus.Ok, after is null ? rows : [], null));
        }

        // The deals closed in the last 30 days.
        private IEnumerable<CustomerDeal> Closed(DealOutcome outcome, Guid pipelineId, bool mine)
        {
            DateTimeOffset since = time.GetUtcNow().AddDays(-30);
            return _deals.Where(d => d.Outcome == outcome && d.ClosedAtUtc >= since
                && (pipelineId == Guid.Empty || this.PipelineOf(d.StageId) == pipelineId)
                && (!mine || this.Entry(d.ContactId, d, null).AssigneeIds.Contains(me)));
        }

        private Guid PipelineOf(Guid stageId)
            => _pipelines.Find(p => p.Stages.Any(s => s.StageId == stageId))?.PipelineId ?? Guid.Empty;

        public Task<IReadOnlyDictionary<Guid, string>> LoadMemberNamesAsync(IReadOnlyList<Guid> memberIds, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyDictionary<Guid, string>>(
                memberIds.Distinct().ToDictionary(static id => id, static id => id == s_colleague ? "Anh Tuấn Lê" : string.Empty));

        // A customer is in care with an open deal or an open task.
        private IEnumerable<CustomerListEntry> InCare(bool mine)
        {
            foreach (Guid contactId in _deals.Where(static d => d.Outcome == DealOutcome.Open).Select(static d => d.ContactId)
                         .Union(_tasks.Where(static t => t.DoneAtUtc is null).Select(static t => t.ContactId)))
            {
                CustomerDeal? deal = _deals.Find(d => d.ContactId == contactId && d.Outcome == DealOutcome.Open);
                CustomerTask? task = _tasks.Find(t => t.ContactId == contactId && t.DoneAtUtc is null);
                CustomerListEntry entry = this.Entry(contactId, deal, task);
                if (mine && !entry.AssigneeIds.Contains(me) && task?.MemberId != me)
                {
                    continue;
                }

                yield return entry;
            }
        }

        // Without a task the order goes by the deal; the fake has no change times, so by its identifier.
        private CustomerListEntry Entry(Guid contactId, CustomerDeal? deal, CustomerTask? task)
        {
            ConversationRoomItem? room = rooms.Values.FirstOrDefault(r => r.ChannelContactId == contactId);
            bool other = _others.TryGetValue(contactId, out (string Name, Guid AssigneeId) held);
            return new CustomerListEntry(
                other ? held.Name : room?.Title ?? string.Empty,
                room?.RoomId ?? Guid.Empty,
                room?.ExternalChannel ?? default,
                other ? [held.AssigneeId] : room?.AssigneeMemberIds ?? [],
                deal,
                task,
                new CustomerListKey(contactId, task is not null, task?.DueAtUtc.ToUnixTimeMilliseconds() ?? 0));
        }

        public Task<(OpStatus Status, IReadOnlyList<CustomerPipeline> Pipelines)> LoadPipelinesAsync(CancellationToken ct = default)
            => Task.FromResult<(OpStatus, IReadOnlyList<CustomerPipeline>)>((OpStatus.Ok, [.. _pipelines]));

        public Task<OpStatus> SavePipelineAsync(Guid pipelineId, string name, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<OpStatus> ArchivePipelineAsync(Guid pipelineId, bool archived, Guid moveToStageId, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<OpStatus> ReorderPipelinesAsync(IReadOnlyList<Guid> pipelineIds, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<OpStatus> SaveStageAsync(Guid pipelineId, Guid stageId, string name, uint colorArgb, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<OpStatus> ArchiveStageAsync(Guid stageId, bool archived, Guid moveToStageId, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<OpStatus> ReorderStagesAsync(IReadOnlyList<Guid> stageIds, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<CustomerDeals> LoadDealsAsync(Guid contactId, CancellationToken ct = default)
            => Task.FromResult(new CustomerDeals(
                OpStatus.Ok,
                [.. _deals.Where(d => d.ContactId == contactId).OrderBy(static d => d.Outcome != DealOutcome.Open).ThenByDescending(static d => d.ClosedAtUtc)]));

        public Task<CustomerDealWriteOutcome> OpenDealAsync(Guid contactId, Guid conversationId, Guid pipelineId, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<CustomerDealWriteOutcome> UpdateDealAsync(Guid dealId, long version, string need, long? amount, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<CustomerDealWriteOutcome> MoveDealAsync(Guid dealId, long version, Guid stageId, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<CustomerDealWriteOutcome> WinDealAsync(Guid dealId, long version, long amount, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<CustomerDealWriteOutcome> LoseDealAsync(Guid dealId, long version, DealLostReason reason, CancellationToken ct = default)
            => throw new NotSupportedException();

        // Reopening puts the deal on the first step of its pipeline.
        public Task<CustomerDealWriteOutcome> ReopenDealAsync(Guid dealId, long version, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<CustomerTasks> LoadTasksAsync(Guid contactId, CancellationToken ct = default)
            => Task.FromResult(new CustomerTasks(
                OpStatus.Ok,
                _tasks.Find(t => t.ContactId == contactId && t.DoneAtUtc is null),
                [.. _tasks.Where(t => t.ContactId == contactId && t.DoneAtUtc is not null).OrderByDescending(static t => t.DoneAtUtc)]));

        public Task<CustomerTaskWriteOutcome> SetTaskAsync(Guid conversationId, CustomerTaskDraft draft, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<CustomerTaskWriteOutcome> SetContactTaskAsync(Guid contactId, CustomerTaskDraft draft, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<(OpStatus Status, string Name)> LoadCustomerNameAsync(Guid contactId, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<CustomerTaskWriteOutcome> FinishTaskAsync(CustomerTask task, CancellationToken ct = default)
        {
            int index = _tasks.FindIndex(t => t.TaskId == task.TaskId && t.DoneAtUtc is null);
            if (index < 0 || _tasks[index].Version != task.Version)
            {
                return Task.FromResult(new CustomerTaskWriteOutcome(OpStatus.Stale, index < 0 ? null : _tasks[index]));
            }

            _tasks[index] = _tasks[index] with { DoneAtUtc = time.GetUtcNow(), Version = task.Version + 1 };
            this.Mirror(task.ContactId);
            this.TaskChanged?.Invoke(task.ContactId, null);
            return Task.FromResult(new CustomerTaskWriteOutcome(OpStatus.Ok, null));
        }

        public IDisposable SubscribeDealChanged(Action<CustomerDeal> onChanged) => new Subscription(static () => { });

        public IDisposable SubscribePipelinesChanged(Action onChanged) => new Subscription(static () => { });

        public IDisposable SubscribeTaskChanged(Action<Guid, CustomerTask?> onChanged)
        {
            this.TaskChanged += onChanged;
            return new Subscription(() => this.TaskChanged -= onChanged);
        }

        // Never raised: the fake has no server that watches the clock.
        public IDisposable SubscribeTaskDue(Action<CustomerTask> onDue) => new Subscription(static () => { });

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

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Abstractions.Persistence.Chat.Board;
using Nx.Abstractions.Realtime;
using Nx.Domain.Chat.Board;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Identifiers;
using Nx.Host.Reminders;
using Xunit;

namespace Nx.Host.Tests.Chat;

public sealed class ReminderWorkerTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 24, 8, 0, 0, TimeSpan.Zero);

    private readonly IRoomBoardStore _store = Substitute.For<IRoomBoardStore>();
    private readonly IChatRealtimeNotifier _realtime = Substitute.For<IChatRealtimeNotifier>();
    private readonly FakeTimeProvider _time = new(s_now);
    private readonly OrganizationId _first = OrganizationId.NewVersion7();
    private readonly OrganizationId _second = OrganizationId.NewVersion7();

    private ReminderWorker Worker()
        => new(_store, _realtime, _ => Task.FromResult<IReadOnlyList<OrganizationId>>([_first, _second]), _time, NullLogger.Instance);

    [Fact]
    public async Task Run_PublishesTheLineOnce_AfterTheReminderCameDue()
    {
        DueReminder reminder = Reminder(s_now.AddSeconds(15));
        MessageRecord line = new() { OrganizationId = _first, Id = MessageId.NewVersion7(), RoomId = reminder.RoomId, SenderId = MemberId.NewVersion7(), Body = "reminder.due" };
        bool fired = false;
        _ = _store.ListDueRemindersAsync(_first, Arg.Any<DateTimeOffset>(), Arg.Any<DueReminder?>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyList<DueReminder>>(!fired && call.ArgAt<DateTimeOffset>(1) >= reminder.DueAt ? [reminder] : []));
        _ = _store.ListDueRemindersAsync(_second, Arg.Any<DateTimeOffset>(), Arg.Any<DueReminder?>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<DueReminder>>([]));
        _ = _store.FireReminderAsync(_first, reminder, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                fired = true;
                return Task.FromResult<MessageRecord?>(line);
            });
        ReminderWorker worker = this.Worker();

        await worker.RunPassAsync(CancellationToken.None).ConfigureAwait(true);
        Assert.Empty(_realtime.ReceivedCalls());

        _time.Advance(TimeSpan.FromSeconds(20));
        await worker.RunPassAsync(CancellationToken.None).ConfigureAwait(true);
        await worker.RunPassAsync(CancellationToken.None).ConfigureAwait(true);

        await _realtime.Received(1).PublishRoomMessageCreatedAsync(_first, line, null, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task AFailingOrganization_DoesNotStopTheNext()
    {
        _ = _store.ListDueRemindersAsync(_first, Arg.Any<DateTimeOffset>(), Arg.Any<DueReminder?>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("down"));
        _ = _store.ListDueRemindersAsync(_second, Arg.Any<DateTimeOffset>(), Arg.Any<DueReminder?>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<DueReminder>>([]));

        await this.Worker().RunPassAsync(CancellationToken.None).ConfigureAwait(true);

        _ = await _store.Received(1).ListDueRemindersAsync(_second, s_now, null, ReminderWorker.MaxHandledPerPass, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task AReminderThatAlwaysFails_DoesNotKeepALaterOneFromFiring()
    {
        DueReminder broken = Reminder(s_now.AddMinutes(-2));
        DueReminder later = Reminder(s_now.AddMinutes(-1));
        _ = _store.ListDueRemindersAsync(_first, Arg.Any<DateTimeOffset>(), Arg.Any<DueReminder?>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<DueReminder>>([broken, later]));
        _ = _store.ListDueRemindersAsync(_second, Arg.Any<DateTimeOffset>(), Arg.Any<DueReminder?>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<DueReminder>>([]));
        _ = _store.FireReminderAsync(_first, broken, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("always"));

        await this.Worker().RunPassAsync(CancellationToken.None).ConfigureAwait(true);

        _ = await _store.Received(1).FireReminderAsync(_first, later, s_now, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task TwentyThatAlwaysFail_EndThePass_AndTheNextOneGoesOnBehindThem()
    {
        List<DueReminder> broken = [.. Enumerable.Range(0, ReminderWorker.MaxFailedPerPass).Select(i => Reminder(s_now.AddMinutes(-30).AddSeconds(i)))];
        DueReminder good = Reminder(s_now.AddMinutes(-1));
        List<DueReminder> due = [.. broken, good];
        _ = _store.ListDueRemindersAsync(_first, Arg.Any<DateTimeOffset>(), Arg.Any<DueReminder?>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyList<DueReminder>>(
                call.ArgAt<DueReminder?>(2) is { } after ? [.. due.Where(d => d.DueAt > after.DueAt)] : [.. due]));
        _ = _store.ListDueRemindersAsync(_second, Arg.Any<DateTimeOffset>(), Arg.Any<DueReminder?>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<DueReminder>>([]));
        _ = _store.FireReminderAsync(_first, Arg.Is<DueReminder>(d => d.ItemId != good.ItemId), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("always"));
        ReminderWorker worker = this.Worker();

        await worker.RunPassAsync(CancellationToken.None).ConfigureAwait(true);
        _ = await _store.DidNotReceive().FireReminderAsync(_first, good, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);

        await worker.RunPassAsync(CancellationToken.None).ConfigureAwait(true);
        _ = await _store.Received(1).FireReminderAsync(_first, good, s_now, Arg.Any<CancellationToken>()).ConfigureAwait(true);

        // The end was reached: the oldest are tried again.
        _store.ClearReceivedCalls();
        await worker.RunPassAsync(CancellationToken.None).ConfigureAwait(true);
        _ = await _store.Received(1).FireReminderAsync(_first, broken[0], s_now, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task APublishThatThrows_IsLoggedAsFiredButNotAnnounced_AndTheNextStillFires()
    {
        DueReminder first = Reminder(s_now.AddMinutes(-2));
        DueReminder second = Reminder(s_now.AddMinutes(-1));
        MessageRecord line = new() { OrganizationId = _first, Id = MessageId.NewVersion7(), RoomId = first.RoomId, SenderId = MemberId.NewVersion7(), Body = "reminder.due" };
        _ = _store.ListDueRemindersAsync(_first, Arg.Any<DateTimeOffset>(), Arg.Any<DueReminder?>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<DueReminder>>([first, second]));
        _ = _store.ListDueRemindersAsync(_second, Arg.Any<DateTimeOffset>(), Arg.Any<DueReminder?>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<DueReminder>>([]));
        _ = _store.FireReminderAsync(_first, Arg.Any<DueReminder>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<MessageRecord?>(line));
        _ = _realtime.PublishRoomMessageCreatedAsync(_first, line, null, Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("offline"));
        EventIdLogger logger = new();
        ReminderWorker worker = new(_store, _realtime, _ => Task.FromResult<IReadOnlyList<OrganizationId>>([_first]), _time, logger);

        await worker.RunPassAsync(CancellationToken.None).ConfigureAwait(true);

        Assert.Equal([3603, 3603], logger.EventIds);
        _ = await _store.Received(1).FireReminderAsync(_first, second, s_now, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    private sealed class EventIdLogger : ILogger
    {
        public List<int> EventIds { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => this.EventIds.Add(eventId.Id);
    }

    private static DueReminder Reminder(DateTimeOffset dueAt) => new(BoardItemId.NewVersion7(), RoomId.NewVersion7(), dueAt);
}

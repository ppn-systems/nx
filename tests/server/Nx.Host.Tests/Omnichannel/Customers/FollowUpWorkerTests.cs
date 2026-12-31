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
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Omnichannel.FollowUps;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.FollowUps;
using Nx.Host.Omnichannel;
using Xunit;

namespace Nx.Host.Tests.Omnichannel.Customers;

public sealed class FollowUpWorkerTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 29, 8, 0, 0, TimeSpan.Zero);

    private readonly IFollowUpStore _store = Substitute.For<IFollowUpStore>();
    private readonly IFollowUpRealtimeNotifier _realtime = Substitute.For<IFollowUpRealtimeNotifier>();
    private readonly FakeTimeProvider _time = new(s_now);
    private readonly OrganizationId _first = OrganizationId.NewVersion7();
    private readonly OrganizationId _second = OrganizationId.NewVersion7();

    public FollowUpWorkerTests()
    {
        this.Due(_first);
        this.Due(_second);
    }

    private FollowUpWorker Worker()
        => new(_store, _realtime, _ => Task.FromResult<IReadOnlyList<OrganizationId>>([_first, _second]), _time, NullLogger.Instance);

    [Fact]
    public async Task APass_TellsTheMemberOfWhatFired_AndNobodyOfWhatDidNot()
    {
        DueFollowUp told = Item(s_now.AddMinutes(-2));
        DueFollowUp quiet = Item(s_now.AddMinutes(-1));
        FollowUpRecord record = Record(told);
        this.Due(_first, told, quiet);
        _ = _store.FireAsync(_first, told.Id, s_now, Arg.Any<CancellationToken>()).Returns(Task.FromResult<FollowUpRecord?>(record));

        await this.Worker().RunPassAsync(CancellationToken.None).ConfigureAwait(true);

        _ = await _store.Received(1).FireAsync(_first, quiet.Id, s_now, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        await _realtime.Received(1).PublishFollowUpDueAsync(_first, record, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = Assert.Single(_realtime.ReceivedCalls());
    }

    [Fact]
    public async Task Run_PassesAtStartAndAgainEveryInterval()
    {
        int reads = 0;
        TaskCompletionSource first = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource second = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = _store.ListDueAsync(_first, Arg.Any<DateTimeOffset>(), Arg.Any<DueFollowUp?>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                _ = Interlocked.Increment(ref reads) == 1 ? first.TrySetResult() : second.TrySetResult();
                return Task.FromResult<IReadOnlyList<DueFollowUp>>([]);
            });
        using CancellationTokenSource stop = new();
        Task run = this.Worker().RunAsync(stop.Token);

        await first.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
        _time.Advance(FollowUpWorker.Interval);
        await second.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
        await stop.CancelAsync().ConfigureAwait(true);
        await run.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
    }

    [Fact]
    public async Task AFailingOrganization_DoesNotStopTheNext()
    {
        _ = _store.ListDueAsync(_first, Arg.Any<DateTimeOffset>(), Arg.Any<DueFollowUp?>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("down"));

        await this.Worker().RunPassAsync(CancellationToken.None).ConfigureAwait(true);

        _ = await _store.Received(1).ListDueAsync(_second, s_now, null, FollowUpWorker.MaxHandledPerPass, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task OneThatAlwaysFails_DoesNotKeepALaterOneFromFiring()
    {
        DueFollowUp broken = Item(s_now.AddMinutes(-2));
        DueFollowUp later = Item(s_now.AddMinutes(-1));
        this.Due(_first, broken, later);
        _ = _store.FireAsync(_first, broken.Id, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("always"));

        await this.Worker().RunPassAsync(CancellationToken.None).ConfigureAwait(true);

        _ = await _store.Received(1).FireAsync(_first, later.Id, s_now, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task TwentyThatAlwaysFail_EndThePass_AndTheNextOneGoesOnBehindThem()
    {
        List<DueFollowUp> broken = [.. Enumerable.Range(0, FollowUpWorker.MaxFailedPerPass).Select(i => Item(s_now.AddMinutes(-30).AddSeconds(i)))];
        DueFollowUp good = Item(s_now.AddMinutes(-1));
        List<DueFollowUp> due = [.. broken, good];
        _ = _store.ListDueAsync(_first, Arg.Any<DateTimeOffset>(), Arg.Any<DueFollowUp?>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyList<DueFollowUp>>(
                call.ArgAt<DueFollowUp?>(2) is { } after ? [.. due.Where(d => d.DueAt > after.DueAt)] : [.. due]));
        _ = _store.FireAsync(_first, Arg.Is<Guid>(id => id != good.Id), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("always"));
        FollowUpWorker worker = this.Worker();

        await worker.RunPassAsync(CancellationToken.None).ConfigureAwait(true);
        _ = await _store.DidNotReceive().FireAsync(_first, good.Id, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);

        await worker.RunPassAsync(CancellationToken.None).ConfigureAwait(true);
        _ = await _store.Received(1).FireAsync(_first, good.Id, s_now, Arg.Any<CancellationToken>()).ConfigureAwait(true);

        // The end was reached: the oldest are tried again.
        _store.ClearReceivedCalls();
        await worker.RunPassAsync(CancellationToken.None).ConfigureAwait(true);
        _ = await _store.Received(1).FireAsync(_first, broken[0].Id, s_now, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Failures_AreLoggedByIdsAndType_WithoutTheMessageOfTheException()
    {
        DueFollowUp broken = Item(s_now);
        this.Due(_first, broken);
        _ = _store.FireAsync(_first, broken.Id, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("ghi chú của khách"));
        LineLogger logger = new();
        FollowUpWorker worker = new(_store, _realtime, _ => Task.FromResult<IReadOnlyList<OrganizationId>>([_first]), _time, logger);

        await worker.RunPassAsync(CancellationToken.None).ConfigureAwait(true);

        (int eventId, string line, Exception? exception) = Assert.Single(logger.Lines);
        Assert.Equal(2239, eventId);
        Assert.Null(exception);
        Assert.Contains(broken.Id.ToString(), line, StringComparison.Ordinal);
        Assert.DoesNotContain("khách", line, StringComparison.Ordinal);
    }

    private void Due(OrganizationId organization, params DueFollowUp[] due)
        => _ = _store.ListDueAsync(organization, Arg.Any<DateTimeOffset>(), Arg.Any<DueFollowUp?>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<DueFollowUp>>(due));

    private static DueFollowUp Item(DateTimeOffset dueAt) => new(Guid.CreateVersion7(), dueAt);

    private static FollowUpRecord Record(DueFollowUp due)
        => new()
        {
            Id = due.Id,
            ContactId = Guid.CreateVersion7(),
            ConversationId = Guid.CreateVersion7(),
            Kind = FollowUpKind.Call,
            Note = string.Empty,
            DueAt = due.DueAt,
            MemberId = Guid.CreateVersion7(),
            CreatedByMemberId = Guid.CreateVersion7(),
            CreatedAt = due.DueAt,
            Version = 1,
        };

    private sealed class LineLogger : ILogger
    {
        public List<(int EventId, string Line, Exception? Exception)> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => this.Lines.Add((eventId.Id, formatter(state, exception), exception));
    }
}

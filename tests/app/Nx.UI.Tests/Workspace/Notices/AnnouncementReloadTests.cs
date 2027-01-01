// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace.Notices;
using Xunit;

namespace Nx.UI.Tests.Workspace.Notices;

/// <summary>
/// Every client of the organization hears of a change to its announcements at the same moment, so each waits a
/// random while before it asks.
/// </summary>
public sealed class AnnouncementReloadTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 23, 8, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan s_drawn = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan s_tick = TimeSpan.FromTicks(1);

    private readonly CountingTimeProvider _time = new(s_now);
    private readonly CountingSession _session = new();
    private readonly FixedRandom _random = new(s_drawn.Ticks);

    [SingleThreadFact]
    public async Task AfterAChange_TheListIsAskedForAtTheDrawnMoment_NotBefore()
    {
        using AnnouncementsViewModel announcements = this.Create(new SingleThreadUIDispatcher());
        await this.NextRequestAsync().ConfigureAwait(true);

        _session.Change();
        _time.Advance(s_drawn - s_tick);
        Assert.Equal(0, _time.Fired);
        Assert.Equal(1, _session.Requests);

        _time.Advance(s_tick);
        await this.NextRequestAsync().ConfigureAwait(true);
        Assert.Equal(2, _session.Requests);
    }

    [SingleThreadFact]
    public async Task ChangesDuringOneWait_GiveOneRequest()
    {
        using AnnouncementsViewModel announcements = this.Create(new SingleThreadUIDispatcher());
        await this.NextRequestAsync().ConfigureAwait(true);

        _session.Change();
        _session.Change();
        _session.Change();
        Assert.Equal(1, _random.Draws);

        _time.Advance(s_drawn);
        await this.NextRequestAsync().ConfigureAwait(true);
        Assert.Equal(2, _session.Requests);
    }

    [SingleThreadFact]
    public async Task AChangeWhileTheRequestIsUnanswered_LeadsToOneMore()
    {
        using AnnouncementsViewModel announcements = this.Create(new SingleThreadUIDispatcher());
        await this.NextRequestAsync().ConfigureAwait(true);
        TaskCompletionSource<(OpStatus, IReadOnlyList<AnnouncementItem>)> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _session.Answer = answer.Task;
        _session.Change();
        _time.Advance(s_drawn);
        await this.NextRequestAsync().ConfigureAwait(true);

        _session.Change();
        _time.Advance(s_drawn);
        await this.NextRequestAsync().ConfigureAwait(true);

        Assert.Equal(3, _session.Requests);
        answer.SetResult((OpStatus.Ok, []));
    }

    [SingleThreadFact]
    public async Task TheFirstLoad_TryingAgain_AndAClosingThatFoundNothing_AskAtOnce()
    {
        AnnouncementItem item = new(Guid.CreateVersion7(), "Lịch", "Nội dung", false, s_now.AddHours(-1), s_now.AddHours(1), false);
        _session.Answer = Task.FromResult<(OpStatus, IReadOnlyList<AnnouncementItem>)>((OpStatus.Ok, [item]));
        using AnnouncementsViewModel announcements = this.Create(new SingleThreadUIDispatcher());
        Assert.Equal(1, _session.Requests);

        await announcements.LoadCommand.ExecuteAsync(null).ConfigureAwait(true);
        Assert.Equal(2, _session.Requests);

        await announcements.DismissCommand.ExecuteAsync(null).ConfigureAwait(true);
        Assert.Equal(3, _session.Requests);
        Assert.Equal(0, _random.Draws);
    }

    [SingleThreadFact]
    public void AfterARefusedFirstLoad_AChangeIsAskedForAtOnce_AndLaterOnesWait()
    {
        _session.Answer = Task.FromResult<(OpStatus, IReadOnlyList<AnnouncementItem>)>((OpStatus.Unavailable, []));
        using AnnouncementsViewModel announcements = this.Create(new SingleThreadUIDispatcher());

        _session.Answer = Task.FromResult<(OpStatus, IReadOnlyList<AnnouncementItem>)>((OpStatus.Ok, []));
        _session.Change();
        Assert.Equal(2, _session.Requests);
        Assert.Equal(0, _random.Draws);

        _session.Change();
        Assert.Equal(2, _session.Requests);
        Assert.Equal(1, _random.Draws);
    }

    [SingleThreadFact]
    public void AChangeWhileTheFirstLoadIsUnanswered_IsAskedForAtOnce()
    {
        TaskCompletionSource<(OpStatus, IReadOnlyList<AnnouncementItem>)> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _session.Answer = answer.Task;
        using AnnouncementsViewModel announcements = this.Create(new SingleThreadUIDispatcher());

        _session.Change();

        Assert.Equal(2, _session.Requests);
        Assert.Equal(0, _random.Draws);
        answer.SetResult((OpStatus.Ok, []));
    }

    [SingleThreadFact]
    public async Task TheDrawnWait_IsNeverAboveTenSeconds()
    {
        FixedRandom largest = new(long.MaxValue);
        using AnnouncementsViewModel announcements = this.Create(new SingleThreadUIDispatcher(), largest);
        await this.NextRequestAsync().ConfigureAwait(true);

        _session.Change();
        _time.Advance(TimeSpan.FromSeconds(10) - s_tick);
        Assert.Equal(0, _time.Fired);
        Assert.Equal(1, _session.Requests);

        _time.Advance(s_tick);
        await this.NextRequestAsync().ConfigureAwait(true);
        Assert.Equal(TimeSpan.FromSeconds(10).Ticks + 1, largest.Bound);
    }

    [SingleThreadFact]
    public async Task DisposedDuringTheWait_TheTimerIsCancelled_AndNothingIsAsked()
    {
        AnnouncementsViewModel announcements = this.Create(new SingleThreadUIDispatcher());
        await this.NextRequestAsync().ConfigureAwait(true);
        _session.Change();

        announcements.Dispose();
        _time.Advance(TimeSpan.FromSeconds(10));

        Assert.Equal(0, _time.Fired);
        Assert.Equal(1, _session.Requests);
    }

    [Fact]
    public async Task DisposedAsTheWaitEnds_NothingIsAsked()
    {
        HeldDispatcher dispatcher = new();
        AnnouncementsViewModel announcements = this.Create(dispatcher);
        (await dispatcher.NextAsync().ConfigureAwait(true))();
        _session.Change();
        (await dispatcher.NextAsync().ConfigureAwait(true))();

        _time.Advance(s_drawn);
        Action due = await dispatcher.NextAsync().ConfigureAwait(true);
        announcements.Dispose();
        due();

        Assert.Equal(1, _session.Requests);
    }

    private AnnouncementsViewModel Create(IUIDispatcher dispatcher, Random? random = null)
        => new(_session, dispatcher, new LocalizationService(), _time, random ?? _random);

    private Task NextRequestAsync()
        => _session.Asked.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));

    private sealed class FixedRandom(long ticks) : Random
    {
        public int Draws { get; private set; }

        public long Bound { get; private set; }

        public override long NextInt64(long maxValue)
        {
            this.Draws++;
            this.Bound = maxValue;
            return Math.Min(ticks, maxValue - 1);
        }
    }

    private sealed class CountingTimeProvider(DateTimeOffset now) : FakeTimeProvider(now)
    {
        public int Fired { get; private set; }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
            => base.CreateTimer(
                s =>
                {
                    this.Fired++;
                    callback(s);
                },
                state,
                dueTime,
                period);
    }

    private sealed class HeldDispatcher : IUIDispatcher
    {
        private readonly Channel<Action> _posted = Channel.CreateUnbounded<Action>();

        public void Post(Action action) => _ = _posted.Writer.TryWrite(action);

        public Task<Action> NextAsync() => _posted.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
    }

    private sealed class CountingSession : IAnnouncementWorkspaceSession
    {
        private readonly Channel<bool> _asked = Channel.CreateUnbounded<bool>();

        public event Action? AnnouncementsChanged;

        public int Requests { get; private set; }

        public ChannelReader<bool> Asked => _asked.Reader;

        public Task<(OpStatus Status, IReadOnlyList<AnnouncementItem> Announcements)> Answer { get; set; }
            = Task.FromResult<(OpStatus, IReadOnlyList<AnnouncementItem>)>((OpStatus.Ok, []));

        public void Change() => this.AnnouncementsChanged?.Invoke();

        public Task<(OpStatus Status, IReadOnlyList<AnnouncementItem> Announcements)> ListAnnouncementsAsync(CancellationToken ct = default)
        {
            this.Requests++;
            _ = _asked.Writer.TryWrite(true);
            return this.Answer;
        }

        public Task<OpStatus> DismissAnnouncementAsync(Guid announcementId, CancellationToken ct = default)
            => Task.FromResult(OpStatus.NotFound);
    }
}

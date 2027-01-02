// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Customers;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Rooms;

namespace Nx.UI.ViewModels.Workspace.Customers;

/// <summary>
/// The figures about the customers in care that the rows do not give: the totals, the next task of today that the rows
/// may not hold, and the clock that says when a task passes its time or the day ends.
/// </summary>
/// <remarks>Public so the test assembly can reach it without <c>InternalsVisibleTo</c>; not part of the app's API surface.</remarks>
public sealed class CustomerTotalsReader : IDisposable
{
    private static readonly TimeSpan s_totalsGap = TimeSpan.FromSeconds(2);

    private readonly ICustomerCareClient? _client;
    private readonly TimeProvider _time;
    private readonly Func<bool> _isOpen;
    private readonly Func<CustomerListRequest> _question;
    private readonly Func<bool> _rowsGiveNextDue;
    private readonly Func<DateTimeOffset, DateTimeOffset, DateTimeOffset> _rowsDue;

    // By conversation, what of a pushed one the totals can depend on: a contact may have two with different assignees.
    private readonly Dictionary<Guid, (Guid ContactId, IReadOnlyList<Guid> Assignees, Guid StageId)> _heard = [];

    private int _totalsGeneration;
    private DateTimeOffset _totalsAskedAt = DateTimeOffset.MinValue;
    private readonly DelayedCall _totalsCall;
    private readonly DeadlineTimer _clock;
    private DateTimeOffset _boundary = DateTimeOffset.MaxValue;

    // The next task of today that the rows may not hold, and what reads it.
    private DateTimeOffset? _dueElsewhere;
    private DateTimeOffset _dueAskedAt = DateTimeOffset.MinValue;
    private readonly DelayedCall _dueCall;
    private int _dueGeneration;

    /// <summary>
    /// <paramref name="question"/> is what the rows are asked for now, without a step; <paramref name="rowsGiveNextDue"/>
    /// is true while the rows on screen say when the next task of today passes; <paramref name="rowsDue"/> answers the
    /// first time a row's task is due after the first instant and before the second, or else the second.
    /// </summary>
    public CustomerTotalsReader(
        ICustomerCareClient? client,
        TimeProvider time,
        Action<Action> post,
        Func<bool> isOpen,
        Func<CustomerListRequest> question,
        Func<bool> rowsGiveNextDue,
        Func<DateTimeOffset, DateTimeOffset, DateTimeOffset> rowsDue)
    {
        ArgumentNullException.ThrowIfNull(time);
        _client = client;
        _time = time;
        _isOpen = isOpen;
        _question = question;
        _rowsGiveNextDue = rowsGiveNextDue;
        _rowsDue = rowsDue;
        _totalsCall = new DelayedCall(time, post);
        _dueCall = new DelayedCall(time, post);
        _clock = new DeadlineTimer(time, post, this.ArmedBoundary, this.OnClock, TimeSpan.FromHours(1));
    }

    /// <summary>Raised when new totals were taken.</summary>
    public event Action? Read;

    /// <summary>Raised when totals are read because something changed: what else a change made stale is read with them.</summary>
    public event Action? Asked;

    /// <summary>
    /// Raised when a task passed its time, or the day ended. The clock stands still until <see cref="ArmClock"/>.
    /// </summary>
    public event Action? BoundaryPassed;

    /// <summary>The totals of the shown pipeline; null until read.</summary>
    public CustomerTotals? Totals { get; private set; }

    /// <summary>The totals of every pipeline; the same as <see cref="Totals"/> while the view shows them all.</summary>
    public CustomerTotals? EveryPipeline { get; private set; }

    /// <summary>
    /// Takes a pushed conversation. A customer handed to the member shows in no push of a deal or a task: the totals say
    /// it. A new message alone changes no count.
    /// </summary>
    public void Hear(ConversationRoomItem room)
    {
        ArgumentNullException.ThrowIfNull(room);
        if (!_heard.TryGetValue(room.RoomId, out (Guid ContactId, IReadOnlyList<Guid> Assignees, Guid StageId) heard)
            || heard.ContactId != room.ChannelContactId || heard.StageId != room.OpenDealStageId || !heard.Assignees.SequenceEqual(room.AssigneeMemberIds))
        {
            _heard[room.RoomId] = (room.ChannelContactId, room.AssigneeMemberIds, room.OpenDealStageId);
            this.Ask();
        }
    }

    /// <summary>A conversation handed back later is new again.</summary>
    public void Unhear(Guid conversationId) => _ = _heard.Remove(conversationId);

    /// <summary>Pushes were not listened to: every conversation is new again.</summary>
    public void UnhearAll() => _heard.Clear();

    // New totals at most once in two seconds: what is pushed within that time is answered by one read after it.
    /// <summary>Reads the totals again, now or once the gap since the last read has passed.</summary>
    public void Ask()
    {
        if (!_isOpen() || _totalsCall.IsWaiting)
        {
            return;
        }

        TimeSpan wait = _totalsAskedAt + s_totalsGap - _time.GetUtcNow();
        if (wait <= TimeSpan.Zero)
        {
            _ = this.ReadTotalsAsync();
            this.Asked?.Invoke();
            return;
        }

        _totalsCall.Start(wait, () =>
        {
            _ = this.ReadTotalsAsync();
            this.Asked?.Invoke();
            this.AskNextDue();
        });
    }

    /// <summary>Reads the totals at once, in place of a read that waits.</summary>
    public void ReadNow()
    {
        _totalsCall.Cancel();
        _ = this.ReadTotalsAsync();
    }

    // Otherwise the first customer of today is read, at most once in two seconds like the totals.
    /// <summary>Reads when the next task of today passes, unless the rows say it.</summary>
    public void AskNextDue()
    {
        if (!_isOpen() || _dueCall.IsWaiting || _rowsGiveNextDue())
        {
            return;
        }

        TimeSpan wait = _dueAskedAt + s_totalsGap - _time.GetUtcNow();
        if (wait <= TimeSpan.Zero)
        {
            _ = this.ReadNextDueAsync();
            return;
        }

        _dueCall.Start(wait, () => _ = this.ReadNextDueAsync());
    }

    /// <summary>Takes the time of a pushed task, which the rows may not hold.</summary>
    public void NoteDue(DateTimeOffset dueAtUtc)
    {
        if (dueAtUtc > _time.GetUtcNow() && !(_dueElsewhere <= dueAtUtc))
        {
            _dueElsewhere = dueAtUtc;
        }
    }

    // The next moment that changes what the list says: a task passing its time, or midnight.
    /// <summary>Sets the clock to the next moment that changes what the rows say.</summary>
    public void ArmClock()
    {
        if (!_isOpen())
        {
            return;
        }

        // A moment that passed and was not acted on yet stays: moving on would lose what it changes.
        DateTimeOffset now = _time.GetUtcNow();
        if (_boundary <= now)
        {
            _clock.Rearm();
            return;
        }

        DateTimeOffset next = _rowsDue(now, CustomerListText.NextMidnight(_time));
        if (_dueElsewhere is { } elsewhere && elsewhere > now && elsewhere < next)
        {
            next = elsewhere;
        }

        _boundary = next;
        _clock.Rearm();
    }

    // The timer also ticks in between, so that a sleeping computer is not missed: only a passed moment reads again.
    /// <summary>Acts on a moment that has passed, as after a sleep in which the timer did not run.</summary>
    public void OnClock()
    {
        if (!_isOpen() || _time.GetUtcNow() < _boundary)
        {
            return;
        }

        _boundary = DateTimeOffset.MaxValue;
        this.BoundaryPassed?.Invoke();
    }

    /// <summary>The view closes: answers under way are dropped and no timer runs. The totals stay.</summary>
    public void Stop()
    {
        _totalsGeneration++;
        _totalsCall.Cancel();
        this.ForgetNextDue();
        _boundary = DateTimeOffset.MaxValue;
        _clock.Rearm();
    }

    /// <summary>Drops the figures and the answers under way.</summary>
    public void Forget()
    {
        _totalsGeneration++;
        this.Drop();
    }

    /// <summary>The question changed: the figures of the old one go. An answer to it does not land.</summary>
    public void Drop()
    {
        this.Totals = null;
        this.EveryPipeline = null;
        this.ForgetNextDue();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _clock.Dispose();
        _totalsCall.Dispose();
        _dueCall.Dispose();
    }

    private async Task ReadTotalsAsync()
    {
        _totalsAskedAt = _time.GetUtcNow();
        int generation = ++_totalsGeneration;
        (DateTimeOffset endOfDay, _, _, bool mine, Guid scope) = _question();
        CustomerTotals none = new(OpStatus.Unavailable, 0, 0, 0, 0, []);
        Task<CustomerTotals> everyRead = SessionCallGuard.RunAsync(() => _client!.LoadCustomerTotalsAsync(mine, endOfDay, Guid.Empty), none);
        Task<CustomerTotals> scopeRead = scope == Guid.Empty
            ? everyRead
            : SessionCallGuard.RunAsync(() => _client!.LoadCustomerTotalsAsync(mine, endOfDay, scope), none);
        CustomerTotals every = await everyRead.ConfigureAwait(true);
        CustomerTotals totals = await scopeRead.ConfigureAwait(true);
        // The newest read got no totals: what was heard is not counted yet, so the next push asks again.
        if (generation == _totalsGeneration && (totals.Status != OpStatus.Ok || every.Status != OpStatus.Ok))
        {
            _heard.Clear();
        }

        CustomerListRequest now = _question();
        if (generation == _totalsGeneration && mine == now.Mine && scope == now.PipelineId && totals.Status == OpStatus.Ok
            && every.Status == OpStatus.Ok)
        {
            this.Totals = totals;
            this.EveryPipeline = every;
            this.Read?.Invoke();
        }
    }

    private async Task ReadNextDueAsync()
    {
        _dueAskedAt = _time.GetUtcNow();
        int generation = ++_dueGeneration;
        CustomerListRequest request = _question() with { Filter = CustomerListFilter.Today };
        CustomerListPage page = await SessionCallGuard
            .RunAsync(() => _client!.LoadCustomersAsync(request, null), new CustomerListPage(OpStatus.Unavailable, [], null))
            .ConfigureAwait(true);
        if (generation == _dueGeneration && page.Status == OpStatus.Ok)
        {
            _dueElsewhere = page.Customers.Count > 0 ? page.Customers[0].Task?.DueAtUtc : null;
            this.ArmClock();
        }
    }

    private void ForgetNextDue()
    {
        _dueGeneration++;
        _dueElsewhere = null;
        _dueCall.Cancel();
    }

    private DateTimeOffset? ArmedBoundary() => _isOpen() && _boundary != DateTimeOffset.MaxValue ? _boundary : null;
}

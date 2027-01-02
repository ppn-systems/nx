// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Contracts.Omnichannel.FollowUps;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace.Customers;
using Xunit;

namespace Nx.UI.Tests.Omnichannel.Customers;

/// <summary>The totals and the clock of the customers in care, without a view model.</summary>
public sealed class CustomerTotalsReaderTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_contact = Guid.Parse("01930000-0000-7000-8000-00000000e901");

    private readonly CountingTimeProvider _time = new(s_now);
    private readonly FakeCustomerCareClient _care = new();
    private bool _mine = true;

    private CustomerTotalsReader Reader(Func<bool>? rowsGiveNextDue = null)
        => new(
            this._care,
            this._time,
            static action => action(),
            static () => true,
            () => new CustomerListRequest(s_now.AddHours(13), CustomerListFilter.All, Guid.Empty, this._mine),
            rowsGiveNextDue ?? (static () => true),
            static (_, before) => before);

    [Fact]
    public async Task ChangesWithinTheGap_AreAnsweredByOneReadAfterIt()
    {
        using CustomerTotalsReader reader = this.Reader();
        int read = 0;
        int asked = 0;
        TaskCompletionSource later = new(TaskCreationOptions.RunContinuationsAsynchronously);
        reader.Read += () => read++;
        reader.Asked += () =>
        {
            if (++asked == 2)
            {
                later.SetResult();
            }
        };

        reader.Ask();
        reader.Ask();
        reader.Ask();

        Assert.Equal((1, 1, 1), (this._care.TotalsRequests.Count, read, asked));

        this._time.Advance(TimeSpan.FromSeconds(2));
        await later.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal((2, 2, 2), (this._care.TotalsRequests.Count, read, asked));
    }

    [Fact]
    public async Task TotalsOfAnOlderQuestion_DoNotLand()
    {
        using CustomerTotalsReader reader = this.Reader();
        TaskCompletionSource hold = new();
        this._care.HoldTotals = hold;
        reader.ReadNow();

        this._mine = false;
        hold.SetResult();
        await Task.Yield();

        Assert.Null(reader.Totals);

        reader.ReadNow();

        Assert.Equal(this._care.Totals, reader.Totals);
        Assert.Equal(this._care.Totals, reader.EveryPipeline);

        reader.Drop();

        Assert.Null(reader.Totals);
    }

    [Fact]
    public async Task ATaskOfTodayThatNoRowHolds_IsReadAndArmsTheClock()
    {
        DateTimeOffset due = s_now.AddHours(1);
        CustomerTask task = new(s_contact, s_contact, Guid.Empty, FollowUpKind.Call, string.Empty, due, 1, null);
        this._care.Customers.Add(new(
            "Lan", Guid.Empty, ChannelKind.ZaloPersonal, [], null, task, new(s_contact, true, due.ToUnixTimeMilliseconds())));
        using CustomerTotalsReader reader = this.Reader(static () => false);
        TaskCompletionSource passed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        reader.BoundaryPassed += passed.SetResult;

        reader.AskNextDue();

        Assert.Equal(CustomerListFilter.Today, Assert.Single(this._care.Requests).Request.Filter);

        this._time.AssertNoTimerFires(TimeSpan.FromMinutes(59));

        this._time.Advance(TimeSpan.FromMinutes(1));
        await passed.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void AStoppedReader_HasNoClockAndReadsNothingThatWaited()
    {
        using CustomerTotalsReader reader = this.Reader();
        int passed = 0;
        reader.BoundaryPassed += () => passed++;
        reader.NoteDue(s_now.AddHours(1));
        reader.ArmClock();
        reader.Ask();
        reader.Ask();

        reader.Stop();
        this._time.AssertNoTimerFires(TimeSpan.FromDays(1));

        Assert.Equal(0, passed);
        _ = Assert.Single(this._care.TotalsRequests);
    }
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using Microsoft.Extensions.Time.Testing;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Contracts.Omnichannel.FollowUps;
using Nx.UI.Core.Omnichannel;
using Nx.UI.ViewModels.Workspace.Customers;
using Xunit;

namespace Nx.UI.Tests.Omnichannel.Customers;

/// <summary>The rows of the customers in care and their buckets, without a view model.</summary>
public sealed class CustomerBucketsTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_lan = Guid.Parse("01930000-0000-7000-8000-00000000e901");
    private static readonly Guid s_minh = Guid.Parse("01930000-0000-7000-8000-00000000e902");
    private static readonly Guid s_new = Guid.Parse("01930000-0000-7000-8000-00000000d001");
    private static readonly Guid s_quoting = Guid.Parse("01930000-0000-7000-8000-00000000d002");

    private bool _board;
    private CustomerListFilter _filter = CustomerListFilter.All;

    private CustomerBuckets Buckets()
        => new(
            new FakeTimeProvider(s_now),
            static action => action(),
            static () => { },
            Guid.Empty,
            () => this._board,
            () => (this._filter, false, Guid.Empty),
            static _ => Guid.Empty,
            static _ => { },
            static _ => { });

    [Fact]
    public void ATask_MovesItsRowUnderTheChip_AndTakesItOut()
    {
        this._filter = CustomerListFilter.Today;
        CustomerBuckets buckets = this.Buckets();
        buckets.Land(buckets.List, Page(Entry(s_lan, s_new, s_now.AddHours(1)), Entry(s_minh, s_new, s_now.AddHours(2))), 0, keepTail: false);

        buckets.TakeTask(s_lan, Task(s_lan, s_now.AddHours(3)));

        Assert.Equal([s_lan, s_minh], buckets.List.Rows.Select(static r => r.ContactId));
        Assert.Equal(s_now.AddHours(2), buckets.FirstDue(s_now, s_now.AddHours(14)));

        buckets.TakeTask(s_lan, Task(s_lan, s_now.AddDays(1)));

        Assert.Equal([s_minh], buckets.List.Rows.Select(static r => r.ContactId));
        Assert.Null(buckets.Find(s_lan));
    }

    [Fact]
    public void APageReadBeforeAPush_DoesNotTakeItBack()
    {
        CustomerBuckets buckets = this.Board(out CustomerColumnViewModel first, out CustomerColumnViewModel second);
        buckets.Land(first, Page(Entry(s_lan, s_new)), 0, keepTail: false);
        long since = buckets.Sequence;

        buckets.TakeDeal(Deal(s_lan, s_quoting, version: 2));
        buckets.Land(first, Page(Entry(s_lan, s_new)), since, keepTail: false);

        Assert.Empty(first.Rows);
        Assert.Equal(s_lan, Assert.Single(second.Rows).ContactId);
    }

    [Fact]
    public void AMoveUnderWay_WinsOverAPage_UntilItIsAnswered()
    {
        CustomerBuckets buckets = this.Board(out CustomerColumnViewModel first, out CustomerColumnViewModel second);
        buckets.Land(first, Page(Entry(s_lan, s_new)), 0, keepTail: false);

        buckets.StartMove(buckets.Find(s_lan)!, Deal(s_lan, s_quoting));
        buckets.Land(first, Page(Entry(s_lan, s_new)), buckets.Sequence, keepTail: false);

        Assert.Empty(first.Rows);
        _ = Assert.Single(second.Rows);

        buckets.EndMove(s_lan);
        buckets.Land(first, Page(Entry(s_lan, s_new)), buckets.Sequence, keepTail: false);

        _ = Assert.Single(first.Rows);
        Assert.Empty(second.Rows);
    }

    [Fact]
    public void ACustomerWithoutARow_MarksTheReadColumnOfTheirStepOnce()
    {
        CustomerBuckets buckets = this.Board(out CustomerColumnViewModel first, out _);

        // Nothing of a column that was never read is missed.
        buckets.MarkStale(Deal(s_lan, s_new));
        Assert.Empty(buckets.TakeStale());

        buckets.Land(first, Page(), 0, keepTail: false);
        buckets.MarkStale(Deal(s_lan, s_new));
        buckets.MarkStale(Deal(s_minh, s_new));

        Assert.Same(first, Assert.Single(buckets.TakeStale()));
        Assert.Empty(buckets.TakeStale());
    }

    private CustomerBuckets Board(out CustomerColumnViewModel first, out CustomerColumnViewModel second)
    {
        this._board = true;
        CustomerBuckets buckets = this.Buckets();
        first = buckets.NewColumn(s_new);
        second = buckets.NewColumn(s_quoting);
        buckets.Columns.SynchronizeTo([first, second]);
        return buckets;
    }

    private static CustomerListPage Page(params CustomerListEntry[] entries) => new(OpStatus.Ok, entries, null);

    private static CustomerDeal Deal(Guid contact, Guid stage, int version = 1)
        => new(contact, contact, stage, string.Empty, null, DealOutcome.Open, DealLostReason.None, null, version);

    private static CustomerTask Task(Guid contact, DateTimeOffset due)
        => new(contact, contact, Guid.Empty, FollowUpKind.Call, string.Empty, due, 1, null);

    private static CustomerListEntry Entry(Guid contact, Guid stage, DateTimeOffset? due = null)
        => new(
            "Lan",
            Guid.Empty,
            ChannelKind.ZaloPersonal,
            [],
            Deal(contact, stage),
            due is { } at ? Task(contact, at) : null,
            new(contact, due is not null, due?.ToUnixTimeMilliseconds() ?? 0));
}

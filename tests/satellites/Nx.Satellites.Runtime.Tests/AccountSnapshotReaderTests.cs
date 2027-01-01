// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Xunit;

namespace Nx.Satellites.Runtime.Tests;

public sealed class AccountSnapshotReaderTests
{
    private readonly IChannelAccountStore _store = Substitute.For<IChannelAccountStore>();
    private readonly OrganizationId _x = OrganizationId.NewVersion7();
    private readonly OrganizationId _y = OrganizationId.NewVersion7();

    [Fact]
    public async Task ReadAsync_ManyAccountsOfOneOrganization_ListsThatOrganizationOnce()
    {
        List<ChannelAccountRecord> accounts = [.. Enumerable.Range(0, 5).Select(_ => this.Account(_x))];
        this.Lists(_x, [.. accounts]);
        List<(OrganizationId, Guid)> registered = [.. accounts.Select(a => (_x, a.Id))];

        IReadOnlyList<AccountReadOutcome> outcomes = await AccountSnapshotReader.ReadAsync(registered, _store, CancellationToken.None).ConfigureAwait(true);

        _ = _store.Received(1).ListChannelAccountsAsync(_x, Arg.Any<CancellationToken>());
        Assert.Equal(accounts.Select(static a => a.Id), outcomes.Select(static o => o.AccountId));
        Assert.Equal(accounts, outcomes.Select(static o => o.Record));
    }

    [Fact]
    public async Task ReadAsync_TwoOrganizations_ListsEachOnce()
    {
        ChannelAccountRecord a = this.Account(_x);
        ChannelAccountRecord b = this.Account(_y);
        ChannelAccountRecord c = this.Account(_x);
        this.Lists(_x, a, c);
        this.Lists(_y, b);

        IReadOnlyList<AccountReadOutcome> outcomes = await AccountSnapshotReader.ReadAsync(
            [(_x, a.Id), (_y, b.Id), (_x, c.Id)], _store, CancellationToken.None).ConfigureAwait(true);

        _ = _store.Received(1).ListChannelAccountsAsync(_x, Arg.Any<CancellationToken>());
        _ = _store.Received(1).ListChannelAccountsAsync(_y, Arg.Any<CancellationToken>());
        Assert.Equal([a, b, c], outcomes.Select(static o => o.Record));
        Assert.Equal([_x, _y, _x], outcomes.Select(static o => o.OrganizationId));
    }

    [Fact]
    public async Task ReadAsync_AccountMissingFromListing_YieldsNullRecordAndNoFailure()
    {
        this.Lists(_x);

        IReadOnlyList<AccountReadOutcome> outcomes = await AccountSnapshotReader.ReadAsync([(_x, Guid.NewGuid())], _store, CancellationToken.None).ConfigureAwait(true);

        AccountReadOutcome outcome = Assert.Single(outcomes);
        Assert.Null(outcome.Record);
        Assert.Null(outcome.Failure);
    }

    [Fact]
    public async Task ReadAsync_OrganizationListingThrows_FailsOnlyThatOrganizationsAccounts()
    {
        ChannelAccountRecord ok = this.Account(_y);
        _ = _store.ListChannelAccountsAsync(_x, Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("boom"));
        this.Lists(_y, ok);

        IReadOnlyList<AccountReadOutcome> outcomes = await AccountSnapshotReader.ReadAsync(
            [(_x, Guid.NewGuid()), (_y, ok.Id), (_x, Guid.NewGuid())], _store, CancellationToken.None).ConfigureAwait(true);

        _ = Assert.IsType<InvalidOperationException>(outcomes[0].Failure);
        Assert.Null(outcomes[0].Record);
        Assert.Same(outcomes[0].Failure, outcomes[2].Failure);
        Assert.Null(outcomes[2].Record);
        Assert.Null(outcomes[1].Failure);
        Assert.Equal(ok, outcomes[1].Record);
    }

    [Fact]
    public async Task ReadAsync_EmptyRegistered_NeverCallsListing()
    {
        IReadOnlyList<AccountReadOutcome> outcomes = await AccountSnapshotReader.ReadAsync([], _store, CancellationToken.None).ConfigureAwait(true);

        Assert.Empty(outcomes);
        Assert.Empty(_store.ReceivedCalls());
    }

    [Fact]
    public async Task ReadAsync_CancelledToken_Propagates()
    {
        using CancellationTokenSource cts = new();
        await cts.CancelAsync().ConfigureAwait(true);
        _ = _store.ListChannelAccountsAsync(_x, Arg.Any<CancellationToken>()).ThrowsAsync(new OperationCanceledException(cts.Token));

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => AccountSnapshotReader.ReadAsync([(_x, Guid.NewGuid())], _store, cts.Token)).ConfigureAwait(true);
    }

    private ChannelAccountRecord Account(OrganizationId organization)
        => new()
        {
            OrganizationId = organization,
            Id = Guid.CreateVersion7(),
            Kind = default,
            DisplayName = "Shop",
            CreatedByMemberId = MemberId.NewVersion7(),
            State = default,
        };

    private void Lists(OrganizationId organization, params ChannelAccountRecord[] accounts)
        => _store.ListChannelAccountsAsync(organization, Arg.Any<CancellationToken>()).Returns(accounts);
}

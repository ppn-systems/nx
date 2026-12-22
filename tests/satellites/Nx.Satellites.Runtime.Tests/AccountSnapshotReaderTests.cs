// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Nx.Satellites.Runtime.Tests;

public sealed class AccountSnapshotReaderTests
{
    private sealed record Account(Guid Id, string Name);

    [Fact]
    public async Task ReadAsync_ManyAccountsOfOneOrganization_ListsThatOrganizationOnce()
    {
        List<Account> accounts = [.. Enumerable.Range(0, 5).Select(static i => new Account(Guid.NewGuid(), $"a{i}"))];
        List<(string, Guid)> registered = [.. accounts.Select(static a => ("one", a.Id))];
        int calls = 0;

        IReadOnlyList<AccountReadOutcome<string, Account>> outcomes = await AccountSnapshotReader.ReadAsync(
            registered,
            (_, _) =>
            {
                calls++;
                return Task.FromResult<IReadOnlyList<Account>>(accounts);
            },
            static a => a.Id,
            CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(1, calls);
        Assert.Equal(accounts.Select(static a => a.Id), outcomes.Select(static o => o.AccountId));
        Assert.All(outcomes, static o => Assert.NotNull(o.Record));
    }

    [Fact]
    public async Task ReadAsync_TwoOrganizations_ListsEachOnce()
    {
        Account a = new(Guid.NewGuid(), "a");
        Account b = new(Guid.NewGuid(), "b");
        Account c = new(Guid.NewGuid(), "c");
        Dictionary<string, int> calls = [];

        IReadOnlyList<AccountReadOutcome<string, Account>> outcomes = await AccountSnapshotReader.ReadAsync(
            [("x", a.Id), ("y", b.Id), ("x", c.Id)],
            (key, _) =>
            {
                calls[key] = calls.GetValueOrDefault(key) + 1;
                return Task.FromResult<IReadOnlyList<Account>>(key == "x" ? [a, c] : [b]);
            },
            static r => r.Id,
            CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(1, calls["x"]);
        Assert.Equal(1, calls["y"]);
        Assert.Equal([a, b, c], outcomes.Select(static o => o.Record));
    }

    [Fact]
    public async Task ReadAsync_AccountMissingFromListing_YieldsNullRecordAndNoFailure()
    {
        IReadOnlyList<AccountReadOutcome<string, Account>> outcomes = await AccountSnapshotReader.ReadAsync(
            [("x", Guid.NewGuid())],
            static (_, _) => Task.FromResult<IReadOnlyList<Account>>([]),
            static r => r.Id,
            CancellationToken.None).ConfigureAwait(true);

        AccountReadOutcome<string, Account> outcome = Assert.Single(outcomes);
        Assert.Null(outcome.Record);
        Assert.Null(outcome.Failure);
    }

    [Fact]
    public async Task ReadAsync_OrganizationListingThrows_FailsOnlyThatOrganizationsAccounts()
    {
        Account ok = new(Guid.NewGuid(), "ok");

        IReadOnlyList<AccountReadOutcome<string, Account>> outcomes = await AccountSnapshotReader.ReadAsync(
            [("bad", Guid.NewGuid()), ("good", ok.Id), ("bad", Guid.NewGuid())],
            static (key, _) => key == "bad"
                ? Task.FromException<IReadOnlyList<Account>>(new InvalidOperationException("boom"))
                : Task.FromResult<IReadOnlyList<Account>>([new Account(Guid.Empty, "x")]),
            static r => r.Id,
            CancellationToken.None).ConfigureAwait(true);

        _ = Assert.IsType<InvalidOperationException>(outcomes[0].Failure);
        Assert.Null(outcomes[0].Record);
        Assert.Same(outcomes[0].Failure, outcomes[2].Failure);
        Assert.Null(outcomes[2].Record);
        Assert.Null(outcomes[1].Failure);
    }

    [Fact]
    public async Task ReadAsync_EmptyRegistered_NeverCallsListing()
    {
        int calls = 0;

        IReadOnlyList<AccountReadOutcome<string, Account>> outcomes = await AccountSnapshotReader.ReadAsync(
            new List<(string, Guid)>(),
            (_, _) =>
            {
                calls++;
                return Task.FromResult<IReadOnlyList<Account>>([]);
            },
            static r => r.Id,
            CancellationToken.None).ConfigureAwait(true);

        Assert.Empty(outcomes);
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task ReadAsync_CancelledToken_Propagates()
    {
        using CancellationTokenSource cts = new();
        await cts.CancelAsync().ConfigureAwait(true);

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AccountSnapshotReader.ReadAsync(
            [("x", Guid.NewGuid())],
            static (_, ct) => Task.FromException<IReadOnlyList<Account>>(new OperationCanceledException(ct)),
            static r => r.Id,
            cts.Token)).ConfigureAwait(true);
    }
}

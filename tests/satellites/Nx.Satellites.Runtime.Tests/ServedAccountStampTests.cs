// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Nx.Satellites.Runtime.Tests;

public sealed class ServedAccountStampTests
{
    [Fact]
    public async Task OneStatementPerOrganization_WithItsOwnAccounts()
    {
        Guid first = Guid.NewGuid();
        Guid second = Guid.NewGuid();
        Guid third = Guid.NewGuid();
        List<(string Organization, IReadOnlyList<Guid> Ids)> calls = [];

        await ServedAccountStamp.RunAsync(
            [("a", first), ("b", second), ("a", third)],
            (organization, ids, _) =>
            {
                calls.Add((organization, ids));
                return Task.CompletedTask;
            },
            static _ => Assert.Fail("No failure expected."),
            default).ConfigureAwait(true);

        Assert.Equal(2, calls.Count);
        Assert.Equal("a", calls[0].Organization);
        Assert.Equal([first, third], calls[0].Ids);
        Assert.Equal("b", calls[1].Organization);
        Assert.Equal([second], calls[1].Ids);
    }

    [Fact]
    public async Task FailingOrganization_IsReported_AndTheOthersAreStillStamped()
    {
        InvalidOperationException failure = new("database down");
        List<string> stamped = [];
        List<Exception> failures = [];

        await ServedAccountStamp.RunAsync(
            [("a", Guid.NewGuid()), ("b", Guid.NewGuid())],
            (organization, _, _) =>
            {
                if (organization == "a")
                {
                    return Task.FromException(failure);
                }

                stamped.Add(organization);
                return Task.CompletedTask;
            },
            failures.Add,
            default).ConfigureAwait(true);

        Assert.Same(failure, Assert.Single(failures));
        Assert.Equal(["b"], stamped);
    }

    [Fact]
    public async Task Cancellation_Propagates_AndIsNotReportedAsAFailure()
    {
        using CancellationTokenSource stop = new();
        await stop.CancelAsync().ConfigureAwait(true);
        List<Exception> failures = [];

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ServedAccountStamp.RunAsync(
            [("a", Guid.NewGuid())],
            static (_, _, ct) => Task.FromCanceled(ct),
            failures.Add,
            stop.Token)).ConfigureAwait(true);

        Assert.Empty(failures);
    }
}

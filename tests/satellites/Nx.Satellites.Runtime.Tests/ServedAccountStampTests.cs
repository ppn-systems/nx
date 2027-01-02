// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Xunit;

namespace Nx.Satellites.Runtime.Tests;

public sealed class ServedAccountStampTests
{
    private static readonly OrganizationId s_a = OrganizationId.NewVersion7();
    private static readonly OrganizationId s_b = OrganizationId.NewVersion7();

    [Fact]
    public async Task OneStatementPerOrganization_WithItsOwnAccounts()
    {
        Guid first = Guid.NewGuid();
        Guid second = Guid.NewGuid();
        Guid third = Guid.NewGuid();
        List<(OrganizationId Organization, IReadOnlyList<Guid> Ids)> calls = [];

        await ServedAccountStamp.RunAsync(
            [(s_a, first), (s_b, second), (s_a, third)],
            (organization, ids, _) =>
            {
                calls.Add((organization, ids));
                return Task.CompletedTask;
            },
            static _ => Assert.Fail("No failure expected."),
            default).ConfigureAwait(true);

        Assert.Equal(2, calls.Count);
        Assert.Equal(s_a, calls[0].Organization);
        Assert.Equal([first, third], calls[0].Ids);
        Assert.Equal(s_b, calls[1].Organization);
        Assert.Equal([second], calls[1].Ids);
    }

    [Fact]
    public async Task FailingOrganization_IsReported_AndTheOthersAreStillStamped()
    {
        InvalidOperationException failure = new("database down");
        List<OrganizationId> stamped = [];
        List<Exception> failures = [];

        await ServedAccountStamp.RunAsync(
            [(s_a, Guid.NewGuid()), (s_b, Guid.NewGuid())],
            (organization, _, _) =>
            {
                if (organization == s_a)
                {
                    return Task.FromException(failure);
                }

                stamped.Add(organization);
                return Task.CompletedTask;
            },
            failures.Add,
            default).ConfigureAwait(true);

        Assert.Same(failure, Assert.Single(failures));
        Assert.Equal([s_b], stamped);
    }

    [Fact]
    public async Task Cancellation_Propagates_AndIsNotReportedAsAFailure()
    {
        using CancellationTokenSource stop = new();
        await stop.CancelAsync().ConfigureAwait(true);
        List<Exception> failures = [];

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ServedAccountStamp.RunAsync(
            [(s_a, Guid.NewGuid())],
            static (_, _, ct) => Task.FromCanceled(ct),
            failures.Add,
            stop.Token)).ConfigureAwait(true);

        Assert.Empty(failures);
    }
}

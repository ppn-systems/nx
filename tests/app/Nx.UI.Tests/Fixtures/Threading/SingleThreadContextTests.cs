// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Nx.UI.Tests.Fixtures.Threading;

public sealed class SingleThreadContextTests
{
    [Fact]
    public async Task ABodyThatEndsCancelled_EndsTheRunCancelled()
    {
        using SingleThreadContext context = new();

        Task<int> run = context.RunAsync(static () => Task.FromCanceled<int>(new CancellationToken(canceled: true)));

        _ = await Assert.ThrowsAsync<TaskCanceledException>(() => run.WaitAsync(TimeSpan.FromSeconds(30))).ConfigureAwait(true);
    }
}

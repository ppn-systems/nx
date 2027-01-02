// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.Application.Internal;

/// <summary>The one rule for what follows a committed write: it is best effort and belongs to no request.</summary>
internal static class AfterCommit
{
    /// <summary>
    /// Runs <paramref name="publish"/> with a token that never cancels, since the change is stored whether or not the caller
    /// still waits. Whatever it throws goes to <paramref name="failed"/> and no further: clients converge by reading again.
    /// </summary>
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "The write has committed; a failed publish cannot take it back and must not fail the request.")]
    public static async Task PublishAsync(Func<CancellationToken, Task> publish, Action<Exception> failed)
    {
        try
        {
            await publish(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            failed(ex);
        }
    }
}

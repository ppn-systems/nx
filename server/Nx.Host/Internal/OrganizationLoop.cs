// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;

namespace Nx.Host.Internal;

/// <summary>The loop of timed work: a pass at start-up and every <see cref="Interval"/>, over every organization.</summary>
internal static class OrganizationLoop
{
    internal static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);

    public static async Task RunAsync(TimeProvider time, TimeSpan interval, Func<CancellationToken, Task> pass, CancellationToken ct)
    {
        try
        {
            using PeriodicTimer timer = new(interval, time);
            do
            {
                await pass(ct).ConfigureAwait(false);
            }
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Shutdown requested.
        }
    }

    /// <summary>
    /// One pass over every organization; one failing organization never stops the others. A list of organizations that
    /// cannot be read is reported to <paramref name="passFailed"/> with <see cref="Guid.Empty"/>.
    /// </summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A failing pass must not stop the periodic loop or the other organizations.")]
    public static async Task PassAsync(
        Func<CancellationToken, Task<IReadOnlyList<OrganizationId>>> listOrganizations,
        Func<OrganizationId, CancellationToken, Task> work,
        Action<Guid, string> passFailed,
        CancellationToken ct)
    {
        try
        {
            foreach (OrganizationId organization in await listOrganizations(ct).ConfigureAwait(false))
            {
                try
                {
                    await work(organization, ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
                {
                    passFailed(organization.Value, ex.GetType().Name);
                }
            }
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            passFailed(Guid.Empty, ex.GetType().Name);
        }
    }
}

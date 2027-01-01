// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Identity;
using Nx.Domain.Identifiers;
using Nx.Host.Internal;

namespace Nx.Host.Announcements;

/// <summary>
/// Starts and ends planned announcements. What was handled is recorded in the database, so nothing happens twice.
/// </summary>
internal sealed class AnnouncementWorker(
    IAnnouncementService service,
    Func<CancellationToken, Task<IReadOnlyList<OrganizationId>>> listOrganizations,
    TimeProvider time,
    ILogger logger)
{
    public Task RunAsync(CancellationToken ct) => OrganizationLoop.RunAsync(time, OrganizationLoop.Interval, this.RunPassAsync, ct);

    internal Task RunPassAsync(CancellationToken ct)
        => OrganizationLoop.PassAsync(listOrganizations, service.ProcessDueAsync, logger.AnnouncementPassFailed, ct);
}

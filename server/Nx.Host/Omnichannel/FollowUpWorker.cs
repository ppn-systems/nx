// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.FollowUps;
using Nx.Host.Internal;

namespace Nx.Host.Omnichannel;

/// <summary>
/// Fires the follow-ups whose time came; the member is told after the commit. Nothing is ever sent to a customer.
/// </summary>
internal sealed class FollowUpWorker(
    IFollowUpStore store,
    IFollowUpRealtimeNotifier realtime,
    Func<CancellationToken, Task<IReadOnlyList<OrganizationId>>> listOrganizations,
    TimeProvider time,
    ILogger logger)
    : DueWorker<DueFollowUp, FollowUpRecord>(listOrganizations, time)
{
    private static readonly Action<ILogger, Guid, string, Exception?> s_passFailed = LoggerMessage.Define<Guid, string>(
        LogLevel.Warning,
        new EventId(2238, "FollowUpPassFailed"),
        "Follow-up pass failed OrganizationId={OrganizationId}, ErrorType={ErrorType}.");

    private static readonly Action<ILogger, Guid, Guid, string, Exception?> s_failed = LoggerMessage.Define<Guid, Guid, string>(
        LogLevel.Warning,
        new EventId(2239, "FollowUpFailed"),
        "Follow-up not fired OrganizationId={OrganizationId}, FollowUpId={FollowUpId}, ErrorType={ErrorType}.");

    protected override Task<IReadOnlyList<DueFollowUp>> ListDueAsync(OrganizationId organization, DateTimeOffset now, DueFollowUp? after, int limit, CancellationToken ct)
        => store.ListDueAsync(organization, now, after, limit, ct);

    protected override Task<FollowUpRecord?> FireAsync(OrganizationId organization, DueFollowUp due, DateTimeOffset now, CancellationToken ct)
        => store.FireAsync(organization, due.Id, now, ct);

    // Committed: the publish is not cancelled with the worker.
    protected override Task TellAsync(OrganizationId organization, DueFollowUp due, FollowUpRecord fired)
        => realtime.PublishFollowUpDueAsync(organization, fired, CancellationToken.None);

    protected override void PassFailed(Guid organizationId, string exceptionType)
        => s_passFailed(logger, organizationId, exceptionType, null);

    protected override void ItemFailed(OrganizationId organization, DueFollowUp due, string exceptionType)
        => s_failed(logger, organization.Value, due.Id, exceptionType, null);
}

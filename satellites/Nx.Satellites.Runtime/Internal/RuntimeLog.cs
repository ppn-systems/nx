// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Microsoft.Extensions.Logging;
using Nx.Domain.Omnichannel.Accounts;

namespace Nx.Satellites.Runtime.Internal;

internal static partial class RuntimeLog
{
    [LoggerMessage(EventId = 5600, Level = LogLevel.Warning, Message = "Recovered stale outbound jobs of account {ChannelAccountId}: {Requeued} requeued, {Failed} failed.")]
    public static partial void OutboundJobsReclaimed(this ILogger logger, Guid channelAccountId, int requeued, int failed);

    [LoggerMessage(EventId = 5601, Level = LogLevel.Warning, Message = "Outbound job {JobId} was reclaimed before its send started; nothing was sent.")]
    public static partial void ClaimLost(this ILogger logger, Guid jobId);

    [LoggerMessage(EventId = 5602, Level = LogLevel.Information, Message = "Outbound job {JobId} finished as {Outcome}.")]
    public static partial void Finished(this ILogger logger, Guid jobId, string outcome);

    [LoggerMessage(EventId = 5603, Level = LogLevel.Error, Message = "Outbound job {JobId} faulted ({ErrorType}).")]
    public static partial void JobFaulted(this ILogger logger, Guid jobId, string errorType);

    [LoggerMessage(EventId = 5604, Level = LogLevel.Warning, Message = "Releasing unfinished outbound jobs of account {ChannelAccountId} failed ({ErrorType}); the lease sweep recovers them.")]
    public static partial void OutboundReleaseFailed(this ILogger logger, Guid channelAccountId, string errorType);

    [LoggerMessage(EventId = 5605, Level = LogLevel.Warning, Message = "Failing outbound job {JobId} after a fault did not succeed ({ErrorType}); the lease sweep recovers it.")]
    public static partial void FailRecordingFailed(this ILogger logger, Guid jobId, string errorType);

    [LoggerMessage(EventId = 5606, Level = LogLevel.Information, Message = "Failed {Count} pending outbound jobs of the inactive account {ChannelAccountId}.")]
    public static partial void PendingJobsFailed(this ILogger logger, Guid channelAccountId, int count);

    [LoggerMessage(EventId = 5607, Level = LogLevel.Warning, Message = "An outbound job write was lost during a stop ({ErrorType}); the lease sweep decides the job.")]
    public static partial void WriteLostDuringStop(this ILogger logger, string errorType);

    [LoggerMessage(EventId = 5608, Level = LogLevel.Warning, Message = "Database role {Role} is privileged (superuser={Super}, bypassrls={Bypass}); row-level security is NOT enforced; allowed only because NX_ENVIRONMENT=Development.")]
    public static partial void PrivilegedRoleAllowedInDevelopment(this ILogger logger, string role, bool super, bool bypass);

    [LoggerMessage(EventId = 5609, Level = LogLevel.Critical, Message = "Refusing to start: database role {Role} has superuser={Super} bypassrls={Bypass}; row-level security would not be enforced. Use a non-superuser, non-BYPASSRLS login role (see docs/deploy/README.md).")]
    public static partial void PrivilegedRoleRefused(this ILogger logger, string role, bool super, bool bypass);

    [LoggerMessage(EventId = 5610, Level = LogLevel.Information, Message = "Expired {Count} stale connector commands of an organization.")]
    public static partial void CommandsExpired(this ILogger logger, int count);

    [LoggerMessage(EventId = 5611, Level = LogLevel.Warning, Message = "Connector command {CommandId} crashed ({ErrorType}).")]
    public static partial void CommandCrashed(this ILogger logger, string errorType, Guid commandId);

    [LoggerMessage(EventId = 5612, Level = LogLevel.Information, Message = "Connector command {CommandId} ({Kind}) finished as {State}.")]
    public static partial void CommandFailed(this ILogger logger, Guid commandId, ConnectorCommandKind kind, ConnectorCommandState state);

    [LoggerMessage(EventId = 5613, Level = LogLevel.Warning, Message = "Sweep failed ({ErrorType}).")]
    public static partial void SweepFailed(this ILogger logger, string errorType);

    [LoggerMessage(EventId = 5614, Level = LogLevel.Warning, Message = "Sweep step {Stage} failed ({ErrorType}); the rest of the sweep continues.")]
    public static partial void SweepItemFailed(this ILogger logger, string stage, string errorType);

    [LoggerMessage(EventId = 5615, Level = LogLevel.Warning, Message = "Notification listener failed ({ErrorType}); it reconnects with backoff.")]
    public static partial void ListenerFailed(this ILogger logger, string errorType);

    [LoggerMessage(EventId = 5616, Level = LogLevel.Warning, Message = "Outbound delivery pass for account {ChannelAccountId} failed ({ErrorType}); later signals still run.")]
    public static partial void OutboundPumpFailed(this ILogger logger, Guid channelAccountId, string errorType);

    [LoggerMessage(EventId = 5617, Level = LogLevel.Warning, Message = "Provider call for outbound job {JobId} timed out; the outcome is unknown and the job is not retried.")]
    public static partial void OutboundSendTimedOut(this ILogger logger, Guid jobId);

    [LoggerMessage(EventId = 5618, Level = LogLevel.Error, Message = "Notification listener ended before the stop ({ErrorType}); only the periodic sweep finds new work until the connector restarts.")]
    public static partial void ListenerEnded(this ILogger logger, string errorType);
}

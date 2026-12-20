// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Microsoft.Extensions.Logging;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Omnichannel;

namespace Nx.Connector.Zalo.Internal;

/// <summary>Structured log messages. Parameters are ids, counters, and states only — never text, names, cookies, or QR data.</summary>
internal static partial class Logging
{
    [LoggerMessage(EventId = 5200, Level = LogLevel.Information, Message = "Zalo connector started (environment {Environment}).")]
    public static partial void Started(this ILogger logger, string environment);

    [LoggerMessage(EventId = 5201, Level = LogLevel.Information, Message = "Zalo connector stopped.")]
    public static partial void Stopped(this ILogger logger);

    [LoggerMessage(EventId = 5202, Level = LogLevel.Information, Message = "Runtime started for account {ChannelAccountId} in organization {OrganizationId}.")]
    public static partial void RuntimeStarted(this ILogger logger, Guid channelAccountId, Guid organizationId);

    [LoggerMessage(EventId = 5203, Level = LogLevel.Information, Message = "Runtime stopped for account {ChannelAccountId}.")]
    public static partial void RuntimeStopped(this ILogger logger, Guid channelAccountId);

    [LoggerMessage(EventId = 5204, Level = LogLevel.Warning, Message = "Account {ChannelAccountId} moved to state {State} (reason {Reason}).")]
    public static partial void AccountStateChanged(this ILogger logger, Guid channelAccountId, ChannelAccountState state, string reason);

    [LoggerMessage(EventId = 5205, Level = LogLevel.Debug, Message = "Dropped group-thread message for account {ChannelAccountId} (total dropped {Dropped}).")]
    public static partial void GroupDropped(this ILogger logger, Guid channelAccountId, long dropped);

    [LoggerMessage(EventId = 5206, Level = LogLevel.Warning, Message = "Failed to process inbound message for account {ChannelAccountId}.")]
    public static partial void InboundFailed(this ILogger logger, Exception exception, Guid channelAccountId);

    [LoggerMessage(EventId = 5208, Level = LogLevel.Information, Message = "Zalo uid lease for account {ChannelAccountId} is held by another replica; not starting.")]
    public static partial void LeaseUnavailable(this ILogger logger, Guid channelAccountId);

    [LoggerMessage(EventId = 5209, Level = LogLevel.Warning, Message = "Lease connection lost; stopping {Count} runtime(s).")]
    public static partial void LeaseLost(this ILogger logger, int count);

    [LoggerMessage(EventId = 5210, Level = LogLevel.Information, Message = "Connector command {CommandId} ({Kind}) finished as {State}.")]
    public static partial void CommandFinished(this ILogger logger, Guid commandId, ConnectorCommandKind kind, ConnectorCommandState state);

    [LoggerMessage(EventId = 5211, Level = LogLevel.Warning, Message = "Connector command {CommandId} crashed.")]
    public static partial void CommandCrashed(this ILogger logger, Exception exception, Guid commandId);

    [LoggerMessage(EventId = 5212, Level = LogLevel.Information, Message = "Outbound job {JobId} finished as {Outcome}.")]
    public static partial void OutboundFinished(this ILogger logger, Guid jobId, string outcome);

    [LoggerMessage(EventId = 5213, Level = LogLevel.Warning, Message = "Sweep failed.")]
    public static partial void SweepFailed(this ILogger logger, Exception exception);

    [LoggerMessage(EventId = 5214, Level = LogLevel.Warning, Message = "Runtime for account {ChannelAccountId} did not stop within the shutdown budget.")]
    public static partial void ShutdownTimeout(this ILogger logger, Guid channelAccountId);

    [LoggerMessage(EventId = 5215, Level = LogLevel.Warning, Message = "Media download for a {Kind} was refused or failed ({Failure}).")]
    public static partial void MediaDownloadFailed(this ILogger logger, string kind, Nx.Satellites.Http.MediaDownloadFailure failure);

    [LoggerMessage(EventId = 5216, Level = LogLevel.Warning, Message = "Media upload for a {Kind} failed.")]
    public static partial void MediaUploadFailed(this ILogger logger, string kind);

    [LoggerMessage(EventId = 5217, Level = LogLevel.Information, Message = "Re-hosted a {Kind} ({ContentType}, {SizeBytes} bytes).")]
    public static partial void MediaRehosted(this ILogger logger, string kind, string contentType, long sizeBytes);

    [LoggerMessage(EventId = 5218, Level = LogLevel.Information, Message = "Avatar of a contact of account {ChannelAccountId} was {Outcome}.")]
    public static partial void AvatarChecked(this ILogger logger, Guid channelAccountId, string outcome);

    [LoggerMessage(EventId = 5219, Level = LogLevel.Warning, Message = "Avatar check of account {ChannelAccountId} failed on a database error ({ErrorType}); the worker continues.")]
    public static partial void AvatarStoreFailed(this ILogger logger, Guid channelAccountId, string errorType);

    [LoggerMessage(EventId = 5220, Level = LogLevel.Information, Message = "Runtime of account {ChannelAccountId} ended and was removed; its lease was released.")]
    public static partial void RuntimeRemoved(this ILogger logger, Guid channelAccountId);

    [LoggerMessage(EventId = 5221, Level = LogLevel.Information, Message = "Failed {Count} pending outbound jobs of the logged-out account {ChannelAccountId}.")]
    public static partial void PendingJobsFailed(this ILogger logger, Guid channelAccountId, int count);

    [LoggerMessage(EventId = 5230, Level = LogLevel.Warning, Message = "Database role {Role} is privileged (superuser={Super}, bypassrls={Bypass}); row-level security is NOT enforced; allowed only because NX_ENVIRONMENT=Development.")]
    public static partial void PrivilegedRoleAllowedInDevelopment(this ILogger logger, string role, bool super, bool bypass);

    [LoggerMessage(EventId = 5231, Level = LogLevel.Critical, Message = "Refusing to start: database role {Role} has superuser={Super} bypassrls={Bypass}; row-level security would not be enforced. Use a non-superuser, non-BYPASSRLS login role (see docs/deploy/README.md).")]
    public static partial void PrivilegedRoleRefused(this ILogger logger, string role, bool super, bool bypass);

    [LoggerMessage(EventId = 5222, Level = LogLevel.Warning, Message = "Recovered stale outbound jobs of account {ChannelAccountId}: {Requeued} requeued, {Failed} failed.")]
    public static partial void OutboundJobsReclaimed(this ILogger logger, Guid channelAccountId, int requeued, int failed);

    [LoggerMessage(EventId = 5223, Level = LogLevel.Error, Message = "Outbound job {JobId} faulted ({ErrorType}).")]
    public static partial void OutboundJobFaulted(this ILogger logger, Guid jobId, string errorType);

    [LoggerMessage(EventId = 5224, Level = LogLevel.Warning, Message = "Outbound job {JobId} was reclaimed before its send started; nothing was sent.")]
    public static partial void OutboundClaimLost(this ILogger logger, Guid jobId);

    [LoggerMessage(EventId = 5225, Level = LogLevel.Warning, Message = "Releasing unfinished outbound jobs of account {ChannelAccountId} failed ({ErrorType}); the lease sweep recovers them.")]
    public static partial void OutboundReleaseFailed(this ILogger logger, Guid channelAccountId, string errorType);

    [LoggerMessage(EventId = 5226, Level = LogLevel.Warning, Message = "Failing outbound job {JobId} after a fault did not succeed ({ErrorType}); the lease sweep recovers it.")]
    public static partial void OutboundFailRecordingFailed(this ILogger logger, Guid jobId, string errorType);

    [LoggerMessage(EventId = 5227, Level = LogLevel.Information, Message = "Expired {Count} stale Zalo connector commands of an organization.")]
    public static partial void CommandsExpired(this ILogger logger, int count);

    [LoggerMessage(EventId = 5232, Level = LogLevel.Warning, Message = "Notification listener failed ({ErrorType}); it reconnects with backoff.")]
    public static partial void ListenerFailed(this ILogger logger, string errorType);

    [LoggerMessage(EventId = 5233, Level = LogLevel.Warning, Message = "Provider call for outbound job {JobId} timed out; the outcome is unknown and the job is not retried.")]
    public static partial void OutboundSendTimedOut(this ILogger logger, Guid jobId);

    [LoggerMessage(EventId = 5234, Level = LogLevel.Warning, Message = "Outbound delivery pass for account {ChannelAccountId} failed ({ErrorType}); later signals still run.")]
    public static partial void OutboundPumpFailed(this ILogger logger, Guid channelAccountId, string errorType);

    [LoggerMessage(EventId = 5235, Level = LogLevel.Warning, Message = "Sweep step {Stage} failed ({ErrorType}); the rest of the sweep continues.")]
    public static partial void SweepItemFailed(this ILogger logger, string stage, string errorType);

    [LoggerMessage(EventId = 5236, Level = LogLevel.Warning, Message = "Audit write for channel account {ChannelAccountId} of organization {OrganizationId} (action {Action}) failed; the command result is unchanged.")]
    public static partial void ChannelAccountAuditFailed(this ILogger logger, Guid organizationId, Guid channelAccountId, byte action);

    [LoggerMessage(EventId = 5240, Level = LogLevel.Information, Message = "Unclassified Zalo content: msgType {MsgType}, action {Action}, content {ContentKind}, properties [{PropertyNames}].")]
    public static partial void ContentShapeObserved(this ILogger logger, string msgType, string action, string contentKind, string propertyNames);
}

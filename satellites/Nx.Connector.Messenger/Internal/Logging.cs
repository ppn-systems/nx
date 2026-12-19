// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Microsoft.Extensions.Logging;

namespace Nx.Connector.Messenger.Internal;

/// <summary>Structured log messages. Parameters are ids, counters, HTTP status and Graph codes only — never text, PSIDs, names, tokens or response bodies.</summary>
internal static partial class Logging
{
    [LoggerMessage(EventId = 5400, Level = LogLevel.Information, Message = "Messenger connector started (environment {Environment}).")]
    public static partial void Started(this ILogger logger, string environment);

    [LoggerMessage(EventId = 5401, Level = LogLevel.Information, Message = "Messenger connector stopped.")]
    public static partial void Stopped(this ILogger logger);

    [LoggerMessage(EventId = 5402, Level = LogLevel.Warning, Message = "Recovered stale outbound jobs of account {ChannelAccountId}: {Requeued} requeued, {Failed} failed.")]
    public static partial void OutboundJobsReclaimed(this ILogger logger, Guid channelAccountId, int requeued, int failed);

    [LoggerMessage(EventId = 5403, Level = LogLevel.Warning, Message = "Outbound job {JobId} was reclaimed before its send started; nothing was sent.")]
    public static partial void OutboundClaimLost(this ILogger logger, Guid jobId);

    [LoggerMessage(EventId = 5404, Level = LogLevel.Information, Message = "Outbound job {JobId} finished as {Outcome}.")]
    public static partial void OutboundFinished(this ILogger logger, Guid jobId, string outcome);

    [LoggerMessage(EventId = 5405, Level = LogLevel.Error, Message = "Outbound job {JobId} faulted ({ErrorType}).")]
    public static partial void OutboundJobFaulted(this ILogger logger, Guid jobId, string errorType);

    [LoggerMessage(EventId = 5406, Level = LogLevel.Warning, Message = "Releasing unfinished outbound jobs of account {ChannelAccountId} failed ({ErrorType}); the lease sweep recovers them.")]
    public static partial void OutboundReleaseFailed(this ILogger logger, Guid channelAccountId, string errorType);

    [LoggerMessage(EventId = 5407, Level = LogLevel.Warning, Message = "Failing outbound job {JobId} after a fault did not succeed ({ErrorType}); the lease sweep recovers it.")]
    public static partial void OutboundFailRecordingFailed(this ILogger logger, Guid jobId, string errorType);

    [LoggerMessage(EventId = 5408, Level = LogLevel.Warning, Message = "Outbound delivery pass for account {ChannelAccountId} failed ({ErrorType}); later signals still run.")]
    public static partial void OutboundPumpFailed(this ILogger logger, Guid channelAccountId, string errorType);

    [LoggerMessage(EventId = 5409, Level = LogLevel.Warning, Message = "Sweep step {Stage} failed ({ErrorType}); the rest of the sweep continues.")]
    public static partial void SweepItemFailed(this ILogger logger, string stage, string errorType);

    [LoggerMessage(EventId = 5410, Level = LogLevel.Warning, Message = "Sweep failed.")]
    public static partial void SweepFailed(this ILogger logger, Exception exception);

    [LoggerMessage(EventId = 5411, Level = LogLevel.Warning, Message = "Notification listener failed ({ErrorType}); it reconnects with backoff.")]
    public static partial void ListenerFailed(this ILogger logger, string errorType);

    [LoggerMessage(EventId = 5412, Level = LogLevel.Warning, Message = "Graph call for a Page was rejected (http {HttpStatus}, code {ErrorCode}, subcode {ErrorSubcode}).")]
    public static partial void GraphRejected(this ILogger logger, int httpStatus, int errorCode, int errorSubcode);

    [LoggerMessage(EventId = 5413, Level = LogLevel.Warning, Message = "Graph call for outbound job {JobId} timed out; the outcome is unknown and the job is not retried.")]
    public static partial void OutboundSendTimedOut(this ILogger logger, Guid jobId);

    [LoggerMessage(EventId = 5414, Level = LogLevel.Information, Message = "Failed {Count} pending outbound jobs of the inactive account {ChannelAccountId}.")]
    public static partial void PendingJobsFailed(this ILogger logger, Guid channelAccountId, int count);

    [LoggerMessage(EventId = 5434, Level = LogLevel.Warning, Message = "Messenger media download failed (kind {Kind}, failure {Failure}).")]
    public static partial void MediaDownloadFailed(this ILogger logger, string kind, Nx.Connector.Messenger.Media.MediaDownloadFailure failure);

    [LoggerMessage(EventId = 5435, Level = LogLevel.Warning, Message = "Messenger media upload failed (kind {Kind}).")]
    public static partial void MediaUploadFailed(this ILogger logger, string kind);

    [LoggerMessage(EventId = 5436, Level = LogLevel.Information, Message = "Messenger media re-hosted (kind {Kind}, content type {ContentType}, {SizeBytes} bytes).")]
    public static partial void MediaRehosted(this ILogger logger, string kind, string contentType, long sizeBytes);

    [LoggerMessage(EventId = 5437, Level = LogLevel.Warning, Message = "Messenger attachment given up; the placeholder message is delivered (kind {Kind}, failure {Failure}).")]
    public static partial void MediaDeadLettered(this ILogger logger, string kind, Nx.Connector.Messenger.Media.MediaDownloadFailure failure);

    [LoggerMessage(EventId = 5438, Level = LogLevel.Warning, Message = "NX_S3_BUCKET is not set; Messenger attachments are not re-hosted and customers' media is delivered as placeholders.")]
    public static partial void MediaNotConfigured(this ILogger logger);

    [LoggerMessage(EventId = 5439, Level = LogLevel.Warning, Message = "Media pass for account {ChannelAccountId} failed ({ExceptionType}); the next signal or sweep retries.")]
    public static partial void MediaPassFailed(this ILogger logger, Guid channelAccountId, string exceptionType);

    [LoggerMessage(EventId = 5430, Level = LogLevel.Warning, Message = "Database role {Role} is privileged (superuser={Super}, bypassrls={Bypass}); row-level security is NOT enforced; allowed only because NX_ENVIRONMENT=Development.")]
    public static partial void PrivilegedRoleAllowedInDevelopment(this ILogger logger, string role, bool super, bool bypass);

    [LoggerMessage(EventId = 5432, Level = LogLevel.Warning, Message = "Stored Page token of account {ChannelAccountId} cannot be read (wrong key, tampered or foreign blob); reconnect the Page.")]
    public static partial void PageTokenUnreadable(this ILogger logger, Guid channelAccountId);

    [LoggerMessage(EventId = 5433, Level = LogLevel.Warning, Message = "NX_PAGE_TOKEN_KEY is not set; stored Page tokens cannot be read and no Page can send until it is configured.")]
    public static partial void PageTokenKeyAbsent(this ILogger logger);

    [LoggerMessage(EventId = 5431, Level = LogLevel.Critical, Message = "Refusing to start: database role {Role} has superuser={Super} bypassrls={Bypass}; row-level security would not be enforced. Use a non-superuser, non-BYPASSRLS login role (see docs/deploy/README.md).")]
    public static partial void PrivilegedRoleRefused(this ILogger logger, string role, bool super, bool bypass);
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Microsoft.Extensions.Logging;
using Nx.Domain.Push;

namespace Nx.FCM.Internal;

/// <summary>Structured log messages. Parameters are ids, counters, enum names, exception type names and a token fingerprint only — never message text, names, phones, full device tokens, or <c>Exception.Message</c>.</summary>
internal static partial class Logging
{
    [LoggerMessage(EventId = 5300, Level = LogLevel.Information, Message = "push job {JobId} provider {Provider} device {DeviceId} token {Fingerprint} -> {Outcome} http {Status} ({Code})")]
    public static partial void PushDeliveryAttempted(this ILogger logger, Guid jobId, PushProvider provider, Guid deviceId, string fingerprint, PushDeviceOutcome outcome, int status, string code);

    [LoggerMessage(EventId = 5301, Level = LogLevel.Warning, Message = "push job {JobId} provider {Provider} device {DeviceId} transport failure {ExceptionType}")]
    public static partial void PushTransportFailure(this ILogger logger, Guid jobId, PushProvider provider, Guid deviceId, string exceptionType);

    [LoggerMessage(EventId = 5302, Level = LogLevel.Error, Message = "push job {JobId} dispatch failed: {ExceptionType}")]
    public static partial void PushJobDispatchFailed(this ILogger logger, Guid jobId, string exceptionType);

    [LoggerMessage(EventId = 5303, Level = LogLevel.Error, Message = "push organization {OrganizationId} processing failed: {ExceptionType}")]
    public static partial void PushOrganizationFailed(this ILogger logger, Guid organizationId, string exceptionType);

    [LoggerMessage(EventId = 5304, Level = LogLevel.Error, Message = "push sweep failed: {ExceptionType}")]
    public static partial void PushSweepFailed(this ILogger logger, string exceptionType);

    [LoggerMessage(EventId = 5305, Level = LogLevel.Critical, Message = "Configuration error: {Message}")]
    public static partial void ConfigurationError(this ILogger logger, string message);

    [LoggerMessage(EventId = 5306, Level = LogLevel.Information, Message = "push providers: fcm={Fcm} apns={Apns} wns={Wns}")]
    public static partial void PushProvidersEnabled(this ILogger logger, bool fcm, bool apns, bool wns);

    [LoggerMessage(EventId = 5307, Level = LogLevel.Warning, Message = "all push providers are disabled; due jobs will be marked no_device (provider_disabled)")]
    public static partial void AllProvidersDisabled(this ILogger logger);

    [LoggerMessage(EventId = 5308, Level = LogLevel.Warning, Message = "listener error: {ExceptionType}")]
    public static partial void ListenerError(this ILogger logger, string exceptionType);

    [LoggerMessage(EventId = 5309, Level = LogLevel.Information, Message = "Nx.FCM started")]
    public static partial void Started(this ILogger logger);

    [LoggerMessage(EventId = 5310, Level = LogLevel.Information, Message = "Nx.FCM stopped")]
    public static partial void Stopped(this ILogger logger);

    [LoggerMessage(EventId = 5311, Level = LogLevel.Error, Message = "FCM configuration invalid ({ExceptionType}); FCM disabled")]
    public static partial void FcmConfigurationInvalid(this ILogger logger, string exceptionType);

    [LoggerMessage(EventId = 5312, Level = LogLevel.Error, Message = "APNs configuration invalid ({ExceptionType}); APNs disabled")]
    public static partial void ApnsConfigurationInvalid(this ILogger logger, string exceptionType);

    [LoggerMessage(EventId = 5313, Level = LogLevel.Warning, Message = "Database role {Role} is privileged (superuser={Super}, bypassrls={Bypass}); row-level security is NOT enforced; allowed only because NX_ENVIRONMENT=Development.")]
    public static partial void PrivilegedRoleAllowedInDevelopment(this ILogger logger, string role, bool super, bool bypass);

    [LoggerMessage(EventId = 5314, Level = LogLevel.Critical, Message = "Refusing to start: database role {Role} has superuser={Super} bypassrls={Bypass}; row-level security would not be enforced. Use a non-superuser, non-BYPASSRLS login role (see docs/deploy/README.md).")]
    public static partial void PrivilegedRoleRefused(this ILogger logger, string role, bool super, bool bypass);

    [LoggerMessage(EventId = 5315, Level = LogLevel.Critical, Message = "push worker stopped unexpectedly: {ExceptionType}")]
    public static partial void PushWorkerStoppedUnexpectedly(this ILogger logger, string exceptionType);

    [LoggerMessage(EventId = 5316, Level = LogLevel.Warning, Message = "push job {JobId} dispatch exceeded its deadline; claim left for the stale sweep")]
    public static partial void PushJobDispatchTimedOut(this ILogger logger, Guid jobId);

    [LoggerMessage(EventId = 5317, Level = LogLevel.Information, Message = "push organization {OrganizationId} expired {Count} stale jobs")]
    public static partial void PushJobsExpired(this ILogger logger, Guid organizationId, int count);

    [LoggerMessage(EventId = 5318, Level = LogLevel.Warning, Message = "push organization {OrganizationId} outcomes were lost during a stop ({ExceptionType}); the stale-claim sweep recovers them")]
    public static partial void PushOutcomesLostDuringStop(this ILogger logger, Guid organizationId, string exceptionType);
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Microsoft.Extensions.Logging;

namespace Nx.Host.Omnichannel;

/// <summary>
/// Log definitions for the omnichannel host workers (ids, counts and exception type names only). They use
/// <see cref="LoggerMessage.Define{T1,T2}(LogLevel, EventId, string)"/> delegates (AOT-safe, no reflection): generated
/// logger messages are reserved for the central <c>Internal/Logging.cs</c>, and feature logs sit beside their feature.
/// </summary>
internal static class OmnichannelHostLogging
{
    private static readonly Action<ILogger, Guid, Guid, int, string, Exception?> s_inboundEventFailed = LoggerMessage.Define<Guid, Guid, int, string>(
        LogLevel.Warning,
        new EventId(3101, nameof(InboundEventFailed)),
        "Omnichannel inbound event failed OrganizationId={OrganizationId}, EventId={EventId}, Attempts={Attempts}, Reason={Reason}.");

    private static readonly Action<ILogger, Guid, int, int, Exception?> s_inboundBatch = LoggerMessage.Define<Guid, int, int>(
        LogLevel.Debug,
        new EventId(3102, nameof(InboundBatch)),
        "Omnichannel inbound batch OrganizationId={OrganizationId}, Processed={Processed}, Created={Created}.");

    private static readonly Action<ILogger, Exception?> s_sweepFailed = LoggerMessage.Define(
        LogLevel.Warning,
        new EventId(3103, nameof(SweepFailed)),
        "Omnichannel sweep failed.");

    private static readonly Action<ILogger, string, Exception?> s_relayFailed = LoggerMessage.Define<string>(
        LogLevel.Warning,
        new EventId(3104, nameof(RelayFailed)),
        "Omnichannel event relay failed Channel={Channel}.");

    private static readonly Action<ILogger, Guid, Guid, int, string, Exception?> s_inboundEventDeadLettered = LoggerMessage.Define<Guid, Guid, int, string>(
        LogLevel.Warning,
        new EventId(3105, nameof(InboundEventDeadLettered)),
        "Omnichannel inbound event dead-lettered OrganizationId={OrganizationId}, EventId={EventId}, Attempts={Attempts}, Code={Code}.");

    private static readonly Action<ILogger, Guid, int, Exception?> s_inboundDeadLetterBacklog = LoggerMessage.Define<Guid, int>(
        LogLevel.Warning,
        new EventId(3106, nameof(InboundDeadLetterBacklog)),
        "Omnichannel inbound dead-letter backlog OrganizationId={OrganizationId}, Count={Count}.");

    private static readonly Action<ILogger, Guid, string, Exception?> s_inboundOrganizationFailed = LoggerMessage.Define<Guid, string>(
        LogLevel.Warning,
        new EventId(3107, nameof(InboundOrganizationFailed)),
        "Omnichannel inbound organization run failed OrganizationId={OrganizationId}, ExceptionType={ExceptionType}.");

    private static readonly Action<ILogger, string, string, Exception?> s_notificationListenerFailed = LoggerMessage.Define<string, string>(
        LogLevel.Warning,
        new EventId(3108, nameof(NotificationListenerFailed)),
        "Omnichannel notification listener failed Listener={Listener}, ExceptionType={ExceptionType}.");

    private static readonly Action<ILogger, Guid, Guid, Exception?> s_inboundEventDropped = LoggerMessage.Define<Guid, Guid>(
        LogLevel.Information,
        new EventId(3109, nameof(InboundEventDropped)),
        "Omnichannel inbound event dropped for a disabled channel account EventId={EventId}, ChannelAccountId={ChannelAccountId}.");

    private static readonly Action<ILogger, Guid, int, Exception?> s_inboundPayloadsRedacted = LoggerMessage.Define<Guid, int>(
        LogLevel.Information,
        new EventId(3110, nameof(InboundPayloadsRedacted)),
        "Redacted processed inbound event payloads: organization {OrganizationId}, count {Count}.");

    private static readonly Action<ILogger, Guid, int, Exception?> s_deadLetteredPayloadsRedacted = LoggerMessage.Define<Guid, int>(
        LogLevel.Information,
        new EventId(3113, nameof(DeadLetteredPayloadsRedacted)),
        "Redacted dead-lettered inbound event payloads: organization {OrganizationId}, count {Count}.");

    private static readonly Action<ILogger, Guid, Exception?> s_inboundMediaHoldExpired = LoggerMessage.Define<Guid>(
        LogLevel.Warning,
        new EventId(3111, nameof(InboundMediaHoldExpired)),
        "Omnichannel inbound event applied with its attachment still un-rehosted (connector down or slow) EventId={EventId}.");

    private static readonly Action<ILogger, Guid, string, int, Exception?> s_relayNotificationsDropped = LoggerMessage.Define<Guid, string, int>(
        LogLevel.Warning,
        new EventId(3112, nameof(RelayNotificationsDropped)),
        "Omnichannel event relay dropped notifications over its limit OrganizationId={OrganizationId}, Channel={Channel}, Count={Count}.");

    private static readonly Action<ILogger, Guid, string, string, Exception?> s_connectorActionExpiryFailed = LoggerMessage.Define<Guid, string, string>(
        LogLevel.Warning,
        new EventId(3114, nameof(ConnectorActionExpiryFailed)),
        "Omnichannel connector action expiry failed OrganizationId={OrganizationId}, Action={Action}, ExceptionType={ExceptionType}.");

    private static readonly Action<ILogger, string, Exception?> s_inboundListenerEnded = LoggerMessage.Define<string>(
        LogLevel.Error,
        new EventId(3115, nameof(InboundListenerEnded)),
        "Omnichannel inbound listener ended before the host stopped ExceptionType={ExceptionType}. Only the periodic sweep applies new events until the host restarts.");

    public static void InboundListenerEnded(this ILogger logger, string exceptionType)
        => s_inboundListenerEnded(logger, exceptionType, null);

    public static void ConnectorActionExpiryFailed(this ILogger logger, Guid organizationId, string action, string exceptionType)
        => s_connectorActionExpiryFailed(logger, organizationId, action, exceptionType, null);

    // The pass itself: the organizations could not be listed (an empty id) or one could not be run at all.
    public static void ConnectorActionPassFailed(this ILogger logger, Guid organizationId, string exceptionType)
        => s_connectorActionExpiryFailed(logger, organizationId, "pass", exceptionType, null);

    public static void RelayNotificationsDropped(this ILogger logger, Guid organizationId, string channel, int count)
        => s_relayNotificationsDropped(logger, organizationId, channel, count, null);

    public static void InboundMediaHoldExpired(this ILogger logger, Guid eventId)
        => s_inboundMediaHoldExpired(logger, eventId, null);

    public static void InboundPayloadsRedacted(this ILogger logger, Guid organizationId, int count)
        => s_inboundPayloadsRedacted(logger, organizationId, count, null);

    public static void DeadLetteredPayloadsRedacted(this ILogger logger, Guid organizationId, int count)
        => s_deadLetteredPayloadsRedacted(logger, organizationId, count, null);

    public static void InboundEventDropped(this ILogger logger, Guid eventId, Guid channelAccountId)
        => s_inboundEventDropped(logger, eventId, channelAccountId, null);

    public static void InboundEventFailed(this ILogger logger, Guid organizationId, Guid eventId, int attempts, string reason)
        => s_inboundEventFailed(logger, organizationId, eventId, attempts, reason, null);

    public static void InboundEventDeadLettered(this ILogger logger, Guid organizationId, Guid eventId, int attempts, string code)
        => s_inboundEventDeadLettered(logger, organizationId, eventId, attempts, code, null);

    public static void InboundDeadLetterBacklog(this ILogger logger, Guid organizationId, int count)
        => s_inboundDeadLetterBacklog(logger, organizationId, count, null);

    public static void InboundBatch(this ILogger logger, Guid organizationId, int processed, int created)
        => s_inboundBatch(logger, organizationId, processed, created, null);

    public static void SweepFailed(this ILogger logger, Exception exception)
        => s_sweepFailed(logger, exception);

    public static void RelayFailed(this ILogger logger, Exception exception, string channel)
        => s_relayFailed(logger, channel, exception);

    public static void InboundOrganizationFailed(this ILogger logger, Guid organizationId, string exceptionType)
        => s_inboundOrganizationFailed(logger, organizationId, exceptionType, null);

    public static void NotificationListenerFailed(this ILogger logger, string listener, string exceptionType)
        => s_notificationListenerFailed(logger, listener, exceptionType, null);

    /// <summary>Builds a listener error observer that logs only the exception type name (never message or payload).</summary>
    public static Action<Exception> ListenerErrorObserver(ILogger logger, string listener)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(listener);
        return ex =>
        {
            ArgumentNullException.ThrowIfNull(ex);
            logger.NotificationListenerFailed(listener, ex.GetType().Name);
        };
    }
}

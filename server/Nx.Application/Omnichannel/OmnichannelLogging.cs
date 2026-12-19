// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Microsoft.Extensions.Logging;

namespace Nx.Application.Omnichannel;

/// <summary>
/// Log definitions for the omnichannel application service (ids and counts only). They use
/// <see cref="LoggerMessage.Define{T1,T2}(LogLevel, EventId, string)"/> delegates (AOT-safe, no reflection) because
/// the central <c>Internal/Logging.cs</c> is outside this change's declared paths.
/// </summary>
internal static class OmnichannelLogging
{
    private static readonly Action<ILogger, Guid, Guid, Exception?> s_realtimePublishFailed = LoggerMessage.Define<Guid, Guid>(
        LogLevel.Warning,
        new EventId(2201, nameof(RealtimePublishFailed)),
        "Omnichannel realtime publish failed OrganizationId={OrganizationId}, ConversationId={ConversationId}.");

    private static readonly Action<ILogger, Guid, Guid, Guid, int, Exception?> s_zaloQrLoginRequested = LoggerMessage.Define<Guid, Guid, Guid, int>(
        LogLevel.Information,
        new EventId(2202, nameof(ZaloQrLoginRequested)),
        "Zalo QR login requested OrganizationId={OrganizationId}, MemberId={MemberId}, LoginId={LoginId}, TosWarningVersion={TosWarningVersion}.");

    private static readonly Action<ILogger, Guid, Guid, long, bool, Exception?> s_replyQueued = LoggerMessage.Define<Guid, Guid, long, bool>(
        LogLevel.Information,
        new EventId(2203, nameof(ReplyQueued)),
        "Omnichannel reply queued OrganizationId={OrganizationId}, ConversationId={ConversationId}, Seq={Seq}, Created={Created}.");

    private static readonly Action<ILogger, Guid, Guid, Guid, Exception?> s_conversationRouted = LoggerMessage.Define<Guid, Guid, Guid>(
        LogLevel.Information,
        new EventId(2204, nameof(ConversationRouted)),
        "Omnichannel conversation routed OrganizationId={OrganizationId}, ConversationId={ConversationId}, MemberId={MemberId}.");

    private static readonly Action<ILogger, Guid, Guid, Guid, Exception?> s_conversationEscalated = LoggerMessage.Define<Guid, Guid, Guid>(
        LogLevel.Information,
        new EventId(2205, nameof(ConversationEscalated)),
        "Omnichannel conversation escalated OrganizationId={OrganizationId}, ConversationId={ConversationId}, MemberId={MemberId}.");

    private static readonly Action<ILogger, Guid, int, int, Exception?> s_routingPass = LoggerMessage.Define<Guid, int, int>(
        LogLevel.Debug,
        new EventId(2206, nameof(RoutingPass)),
        "Omnichannel routing pass OrganizationId={OrganizationId}, Assigned={Assigned}, Escalated={Escalated}.");

    private static readonly Action<ILogger, Guid, Guid, Guid, Guid, Exception?> s_channelAccountManagerChanged = LoggerMessage.Define<Guid, Guid, Guid, Guid>(
        LogLevel.Information,
        new EventId(2207, nameof(ChannelAccountManagerChanged)),
        "Channel account manager changed OrganizationId={OrganizationId}, ActorMemberId={ActorMemberId}, ChannelAccountId={ChannelAccountId}, ManagerMemberId={ManagerMemberId}.");

    private static readonly Action<ILogger, Guid, Guid, Guid, Exception?> s_channelAccountConnected = LoggerMessage.Define<Guid, Guid, Guid>(
        LogLevel.Information,
        new EventId(2208, nameof(ChannelAccountConnected)),
        "Channel account connected OrganizationId={OrganizationId}, ActorMemberId={ActorMemberId}, ChannelAccountId={ChannelAccountId}.");

    private static readonly Action<ILogger, Guid, Guid, Guid, Exception?> s_channelAccountDisconnected = LoggerMessage.Define<Guid, Guid, Guid>(
        LogLevel.Information,
        new EventId(2209, nameof(ChannelAccountDisconnected)),
        "Channel account disconnected OrganizationId={OrganizationId}, ActorMemberId={ActorMemberId}, ChannelAccountId={ChannelAccountId}.");

    private static readonly Action<ILogger, Exception?> s_facebookPageKeyUnavailable = LoggerMessage.Define(
        LogLevel.Warning,
        new EventId(2210, nameof(FacebookPageKeyUnavailable)),
        "Facebook Page connect refused: the Page token key is not configured on this host.");

    public static void ChannelAccountConnected(this ILogger logger, Guid organizationId, Guid actorMemberId, Guid channelAccountId)
        => s_channelAccountConnected(logger, organizationId, actorMemberId, channelAccountId, null);

    public static void ChannelAccountDisconnected(this ILogger logger, Guid organizationId, Guid actorMemberId, Guid channelAccountId)
        => s_channelAccountDisconnected(logger, organizationId, actorMemberId, channelAccountId, null);

    public static void FacebookPageKeyUnavailable(this ILogger logger)
        => s_facebookPageKeyUnavailable(logger, null);

    public static void ConversationRouted(this ILogger logger, Guid organizationId, Guid conversationId, Guid memberId)
        => s_conversationRouted(logger, organizationId, conversationId, memberId, null);

    public static void ConversationEscalated(this ILogger logger, Guid organizationId, Guid conversationId, Guid memberId)
        => s_conversationEscalated(logger, organizationId, conversationId, memberId, null);

    public static void RoutingPass(this ILogger logger, Guid organizationId, int assigned, int escalated)
        => s_routingPass(logger, organizationId, assigned, escalated, null);

    public static void RealtimePublishFailed(this ILogger logger, Exception exception, Guid organizationId, Guid conversationId)
        => s_realtimePublishFailed(logger, organizationId, conversationId, exception);

    public static void ZaloQrLoginRequested(this ILogger logger, Guid organizationId, Guid memberId, Guid loginId, int tosWarningVersion)
        => s_zaloQrLoginRequested(logger, organizationId, memberId, loginId, tosWarningVersion, null);

    public static void ChannelAccountManagerChanged(this ILogger logger, Guid organizationId, Guid actorMemberId, Guid channelAccountId, Guid managerMemberId)
        => s_channelAccountManagerChanged(logger, organizationId, actorMemberId, channelAccountId, managerMemberId, null);

    public static void ReplyQueued(this ILogger logger, Guid organizationId, Guid conversationId, long seq, bool created)
        => s_replyQueued(logger, organizationId, conversationId, seq, created, null);
}

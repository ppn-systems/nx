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

    public static void RealtimePublishFailed(this ILogger logger, Exception exception, Guid organizationId, Guid conversationId)
        => s_realtimePublishFailed(logger, organizationId, conversationId, exception);

    public static void ZaloQrLoginRequested(this ILogger logger, Guid organizationId, Guid memberId, Guid loginId, int tosWarningVersion)
        => s_zaloQrLoginRequested(logger, organizationId, memberId, loginId, tosWarningVersion, null);

    public static void ReplyQueued(this ILogger logger, Guid organizationId, Guid conversationId, long seq, bool created)
        => s_replyQueued(logger, organizationId, conversationId, seq, created, null);
}

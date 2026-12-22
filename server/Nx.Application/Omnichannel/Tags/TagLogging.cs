// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Microsoft.Extensions.Logging;

namespace Nx.Application.Omnichannel.Tags;

/// <summary>
/// Log definitions for tags and quick replies: ids and counts only, never tag names or quick-reply bodies.
/// </summary>
internal static class TagLogging
{
    private static readonly Action<ILogger, Guid, Guid, Exception?> s_publishFailed = LoggerMessage.Define<Guid, Guid>(
        LogLevel.Warning,
        new EventId(2210, nameof(PublishFailed)),
        "Omnichannel tag realtime publish failed OrganizationId={OrganizationId}, SubjectId={SubjectId}.");

    private static readonly Action<ILogger, Guid, int, Exception?> s_conversationsTagged = LoggerMessage.Define<Guid, int>(
        LogLevel.Information,
        new EventId(2211, nameof(ConversationsTagged)),
        "Omnichannel conversations tagged OrganizationId={OrganizationId}, Updated={Updated}.");

    private static readonly Action<ILogger, Guid, Guid, Exception?> s_quickReplyPublishFailed = LoggerMessage.Define<Guid, Guid>(
        LogLevel.Warning,
        new EventId(2212, nameof(QuickReplyPublishFailed)),
        "Omnichannel quick-reply realtime publish failed OrganizationId={OrganizationId}, MemberId={MemberId}.");

    public static void PublishFailed(this ILogger logger, Exception exception, Guid organizationId, Guid subjectId)
        => s_publishFailed(logger, organizationId, subjectId, exception);

    public static void ConversationsTagged(this ILogger logger, Guid organizationId, int updated)
        => s_conversationsTagged(logger, organizationId, updated, null);

    public static void QuickReplyPublishFailed(this ILogger logger, Exception exception, Guid organizationId, Guid memberId)
        => s_quickReplyPublishFailed(logger, organizationId, memberId, exception);
}

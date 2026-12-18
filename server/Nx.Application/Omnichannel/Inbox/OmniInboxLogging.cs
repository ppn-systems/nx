// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Microsoft.Extensions.Logging;

namespace Nx.Application.Omnichannel.Inbox;

/// <summary>Log definitions for the inbox service: ids and counts only, never search text, names or phone numbers.</summary>
internal static class OmniInboxLogging
{
    private static readonly Action<ILogger, Guid, Guid, Exception?> s_contactUpdated = LoggerMessage.Define<Guid, Guid>(
        LogLevel.Information,
        new EventId(2231, nameof(ContactUpdated)),
        "Omnichannel contact updated OrganizationId={OrganizationId}, ContactId={ContactId}.");

    private static readonly Action<ILogger, Guid, int, Exception?> s_conversationsMarkedRead = LoggerMessage.Define<Guid, int>(
        LogLevel.Debug,
        new EventId(2232, nameof(ConversationsMarkedRead)),
        "Omnichannel conversations marked read OrganizationId={OrganizationId}, Updated={Updated}.");

    private static readonly Action<ILogger, Guid, Guid, Exception?> s_publishFailed = LoggerMessage.Define<Guid, Guid>(
        LogLevel.Warning,
        new EventId(2233, nameof(PublishFailed)),
        "Omnichannel contact realtime publish failed OrganizationId={OrganizationId}, ContactId={ContactId}.");

    public static void ContactUpdated(this ILogger logger, Guid organizationId, Guid contactId)
        => s_contactUpdated(logger, organizationId, contactId, null);

    public static void ConversationsMarkedRead(this ILogger logger, Guid organizationId, int updated)
        => s_conversationsMarkedRead(logger, organizationId, updated, null);

    public static void PublishFailed(this ILogger logger, Exception exception, Guid organizationId, Guid contactId)
        => s_publishFailed(logger, organizationId, contactId, exception);
}

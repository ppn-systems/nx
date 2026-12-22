// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Microsoft.Extensions.Logging;

namespace Nx.Application.Omnichannel.Inbound;

/// <summary>Log definitions for the inbound fan-out (ids and stage codes only; never message text, names or phones).</summary>
internal static class InboundFanOutLogging
{
    private static readonly Action<ILogger, Guid, Guid, string, Exception?> s_inboundFanOutFailed = LoggerMessage.Define<Guid, Guid, string>(
        LogLevel.Warning,
        new EventId(2241, nameof(InboundFanOutFailed)),
        "Omnichannel inbound fan-out failed OrganizationId={OrganizationId}, ConversationId={ConversationId}, Stage={Stage}.");

    public static void InboundFanOutFailed(this ILogger logger, Exception exception, Guid organizationId, Guid conversationId, string stage)
        => s_inboundFanOutFailed(logger, organizationId, conversationId, stage, exception);
}

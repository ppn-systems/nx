// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel.Inbox;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Deals;
using Nx.Domain.Omnichannel.Inbox;

namespace Nx.Application.Omnichannel.Deals;

/// <summary>Publishes committed deals of one contact to who may see the contact.</summary>
internal static class DealPublishing
{
    private static readonly Action<ILogger, Guid, Guid, Exception?> s_publishFailed = LoggerMessage.Define<Guid, Guid>(
        LogLevel.Warning,
        new EventId(2270, "DealPublishFailed"),
        "Publishing deals failed OrganizationId={OrganizationId}, ContactId={ContactId}.");

    /// <summary>Sends the deals; a failure is logged, since clients converge by reading the contact again.</summary>
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Realtime push is best-effort; clients converge by reading the contact again (GetContactDeals).")]
    public static async Task PublishAsync(
        IInboxStore inbox,
        IDealRealtimeNotifier realtime,
        ILogger logger,
        OrganizationId organizationId,
        Guid contactId,
        IReadOnlyList<DealRecord> deals,
        bool conversationsChanged,
        CancellationToken ct)
    {
        if (deals.Count == 0)
        {
            return;
        }

        try
        {
            ContactProfile? profile = await inbox.GetContactAsync(organizationId, contactId, ct).ConfigureAwait(false);
            IReadOnlyList<ConversationSummary> rows = profile is null
                ? []
                : await inbox.ListConversationSummariesAsync(organizationId, MemberId.Empty, profile.ConversationIds, ct).ConfigureAwait(false);
            await realtime.PublishDealsChangedAsync(organizationId, deals, rows, conversationsChanged, profile?.CreatedByMemberId ?? Guid.Empty, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            s_publishFailed(logger, organizationId.Value, contactId, ex);
        }
    }
}

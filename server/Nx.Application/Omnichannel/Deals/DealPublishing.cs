// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel.Inbox;
using Nx.Application.Internal;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Contacts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Deals;

namespace Nx.Application.Omnichannel.Deals;

/// <summary>Publishes committed deals of one contact to who may see the contact.</summary>
internal static class DealPublishing
{
    private static readonly Action<ILogger, Guid, Guid, Exception?> s_publishFailed = LoggerMessage.Define<Guid, Guid>(
        LogLevel.Warning,
        new EventId(2270, "DealPublishFailed"),
        "Publishing deals failed OrganizationId={OrganizationId}, ContactId={ContactId}.");

    /// <summary>Sends the deals; a failure is logged, since clients converge by reading the contact again.</summary>
    public static Task PublishAsync(
        IInboxStore inbox,
        IDealRealtimeNotifier realtime,
        ILogger logger,
        OrganizationId organizationId,
        Guid contactId,
        IReadOnlyList<DealRecord> deals,
        bool conversationsChanged)
        => deals.Count == 0
            ? Task.CompletedTask
            : AfterCommit.PublishAsync(
                async ct =>
                {
                    ContactProfile? profile = await inbox.GetContactAsync(organizationId, contactId, ct).ConfigureAwait(false);
                    IReadOnlyList<ConversationSummary> rows = profile is null
                        ? []
                        : await inbox.ListConversationSummariesAsync(organizationId, MemberId.Empty, profile.ConversationIds, ct).ConfigureAwait(false);
                    await realtime.PublishDealsChangedAsync(organizationId, deals, rows, conversationsChanged, profile?.CreatedByMemberId ?? Guid.Empty, ct).ConfigureAwait(false);
                },
                ex => s_publishFailed(logger, organizationId.Value, contactId, ex));
}

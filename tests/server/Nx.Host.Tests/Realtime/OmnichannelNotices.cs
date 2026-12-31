// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Omnichannel.Routing;
using Nx.Contracts.Omnichannel.Linking;
using Nx.Contracts.Omnichannel.QuickReplies;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Tags;
using Nx.Handlers.Realtime;

namespace Nx.Host.Tests.Realtime;

/// <summary>
/// The public omnichannel notifier methods that send through the shared helper, picked by the operation each one reports
/// its failures under.
/// </summary>
internal static class OmnichannelNotices
{
    /// <summary>Stands for customer data in a payload or an exception message; it must not reach a log entry.</summary>
    public const string Sentinel = "sentinel-customer-data";

    public static Task PublishAsync(RealtimeCollaborators realtime, string operation, OrganizationId organization, MemberId member)
        => operation switch
        {
            nameof(RealtimeOperation.TagsChanged) => realtime.Catalogs.PublishTagsChangedAsync(
                organization,
                [new TagRecord { Id = Guid.NewGuid(), Name = Sentinel }],
                CancellationToken.None),
            nameof(RealtimeOperation.QuickRepliesChanged) => realtime.Catalogs.PublishQuickRepliesChangedAsync(
                organization, QuickReplyScope.Organization, null, CancellationToken.None),
            nameof(RealtimeOperation.RoutingSettingsChanged) => realtime.Routing.PublishRoutingSettingsChangedAsync(
                organization, Guid.NewGuid(), CancellationToken.None),
            nameof(RealtimeOperation.AgentAvailabilityChanged) => realtime.Routing.PublishAgentAvailabilityChangedAsync(
                organization, new AgentAvailabilityRow(member.Value, default, true, 0), CancellationToken.None),
            nameof(RealtimeOperation.QrLoginUpdated) => realtime.ChannelAccounts.PublishQrLoginUpdatedAsync(
                organization,
                member,
                new QrLoginUpdate(Guid.NewGuid(), QrLoginStatus.Pending, Sentinel, 0, Sentinel),
                CancellationToken.None),
            nameof(RealtimeOperation.ConversationHistoryFetchFinished) => realtime.ChannelAccounts.PublishConversationHistoryFetchFinishedAsync(
                organization, member, Guid.NewGuid(), default, CancellationToken.None),
            _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, "Not an omnichannel notice."),
        };
}

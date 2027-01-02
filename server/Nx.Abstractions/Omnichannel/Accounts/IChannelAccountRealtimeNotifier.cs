// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Operations;
using Nx.Contracts.Omnichannel.Polls;
using Nx.Abstractions.Omnichannel.Operations;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;

namespace Nx.Abstractions.Omnichannel.Accounts;

/// <summary>
/// Pushes changes of channel accounts and the work their members asked of them to connected agents. Implementations deliver only after the change committed
/// and are best-effort: clients converge through the sync operations.
/// </summary>
public interface IChannelAccountRealtimeNotifier
{
    /// <summary>Publishes a channel account status change to the organization's omnichannel group.</summary>
    Task PublishChannelAccountStatusChangedAsync(OrganizationId organizationId, ChannelAccountRecord account, CancellationToken ct = default);

    /// <summary>Publishes a QR login update only to the connections of <paramref name="requestedByMemberId"/>.</summary>
    Task PublishQrLoginUpdatedAsync(
        OrganizationId organizationId,
        MemberId requestedByMemberId,
        QrLoginUpdate update,
        CancellationToken ct = default);

    /// <summary>Publishes that a provider history fetch finished, only to the connections of <paramref name="requestedByMemberId"/>.</summary>
    Task PublishConversationHistoryFetchFinishedAsync(
        OrganizationId organizationId,
        MemberId requestedByMemberId,
        Guid commandId,
        ConversationHistoryFetchOutcome outcome,
        CancellationToken ct);

    /// <summary>Tells the member who asked how a provider read of a poll finished.</summary>
    Task PublishChannelPollReadFinishedAsync(
        OrganizationId organizationId,
        MemberId requestedByMemberId,
        Guid commandId,
        ChannelPollReadOutcome outcome,
        CancellationToken ct);

    /// <summary>Tells the member who asked for a vote, an end or a create how it ended.</summary>
    Task PublishChannelPollActionFinishedAsync(
        OrganizationId organizationId,
        MemberId requestedByMemberId,
        Guid clientRequestId,
        ChannelPollActionKind kind,
        ChannelPollActionStatus outcome,
        CancellationToken ct);

    /// <summary>Tells the requesting member that a channel operation finished.</summary>
    Task PublishChannelOperationFinishedAsync(
        OrganizationId organizationId,
        MemberId requestedByMemberId,
        Guid channelAccountId,
        ChannelOperationOutcome outcome,
        CancellationToken ct);

    /// <summary>Publishes an account-scoped live signal to the organization's omnichannel readers.</summary>
    Task PublishAccountLiveSignalAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        ChannelLiveSignalKind kind,
        string summaryCode,
        long occurredAtUnixMs,
        CancellationToken ct);
}

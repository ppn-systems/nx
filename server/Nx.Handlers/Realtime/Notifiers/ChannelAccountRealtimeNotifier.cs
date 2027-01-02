// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking;
using Nalix.Codec.Pooling;
using Nalix.Runtime.Extensions;
using Nx.Abstractions.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Accounts.S2C;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Conversations.S2C;
using Nx.Contracts.Omnichannel.Linking.S2C;
using Nx.Contracts.Omnichannel.Polls;
using Nx.Contracts.Omnichannel.Polls.S2C;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Handlers.Mapping;

namespace Nx.Handlers.Realtime.Notifiers;

internal sealed class ChannelAccountRealtimeNotifier : IChannelAccountRealtimeNotifier
{
    private readonly RealtimeSender _sender;
    private readonly IConnectionBroadcaster _broadcaster;
    private readonly IConnectionGroupRegistry _groups;
    private readonly RealtimeFailureLog _failures;

    public ChannelAccountRealtimeNotifier(RealtimeSender sender, IConnectionBroadcaster broadcaster, IConnectionGroupRegistry groups, RealtimeFailureLog failures)
    {
        ArgumentNullException.ThrowIfNull(sender);
        ArgumentNullException.ThrowIfNull(broadcaster);
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(failures);
        _sender = sender;
        _broadcaster = broadcaster;
        _groups = groups;
        _failures = failures;
    }

    /// <summary>
    /// Publishes a channel account change. Every omnichannel reader receives the account with the state reason, last
    /// connection time, connection health and egress proxy cleared; connections that also hold channel account management receive a second event with
    /// the full account. Both events carry the same state, so managers get the redacted event first and the full one second.
    /// The full account is never sent to the reader group.
    /// </summary>
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Best-effort omnichannel push; clients converge via ListChannelAccounts.")]
    public async Task PublishChannelAccountStatusChangedAsync(
        OrganizationId organizationId,
        ChannelAccountRecord account,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(account);

        try
        {
            using (PacketScope<ChannelAccountStatusChangedEvent> redacted = PacketFactory<ChannelAccountStatusChangedEvent>.Acquire())
            {
                redacted.Value.Account = ChannelAccountWireMapper.ToWire(account with { StateReason = string.Empty, LastConnectedAt = null, EgressProxyId = null, DownSince = null, UnservedSince = null });
                await _broadcaster
                    .MulticastAsync(_groups, RealtimeGroupNames.Omnichannel(organizationId), redacted.Value, true, ct)
                    .ConfigureAwait(false);
            }

            using PacketScope<ChannelAccountStatusChangedEvent> full = PacketFactory<ChannelAccountStatusChangedEvent>.Acquire();
            full.Value.Account = ChannelAccountWireMapper.ToWire(account);
            await _broadcaster
                .MulticastAsync(_groups, RealtimeGroupNames.OmnichannelAccountManager(organizationId), full.Value, true, ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _failures.Report(RealtimeOperation.ChannelAccountStatusChanged, organizationId, ex);
        }
    }

    public async Task PublishQrLoginUpdatedAsync(
        OrganizationId organizationId,
        MemberId requestedByMemberId,
        QrLoginUpdate update,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(update);

        // QR images are credentials-in-waiting: deliver only to the requesting member's own connections.
        await _sender.ToMemberAsync<QrLoginUpdatedEvent, QrLoginUpdate>(
            RealtimeOperation.QrLoginUpdated,
            organizationId,
            requestedByMemberId,
            static () => PacketFactory<QrLoginUpdatedEvent>.Acquire(),
            update,
            static (packet, value) =>
            {
                packet.LoginId = value.LoginId;
                packet.Status = value.Progress;
                packet.QrImagePngBase64 = value.QrImagePngBase64 ?? string.Empty;
                packet.ExpiresAtUnixMs = value.ExpiresAtUnixMs;
                packet.DisplayName = value.DisplayName ?? string.Empty;
                packet.Failure = value.Failure;
            },
            null,
            ct).ConfigureAwait(false);
    }

    // Only the requester's own connections: the event reports the result of that member's scroll request.
    public Task PublishConversationHistoryFetchFinishedAsync(
        OrganizationId organizationId,
        MemberId requestedByMemberId,
        Guid commandId,
        ConversationHistoryFetchOutcome outcome,
        CancellationToken ct)
        => _sender.ToMemberAsync<ConversationHistoryFetchFinishedEvent, (Guid CommandId, ConversationHistoryFetchOutcome Outcome)>(
            RealtimeOperation.ConversationHistoryFetchFinished,
            organizationId,
            requestedByMemberId,
            static () => PacketFactory<ConversationHistoryFetchFinishedEvent>.Acquire(),
            (commandId, outcome),
            static (packet, result) =>
            {
                packet.CommandId = result.CommandId;
                packet.Outcome = result.Outcome;
            },
            null,
            ct);

    // Only the requester's own connections, as for older history.
    public Task PublishChannelPollReadFinishedAsync(
        OrganizationId organizationId,
        MemberId requestedByMemberId,
        Guid commandId,
        ChannelPollReadOutcome outcome,
        CancellationToken ct)
        => _sender.ToMemberAsync<ChannelPollReadFinishedEvent, (Guid CommandId, ChannelPollReadOutcome Outcome)>(
            RealtimeOperation.ChannelPollReadFinished,
            organizationId,
            requestedByMemberId,
            static () => PacketFactory<ChannelPollReadFinishedEvent>.Acquire(),
            (commandId, outcome),
            static (packet, result) =>
            {
                packet.CommandId = result.CommandId;
                packet.Outcome = result.Outcome;
            },
            null,
            ct);

    public Task PublishChannelPollActionFinishedAsync(
        OrganizationId organizationId,
        MemberId requestedByMemberId,
        Guid clientRequestId,
        ChannelPollActionKind kind,
        ChannelPollActionStatus outcome,
        CancellationToken ct)
        => _sender.ToMemberAsync<ChannelPollActionFinishedEvent, (Guid ClientRequestId, ChannelPollActionKind Kind, ChannelPollActionStatus Outcome)>(
            RealtimeOperation.ChannelPollActionFinished,
            organizationId,
            requestedByMemberId,
            static () => PacketFactory<ChannelPollActionFinishedEvent>.Acquire(),
            (clientRequestId, kind, outcome),
            static (packet, result) =>
            {
                packet.ClientRequestId = result.ClientRequestId;
                packet.Kind = result.Kind;
                packet.Outcome = result.Outcome;
            },
            null,
            ct);
}

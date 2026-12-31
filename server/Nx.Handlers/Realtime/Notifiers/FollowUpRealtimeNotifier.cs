// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking;
using Nalix.Codec.Pooling;
using Nalix.Runtime.Extensions;
using Nx.Abstractions.Omnichannel;
using Nx.Contracts.Omnichannel.FollowUps.S2C;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.FollowUps;
using Nx.Domain.Omnichannel.Routing;
using Nx.Handlers.Internal;

namespace Nx.Handlers.Realtime.Notifiers;

internal sealed class FollowUpRealtimeNotifier : IFollowUpRealtimeNotifier
{
    private readonly ConversationAudienceFanOut _fanOut;
    private readonly IConnectionBroadcaster _broadcaster;
    private readonly IConnectionGroupRegistry _groups;
    private readonly RealtimeFailureLog _failures;

    public FollowUpRealtimeNotifier(
        ConversationAudienceFanOut fanOut,
        IConnectionBroadcaster broadcaster,
        IConnectionGroupRegistry groups,
        RealtimeFailureLog failures)
    {
        ArgumentNullException.ThrowIfNull(fanOut);
        ArgumentNullException.ThrowIfNull(broadcaster);
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(failures);
        _fanOut = fanOut;
        _broadcaster = broadcaster;
        _groups = groups;
        _failures = failures;
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Best-effort omnichannel push; a client that misses it reads GetFollowUps, or SyncConversations while the row is in its newest page.")]
    public async Task PublishFollowUpChangedAsync(
        OrganizationId organizationId,
        Guid contactId,
        FollowUpRecord? open,
        IReadOnlyList<ConversationSummary> conversations,
        Guid addedBy,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(conversations);

        try
        {
            using PacketScope<FollowUpChangedEvent> lease = PacketFactory<FollowUpChangedEvent>.Acquire();
            lease.Value.ContactId = contactId;
            lease.Value.Open = OmnichannelWireMapper.ToWire(open);
            if (conversations.Count == 0)
            {
                await _fanOut.FanOutAsync(organizationId, new Audience(VisibilityMode.AssignedOnly, addedBy == Guid.Empty ? [] : [addedBy]), lease.Value, ct).ConfigureAwait(false);
                return;
            }

            ConversationRecord[] records = new ConversationRecord[conversations.Count];
            for (int i = 0; i < records.Length; i++)
            {
                records[i] = conversations[i].Conversation;
            }

            foreach (Audience audience in await _fanOut.ResolveAudiencesAsync(organizationId, records, ct).ConfigureAwait(false))
            {
                await _fanOut.FanOutAsync(organizationId, audience, lease.Value, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _failures.Report(RealtimeOperation.FollowUpChanged, organizationId, ex);
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "The push row is stored; a client that misses the event reads the due time only while the conversation is in the newest page of SyncConversations.")]
    public async Task PublishFollowUpDueAsync(OrganizationId organizationId, FollowUpRecord followUp, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(followUp);

        try
        {
            using PacketScope<FollowUpDueEvent> lease = PacketFactory<FollowUpDueEvent>.Acquire();
            lease.Value.FollowUp = OmnichannelWireMapper.ToWire(followUp);
            await _broadcaster
                .MulticastAsync(_groups, RealtimeGroupNames.Member(organizationId, new MemberId(followUp.MemberId)), lease.Value, true, ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _failures.Report(RealtimeOperation.FollowUpDue, organizationId, ex);
        }
    }
}

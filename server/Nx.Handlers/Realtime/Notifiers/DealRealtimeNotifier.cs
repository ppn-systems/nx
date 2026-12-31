// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Codec.Pooling;
using Nx.Abstractions.Omnichannel;
using Nx.Contracts.Omnichannel.Conversations.S2C;
using Nx.Contracts.Omnichannel.Deals.S2C;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Deals;
using Nx.Domain.Omnichannel.Routing;
using Nx.Handlers.Internal;

namespace Nx.Handlers.Realtime.Notifiers;

internal sealed class DealRealtimeNotifier : IDealRealtimeNotifier
{
    private readonly ConversationAudienceFanOut _fanOut;
    private readonly RealtimeSender _sender;
    private readonly RealtimeFailureLog _failures;

    public DealRealtimeNotifier(ConversationAudienceFanOut fanOut, RealtimeSender sender, RealtimeFailureLog failures)
    {
        ArgumentNullException.ThrowIfNull(fanOut);
        ArgumentNullException.ThrowIfNull(sender);
        ArgumentNullException.ThrowIfNull(failures);
        _fanOut = fanOut;
        _sender = sender;
        _failures = failures;
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Best-effort omnichannel push; clients converge by reading the contact again (GetContactDeals).")]
    public async Task PublishDealsChangedAsync(
        OrganizationId organizationId,
        IReadOnlyList<DealRecord> deals,
        IReadOnlyList<ConversationSummary> conversations,
        bool conversationsChanged,
        Guid addedBy,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(deals);
        ArgumentNullException.ThrowIfNull(conversations);

        try
        {
            // The audience of a contact change: who may see one of the contact's conversations. Without one, the managers and
            // the member who added the contact.
            IReadOnlyList<Audience> audiences = conversations.Count == 0
                ? [new Audience(VisibilityMode.AssignedOnly, addedBy == Guid.Empty ? [] : [addedBy])]
                : await _fanOut.ResolveAudiencesAsync(organizationId, [.. conversations.Select(static c => c.Conversation)], ct).ConfigureAwait(false);

            foreach (DealRecord deal in deals)
            {
                using PacketScope<DealChangedEvent> lease = PacketFactory<DealChangedEvent>.Acquire();
                lease.Value.Deal = OmnichannelWireMapper.ToWire(deal);
                foreach (Audience audience in audiences)
                {
                    await _fanOut.FanOutAsync(organizationId, audience, lease.Value, ct).ConfigureAwait(false);
                }
            }

            for (int i = 0; conversationsChanged && i < conversations.Count; i++)
            {
                using PacketScope<ConversationChangedEvent> lease = PacketFactory<ConversationChangedEvent>.Acquire();
                lease.Value.Conversation = OmnichannelWireMapper.ToGroupEventWire(conversations[i]);
                await _fanOut.FanOutAsync(organizationId, audiences[i], lease.Value, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _failures.Report(RealtimeOperation.DealsChanged, organizationId, ex);
        }
    }

    public async Task PublishDealStagesChangedAsync(
        OrganizationId organizationId,
        DealStageSet stages,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stages);

        await _sender.ToReadersAsync<DealStagesChangedEvent, DealStageSet>(
            RealtimeOperation.DealStagesChanged,
            organizationId,
            static () => PacketFactory<DealStagesChangedEvent>.Acquire(),
            stages,
            static (packet, set) =>
            {
                bool omitted = set.Stages.Count > DealRules.MaxEventStages;
                packet.Stages = omitted ? [] : OmnichannelWireMapper.ToWire(set.Stages);
                packet.DefaultPipelineId = set.DefaultPipelineId;
                packet.StagesOmitted = omitted;
            },
            ct).ConfigureAwait(false);
    }
}

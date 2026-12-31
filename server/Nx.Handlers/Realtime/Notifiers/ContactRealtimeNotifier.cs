// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Codec.Pooling;
using Nx.Abstractions.Omnichannel.Inbox;
using Nx.Contracts.Omnichannel.Contacts.S2C;
using Nx.Contracts.Omnichannel.Conversations.S2C;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Inbox;
using Nx.Domain.Omnichannel.Routing;
using Nx.Handlers.Internal;

namespace Nx.Handlers.Realtime.Notifiers;

internal sealed class ContactRealtimeNotifier : IContactRealtimeNotifier
{
    private readonly ConversationAudienceFanOut _fanOut;
    private readonly RealtimeFailureLog _failures;

    public ContactRealtimeNotifier(ConversationAudienceFanOut fanOut, RealtimeFailureLog failures)
    {
        ArgumentNullException.ThrowIfNull(fanOut);
        ArgumentNullException.ThrowIfNull(failures);
        _fanOut = fanOut;
        _failures = failures;
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Best-effort omnichannel push; clients converge via GetContact and SyncConversations.")]
    public async Task PublishChannelContactChangedAsync(
        OrganizationId organizationId,
        ContactProfile contact,
        IReadOnlyList<ConversationSummary> conversations,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(contact);
        ArgumentNullException.ThrowIfNull(conversations);

        try
        {
            using PacketScope<ContactChangedEvent> contactLease = PacketFactory<ContactChangedEvent>.Acquire();
            contactLease.Value.Contact = OmnichannelWireMapper.ToWire(contact);
            if (conversations.Count == 0)
            {
                // No conversation grants visibility: only managers receive the contact.
                await _fanOut.FanOutAsync(organizationId, new Audience(VisibilityMode.AssignedOnly, []), contactLease.Value, ct).ConfigureAwait(false);
            }

            ConversationRecord[] records = new ConversationRecord[conversations.Count];
            for (int i = 0; i < records.Length; i++)
            {
                records[i] = conversations[i].Conversation;
            }

            IReadOnlyList<Audience> audiences = await _fanOut.ResolveAudiencesAsync(organizationId, records, ct).ConfigureAwait(false);
            for (int i = 0; i < conversations.Count; i++)
            {
                Audience audience = audiences[i];
                await _fanOut.FanOutAsync(organizationId, audience, contactLease.Value, ct).ConfigureAwait(false);

                using PacketScope<ConversationChangedEvent> lease = PacketFactory<ConversationChangedEvent>.Acquire();
                lease.Value.Conversation = OmnichannelWireMapper.ToGroupEventWire(conversations[i]);
                await _fanOut.FanOutAsync(organizationId, audience, lease.Value, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _failures.Report(RealtimeOperation.ChannelContactChanged, organizationId, ex);
        }
    }
}

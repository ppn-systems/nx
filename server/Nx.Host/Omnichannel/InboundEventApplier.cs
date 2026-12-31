// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence.Omnichannel.Inbound;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Friends;
using Nx.Domain.Omnichannel.Inbound;
using Nx.Domain.Storage;
using Nx.Infrastructure.Omnichannel;

namespace Nx.Host.Omnichannel;

/// <summary>
/// Applies one claimed inbound event of any platform; what differs between platforms comes from the capability table or is already
/// in the neutral payload. The Host never fetches provider media: it only attaches a verified object of the same organization.
/// It may throw, and the processor owns the retry policy.
/// </summary>
internal sealed class InboundEventApplier
{
    private readonly IInboundMessageStore _inboundMessages;
    private readonly IMediaObjectStore _media;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    /// <summary>Initializes a new <see cref="InboundEventApplier"/>.</summary>
    public InboundEventApplier(IInboundMessageStore inboundMessages, IMediaObjectStore media, TimeProvider time, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(inboundMessages);
        ArgumentNullException.ThrowIfNull(media);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);

        _inboundMessages = inboundMessages;
        _media = media;
        _time = time;
        _logger = logger;
    }

    /// <summary>Parses and applies one claimed event.</summary>
    public async Task<InboundHandling> ApplyAsync(OrganizationId organizationId, InboundEventRecord inbound, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(inbound);

        AccountLinking linking = ChannelCapabilitiesTable.For(inbound.ChannelKind).Linking;
        if (linking == AccountLinking.None)
        {
            return InboundHandling.DeadLetter(InboundEventProcessor.UnsupportedChannelKindError);
        }

        // A token-linked account has no connector session, so the provider keeps pushing after a disconnect.
        // Other states still carry real customer messages that will not be delivered again.
        if (linking == AccountLinking.AccessToken && inbound.AccountState == ChannelAccountState.Disabled)
        {
            return InboundHandling.Dropped();
        }

        InboundEventPayload? payload = InboundPayloadReader.TryRead(inbound.PayloadJson, out string error);
        if (payload is null)
        {
            // A structurally invalid payload can never succeed; retrying would only hide the lost message.
            return InboundHandling.DeadLetter(error);
        }

        if (payload.Friend is not null)
        {
            // The capability table says which platforms have such events; any other row is not one of them.
            if (!ChannelCapabilitiesTable.For(inbound.ChannelKind).ReceivedFriendRequests)
            {
                return InboundHandling.DeadLetter(InboundEventProcessor.UnsupportedChannelKindError);
            }

            InboundFriendEventInput friend = InboundMessageMapper.MapFriend(inbound.ChannelAccountId, payload);
            return InboundHandling.Applied(
                await _inboundMessages.ApplyFriendEventAsync(organizationId, friend, ct).ConfigureAwait(false));
        }

        if (payload.Attachments?.Any(static a => !string.IsNullOrEmpty(a.SourceUrl)) == true)
        {
            _logger.InboundMediaHoldExpired(inbound.Id);
        }

        // The object must exist in this organization as committed OmniMedia; the tenant-scoped lookup also rejects another organization's id.
        StorageObjectRecord? media = null;
        Guid mediaId = InboundMessageMapper.MediaObjectId(payload);
        if (mediaId != Guid.Empty)
        {
            StorageObjectRecord? found = await _media.GetMediaObjectAsync(organizationId, mediaId, ct).ConfigureAwait(false);
            media = found is { Purpose: StorageObjectPurpose.OmniMedia, Status: StorageObjectStatus.Committed } ? found : null;
        }

        InboundMessageInput input = InboundMessageMapper.Map(inbound.ChannelAccountId, payload, _time, media);
        ApplyInboundResult result = await _inboundMessages.ApplyInboundMessageAsync(organizationId, input, ct).ConfigureAwait(false);
        return InboundHandling.Applied(result);
    }
}

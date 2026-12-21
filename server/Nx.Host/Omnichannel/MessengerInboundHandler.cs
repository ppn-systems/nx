// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Domain.Storage;
using Nx.Infrastructure.Omnichannel;

namespace Nx.Host.Omnichannel;

/// <summary>
/// Applies staged Facebook Messenger messages. The Host never fetches provider media: the Messenger connector re-hosts the
/// attachment into the private bucket (payload version 2) and the Host only attaches that verified, same-organization object.
/// A version 1 payload that still has a URL (connector down or too slow) keeps its placeholder body.
/// </summary>
internal sealed class MessengerInboundHandler : InboundChannelHandler
{
    private readonly IInboundMessageStore _inboundMessages;
    private readonly IMediaObjectStore _media;
    private readonly TimeProvider _time;
    private readonly ILogger? _logger;

    /// <inheritdoc />
    public override ChannelKind Kind => ChannelKind.FacebookPage;

    /// <summary>Initializes a new <see cref="MessengerInboundHandler"/>.</summary>
    public MessengerInboundHandler(IInboundMessageStore inboundMessages, IMediaObjectStore media, TimeProvider time, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(inboundMessages);
        ArgumentNullException.ThrowIfNull(media);
        ArgumentNullException.ThrowIfNull(time);

        _inboundMessages = inboundMessages;
        _media = media;
        _time = time;
        _logger = logger;
    }

    /// <inheritdoc />
    public override async Task<InboundHandling> HandleAsync(OrganizationId organizationId, InboundEventRecord inbound, CancellationToken ct)
    {
        if (!MessengerInboundTranslator.AcceptsInbound(inbound))
        {
            return InboundHandling.Dropped();
        }

        MessengerInboundPayload? payload = MessengerInboundTranslator.TryParse(inbound, out string error);
        if (payload is null)
        {
            return InboundHandling.DeadLetter(error);
        }

        if (payload.V == MessengerInboundPayload.Version1 && MessengerInboundTranslator.HasProviderUrl(payload))
        {
            _logger?.MessengerMediaHoldExpired(inbound.Id);
        }

        // The object must exist in this organization as committed OmniMedia; the tenant-scoped lookup also rejects another organization's id.
        StorageObjectRecord? media = null;
        Guid mediaId = MessengerInboundTranslator.MediaObjectId(payload);
        if (mediaId != Guid.Empty)
        {
            StorageObjectRecord? found = await _media.GetMediaObjectAsync(organizationId, mediaId, ct).ConfigureAwait(false);
            media = found is { Purpose: StorageObjectPurpose.OmniMedia, Status: StorageObjectStatus.Committed } ? found : null;
        }

        InboundMessageInput input = MessengerInboundTranslator.Build(inbound, payload, _time, media);
        ApplyInboundResult result = await _inboundMessages.ApplyInboundMessageAsync(organizationId, input, ct).ConfigureAwait(false);
        return InboundHandling.Applied(result);
    }
}

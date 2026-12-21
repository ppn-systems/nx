// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Domain.Storage;
using Nx.Infrastructure.Omnichannel;

namespace Nx.Host.Omnichannel;

/// <summary>Applies Zalo inbound events: messages with verified re-hosted media, customer recalls and reactions.</summary>
internal sealed class ZaloInboundHandler : InboundChannelHandler
{
    private readonly IInboundMessageStore _inboundMessages;
    private readonly IMediaObjectStore _media;
    private readonly IMessageStateStore _messageStates;
    private readonly TimeProvider _time;

    /// <inheritdoc />
    public override ChannelKind Kind => ChannelKind.ZaloPersonal;

    /// <summary>Initializes a new <see cref="ZaloInboundHandler"/>.</summary>
    public ZaloInboundHandler(
        IInboundMessageStore inboundMessages,
        IMediaObjectStore media,
        IMessageStateStore messageStates,
        TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(inboundMessages);
        ArgumentNullException.ThrowIfNull(media);
        ArgumentNullException.ThrowIfNull(messageStates);
        ArgumentNullException.ThrowIfNull(time);

        _inboundMessages = inboundMessages;
        _media = media;
        _messageStates = messageStates;
        _time = time;
    }

    /// <inheritdoc />
    public override async Task<InboundHandling> HandleAsync(OrganizationId organizationId, InboundEventRecord inbound, CancellationToken ct)
    {
        ZaloInboundPayload? payload = ZaloInboundTranslator.TryParse(inbound, out string error);
        if (payload is null)
        {
            // A structurally invalid payload can never succeed; retrying would only hide the lost message.
            return InboundHandling.DeadLetter(error);
        }

        if (ZaloInboundTranslator.IsAction(payload))
        {
            return await this.ApplyActionAsync(organizationId, inbound, payload, ct).ConfigureAwait(false);
        }

        // The object must exist in this organization as committed OmniMedia; the tenant-scoped lookup also rejects another organization's id.
        StorageObjectRecord? media = null;
        Guid mediaId = ZaloInboundTranslator.MediaObjectId(payload);
        if (mediaId != Guid.Empty)
        {
            StorageObjectRecord? found = await _media.GetMediaObjectAsync(organizationId, mediaId, ct).ConfigureAwait(false);
            media = found is { Purpose: StorageObjectPurpose.OmniMedia, Status: StorageObjectStatus.Committed } ? found : null;
        }

        InboundMessageInput input = ZaloInboundTranslator.Build(inbound, payload, _time, media);
        ApplyInboundResult result = await _inboundMessages.ApplyInboundMessageAsync(organizationId, input, ct).ConfigureAwait(false);
        return InboundHandling.Applied(result);
    }

    // A customer recall or reaction updates the target message; the delivery relay (nx_omni_delivery) fans the change out.
    private async Task<InboundHandling> ApplyActionAsync(
        OrganizationId organizationId,
        InboundEventRecord inbound,
        ZaloInboundPayload payload,
        CancellationToken ct)
    {
        bool changed = string.Equals(payload.Kind, ZaloInboundPayload.KindRecall, StringComparison.Ordinal)
            ? await _messageStates
                .MarkRecalledByProviderIdAsync(organizationId, inbound.ChannelAccountId, payload.ThreadId, payload.TargetMsgId, _time.GetUtcNow(), ct)
                .ConfigureAwait(false)
            : await _messageStates
                .SetReactionByProviderIdAsync(
                    organizationId,
                    inbound.ChannelAccountId,
                    payload.ThreadId,
                    payload.TargetMsgId,
                    Enum.IsDefined((Reaction)payload.Reaction) ? (Reaction)payload.Reaction : Reaction.None,
                    ct)
                .ConfigureAwait(false);
        return InboundHandling.ActionApplied(changed);
    }
}

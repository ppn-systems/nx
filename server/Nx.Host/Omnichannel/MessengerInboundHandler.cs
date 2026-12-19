// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Infrastructure.Omnichannel;

namespace Nx.Host.Omnichannel;

/// <summary>Applies staged Facebook Messenger messages; attachments stay placeholders (no provider fetch in the Host).</summary>
internal sealed class MessengerInboundHandler : InboundChannelHandler
{
    private readonly IInboundMessageStore _inboundMessages;
    private readonly TimeProvider _time;

    /// <summary>Initializes a new <see cref="MessengerInboundHandler"/>.</summary>
    public MessengerInboundHandler(IInboundMessageStore inboundMessages, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(inboundMessages);
        ArgumentNullException.ThrowIfNull(time);

        _inboundMessages = inboundMessages;
        _time = time;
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

        InboundMessageInput input = MessengerInboundTranslator.Build(inbound, payload, _time);
        ApplyInboundResult result = await _inboundMessages.ApplyInboundMessageAsync(organizationId, input, ct).ConfigureAwait(false);
        return InboundHandling.Applied(result);
    }
}

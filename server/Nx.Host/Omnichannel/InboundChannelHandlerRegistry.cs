// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Omnichannel;

namespace Nx.Host.Omnichannel;

/// <summary>Maps each channel kind to the one inbound handler that applies its events; adding a platform adds one handler to <see cref="CreateDefault"/>.</summary>
internal sealed class InboundChannelHandlerRegistry
{
    private readonly Dictionary<ChannelKind, InboundChannelHandler> _handlers = [];

    /// <summary>Initializes a new <see cref="InboundChannelHandlerRegistry"/>.</summary>
    /// <exception cref="InvalidOperationException">Two handlers declare the same kind.</exception>
    public InboundChannelHandlerRegistry(IEnumerable<InboundChannelHandler> handlers)
    {
        ArgumentNullException.ThrowIfNull(handlers);

        foreach (InboundChannelHandler handler in handlers)
        {
            ArgumentNullException.ThrowIfNull(handler);
            if (!_handlers.TryAdd(handler.Kind, handler))
            {
                throw new InvalidOperationException("More than one inbound handler is registered for the same channel kind.");
            }
        }
    }

    /// <summary>The channel kinds that have a handler.</summary>
    public IReadOnlyCollection<ChannelKind> Kinds => _handlers.Keys;

    /// <summary>Builds the production registry; the single explicit (reflection-free) registration point.</summary>
    public static InboundChannelHandlerRegistry CreateDefault(
        IInboundMessageStore inboundMessages,
        IMediaObjectStore media,
        IMessageStateStore messageStates,
        TimeProvider time,
        ILogger logger)
    {
        return new InboundChannelHandlerRegistry(
        [
            new ZaloInboundHandler(inboundMessages, media, messageStates, time),
            new MessengerInboundHandler(inboundMessages, media, time, logger),
        ]);
    }

    /// <summary>Finds the handler for <paramref name="kind"/>.</summary>
    public bool TryGet(ChannelKind kind, [NotNullWhen(true)] out InboundChannelHandler? handler)
        => _handlers.TryGetValue(kind, out handler);
}

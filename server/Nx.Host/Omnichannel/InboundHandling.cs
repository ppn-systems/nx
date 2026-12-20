// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;

namespace Nx.Host.Omnichannel;

/// <summary>What a channel handler decided for one claimed inbound event.</summary>
internal readonly record struct InboundHandling
{
    /// <summary>Gets the apply result of a message event, or <see langword="null"/> for an action or dead letter.</summary>
    public ApplyInboundResult? Result { get; private init; }

    /// <summary>Gets a value indicating whether an action event (recall, reaction) changed a message.</summary>
    public bool ActionChanged { get; private init; }

    /// <summary>Gets the fixed dead-letter code, or <see langword="null"/> when the event was handled.</summary>
    public string? DeadLetterCode { get; private init; }

    /// <summary>Gets a value indicating whether the event was an action rather than a message.</summary>
    public bool IsAction { get; private init; }

    /// <summary>Gets a value indicating whether the event is intentionally discarded.</summary>
    public bool IsDropped { get; private init; }

    /// <summary>A message was applied to the inbox.</summary>
    public static InboundHandling Applied(ApplyInboundResult result) => new() { Result = result };

    /// <summary>A recall or reaction was applied.</summary>
    public static InboundHandling ActionApplied(bool changed) => new() { ActionChanged = changed, IsAction = true };

    /// <summary>The event is intentionally discarded and must be marked processed without dead-letter, retry or fan-out.</summary>
    public static InboundHandling Dropped() => new() { IsDropped = true };

    /// <summary>The event can never succeed and must be dead-lettered with <paramref name="code"/>.</summary>
    public static InboundHandling DeadLetter(string code) => new() { DeadLetterCode = code };
}

/// <summary>Handles the claimed events of one channel kind; handlers may throw and the processor owns the retry policy.</summary>
internal abstract class InboundChannelHandler
{
    /// <summary>The channel kind whose events this handler applies; the registry keys handlers by it.</summary>
    public abstract ChannelKind Kind { get; }

    /// <summary>Parses and applies one claimed event.</summary>
    public abstract Task<InboundHandling> HandleAsync(OrganizationId organizationId, InboundEventRecord inbound, CancellationToken ct);
}

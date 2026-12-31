// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Domain.Omnichannel.Inbound;

namespace Nx.Host.Omnichannel;

/// <summary>What <see cref="InboundEventApplier"/> decided for one claimed inbound event.</summary>
internal readonly record struct InboundHandling
{
    /// <summary>Gets the apply result of a message event, or <see langword="null"/> for a drop or dead letter.</summary>
    public ApplyInboundResult? Result { get; private init; }

    /// <summary>Gets the fixed dead-letter code, or <see langword="null"/> when the event was handled.</summary>
    public string? DeadLetterCode { get; private init; }

    /// <summary>Gets a value indicating whether the event is intentionally discarded.</summary>
    public bool IsDropped { get; private init; }

    /// <summary>A message was applied to the inbox.</summary>
    public static InboundHandling Applied(ApplyInboundResult result) => new() { Result = result };

    /// <summary>The event is intentionally discarded and must be marked processed without dead-letter, retry or fan-out.</summary>
    public static InboundHandling Dropped() => new() { IsDropped = true };

    /// <summary>The event can never succeed and must be dead-lettered with <paramref name="code"/>.</summary>
    public static InboundHandling DeadLetter(string code) => new() { DeadLetterCode = code };
}

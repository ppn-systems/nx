// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Omnichannel;

/// <summary>Outbound delivery job for one agent-authored message.</summary>
public sealed record OutboundJobRecord
{
    /// <summary>Owning organization.</summary>
    public required OrganizationId OrganizationId { get; init; }

    /// <summary>Job identifier (UUIDv7).</summary>
    public required Guid Id { get; init; }

    /// <summary>Channel account that sends the message.</summary>
    public required Guid ChannelAccountId { get; init; }

    /// <summary>Target conversation.</summary>
    public required Guid ConversationId { get; init; }

    /// <summary>Message to deliver.</summary>
    public required Guid MessageId { get; init; }

    /// <summary>Job state.</summary>
    public required OutboundJobState State { get; init; }

    /// <summary>Delivery attempts so far.</summary>
    public int Attempts { get; init; }

    /// <summary>UTC time the job becomes claimable.</summary>
    public DateTimeOffset DueAt { get; init; }

    /// <summary>Last delivery error.</summary>
    public string LastError { get; init; } = string.Empty;

    /// <summary>Provider message identifier after delivery.</summary>
    public string? ProviderMessageId { get; init; }

    /// <summary>What the job does; react jobs reference the target message in <see cref="MessageId"/>.</summary>
    public OutboundJobKind Kind { get; init; } = OutboundJobKind.Send;

    /// <summary>Reaction to apply for <see cref="OutboundJobKind.React"/> jobs.</summary>
    public Reaction Reaction { get; init; }
}

// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Omnichannel.Messages;

/// <summary>
/// What the agent can do about an outbound message that was not sent. It never carries the provider's answer.
/// </summary>
public enum DeliveryFailureReason : byte
{
    /// <summary>The message did not fail.</summary>
    None = 0,

    /// <summary>The time the channel allows for a reply has passed.</summary>
    ReplyWindowClosed = 1,

    /// <summary>The channel held back sending for too long.</summary>
    Throttled = 2,

    /// <summary>The channel account must be connected again.</summary>
    AccountReconnectRequired = 3,

    /// <summary>The person cannot be reached.</summary>
    RecipientUnreachable = 4,

    /// <summary>The attachment was refused.</summary>
    AttachmentRefused = 5,

    /// <summary>The message may have arrived.</summary>
    OutcomeUnknown = 6,

    /// <summary>Any other failure.</summary>
    Other = 7,
}

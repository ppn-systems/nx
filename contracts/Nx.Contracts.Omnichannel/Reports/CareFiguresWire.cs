// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Omnichannel.Reports;

/// <summary>
/// Counts and waits of a period or of one day. A wait runs from the first unanswered customer message to the reply.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class CareFiguresWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static CareFiguresWire Create() => new();

    /// <summary>Conversations that began.</summary>
    [SerializeOrder(0)]
    public int NewConversations { get; set; }

    /// <summary>Messages received from customers.</summary>
    [SerializeOrder(1)]
    public int CustomerMessages { get; set; }

    /// <summary>Replies sent, from Nx or from the phone.</summary>
    [SerializeOrder(2)]
    public int Replies { get; set; }

    /// <summary>Waits that ended with a reply.</summary>
    [SerializeOrder(3)]
    public int AnsweredWaits { get; set; }

    /// <summary>Median wait in milliseconds; 0 when there is none.</summary>
    [SerializeOrder(4)]
    public long MedianWaitMs { get; set; }

    /// <summary>90th percentile of the waits in milliseconds; 0 when there is none.</summary>
    [SerializeOrder(5)]
    public long P90WaitMs { get; set; }

    /// <summary>Waits answered within 5 minutes.</summary>
    [SerializeOrder(6)]
    public int Within5Minutes { get; set; }

    /// <summary>Waits answered within 15 minutes.</summary>
    [SerializeOrder(7)]
    public int Within15Minutes { get; set; }

    /// <summary>Waits answered within 60 minutes.</summary>
    [SerializeOrder(8)]
    public int Within60Minutes { get; set; }
}
